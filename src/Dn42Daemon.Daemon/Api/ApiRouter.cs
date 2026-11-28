using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Bird;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Daemon.Versioning;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.RateLimiting;

namespace Dn42Daemon.Daemon.Api;

/// <summary>
/// Routes management requests authorized by the Unix socket peer's SSH account.
/// </summary>
public sealed partial class ApiRouter : IDisposable
{
    /// <summary>Stores the active daemon configuration.</summary>
    private readonly DaemonConfiguration _configuration;

    /// <summary>Stores the advertised node identity.</summary>
    private readonly DaemonIdentity _identity;

    /// <summary>Stores the applied state and retained generations.</summary>
    private readonly StateStore _stateStore;

    /// <summary>Coordinates BIRD and network operations.</summary>
    private readonly ApplyCoordinator _apply;

    /// <summary>Reads BIRD runtime data.</summary>
    private readonly BirdLookingGlass _bird;

    /// <summary>Stores the operation history.</summary>
    private readonly HistoryStore _history;

    /// <summary>Stores the operation audit chain.</summary>
    private readonly AuditLog _audit;

    /// <summary>Reports unexpected request failures.</summary>
    private readonly ILogger<ApiRouter> _logger;

    /// <summary>Authorizes each request against the current SSH account policy.</summary>
    private readonly SshAccessPolicy _access;

    /// <summary>Provides optional node diagnostics.</summary>
    private readonly DiagnosticsService? _diagnostics;

    /// <summary>Caps the total number of in-flight API requests.</summary>
    private readonly ConcurrencyLimiter _global = new(new ConcurrencyLimiterOptions { PermitLimit = 32 });

    /// <summary>Caps in-flight requests and request rate per authenticated SSH account.</summary>
    private readonly PartitionedRateLimiter<string> _perAccountConcurrency =
        PartitionedRateLimiter.Create<string, string>(static actor =>
            RateLimitPartition.GetConcurrencyLimiter(actor, static _ => new ConcurrencyLimiterOptions
            {
                PermitLimit = 4
            }));

    /// <summary>Caps the number of requests per authenticated account and time window.</summary>
    private readonly PartitionedRateLimiter<string> _perAccountRate =
        PartitionedRateLimiter.Create<string, string>(static actor =>
            RateLimitPartition.GetFixedWindowLimiter(actor, static _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                AutoReplenishment = false
            }));

    /// <summary>Initializes the router with its node services.</summary>
    /// <param name="configuration">Configuration supplying limits, paths and node settings.</param>
    /// <param name="identity">Identity advertised to authenticated clients.</param>
    /// <param name="stateStore">Store containing current state, generations and blobs.</param>
    /// <param name="apply">Coordinator for state changes and state reads.</param>
    /// <param name="bird">Reader for BIRD runtime data.</param>
    /// <param name="history">Store of operation history.</param>
    /// <param name="audit">Store of audit entries.</param>
    /// <param name="logger">Logger for request failures.</param>
    /// <param name="access">Policy mapping Unix peer credentials to operation roles.</param>
    /// <param name="diagnostics">Optional reader for node diagnostics.</param>
    public ApiRouter(
        DaemonConfiguration configuration,
        DaemonIdentity identity,
        StateStore stateStore,
        ApplyCoordinator apply,
        BirdLookingGlass bird,
        HistoryStore history,
        AuditLog audit,
        ILogger<ApiRouter> logger,
        SshAccessPolicy access,
        DiagnosticsService? diagnostics = null)
    {
        _configuration = configuration;
        _identity = identity;
        _stateStore = stateStore;
        _apply = apply;
        _bird = bird;
        _history = history;
        _audit = audit;
        _logger = logger;
        _access = access;
        _diagnostics = diagnostics;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _perAccountConcurrency.Dispose();
        _perAccountRate.Dispose();
        _global.Dispose();
    }

    /// <summary>Authorizes and handles an HTTP request carried on the SSH channel.</summary>
    /// <param name="context">Request, response and trusted connection features.</param>
    /// <returns>A task that completes when handling finishes.</returns>
    public async Task HandleAsync(HttpContext context)
    {
        var candidate = context.Request.Headers[SshApiProtocol.RequestIdHeader].ToString();
        var requestId = Guid.TryParseExact(candidate, "N", out var parsedId) && parsedId.ToString("N") == candidate
            ? candidate
            : Guid.NewGuid().ToString("N");
        context.Response.Headers[SshApiProtocol.RequestIdHeader] = requestId;
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Connection = "close";

        if (!_access.TryAuthorize(context, out var principal))
        {
            await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "access_denied",
                "The SSH account is not authorized for the management API.", requestId).ConfigureAwait(false);
            return;
        }

        using var global = _global.AttemptAcquire();
        using var account = global.IsAcquired ? _perAccountConcurrency.AttemptAcquire(principal.Actor) : null;
        using var rate = account?.IsAcquired == true ? _perAccountRate.AttemptAcquire(principal.Actor) : null;
        if (rate?.IsAcquired != true)
        {
            context.Response.Headers.RetryAfter = "60";
            await WriteErrorAsync(context, StatusCodes.Status429TooManyRequests, "rate_limited",
                "The request limit has been reached.", requestId).ConfigureAwait(false);
            return;
        }

        var path = context.Request.Path.Value ?? string.Empty;
        var method = context.Request.Method;
        var includeBirdDetails = string.Equals(context.Request.Headers[SshApiProtocol.BirdDetailsHeader].ToString(), "1",
            StringComparison.Ordinal);
        try
        {
            if (string.Equals(path, "/v2/health", StringComparison.Ordinal) && HttpMethods.IsGet(method))
            {
                await WriteJsonAsync(context, StatusCodes.Status200OK, new HealthResponse
                {
                    Version = DaemonVersionInfo.Version
                }).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/info", StringComparison.Ordinal) && HttpMethods.IsGet(method))
            {
                await WriteJsonAsync(context, StatusCodes.Status200OK, new DaemonInfoResponse
                {
                    NodeName = _identity.NodeName,
                    DaemonVersion = _identity.DaemonVersion,
                    ProtocolVersion = SshApiProtocol.Version,
                    Actor = principal.Actor,
                    Role = principal.Role
                }).ConfigureAwait(false);
                return;
            }

            if (!path.StartsWith("/v2/", StringComparison.Ordinal))
            {
                await WriteErrorAsync(context, StatusCodes.Status404NotFound, "not_found",
                    "Endpoint not found.", requestId).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/status", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var state = await _apply.GetStateWithDriftAsync(context.RequestAborted).ConfigureAwait(false)
                            ?? CreateEmptyState();
                await WriteJsonAsync(context, StatusCodes.Status200OK, new StateResponse
                {
                    State = state
                }).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/state", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var state = await _apply.GetStateWithDriftAsync(context.RequestAborted).ConfigureAwait(false)
                            ?? CreateEmptyState();
                await WriteJsonAsync(context, StatusCodes.Status200OK, new StateResponse
                {
                    State = state
                }).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/plan", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<PlanRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var plan = _apply.Plan(RequirePreviewManifest(request.Manifest));
                await WriteJsonAsync(context, StatusCodes.Status200OK, new PlanResponse { Plan = plan })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/validate", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                var request = await ReadJsonAsync<ValidateRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var validation = await _apply.ValidateAsync(RequirePreviewManifest(request.Manifest), context.RequestAborted).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, validation).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/apply", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                var request = await ReadJsonAsync<ApplyRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var operation = await _apply.ApplyFromApiAsync(
                    RequireManifest(request.Manifest),
                    principal.Actor,
                    request.OperationId,
                    () => _access.IsAuthorized(principal, TrustRole.Admin),
                    context.RequestAborted).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, new ApplyResponse { Operation = operation })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/operations/get", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<OperationRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var operation = _apply.GetOperation(request.OperationId, principal.Actor, principal.Role == TrustRole.Admin)
                                ?? throw new ApplyException("operation_not_found", "Operation was not found.");
                await WriteJsonAsync(context, StatusCodes.Status200OK, new OperationResponse { Operation = operation })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/apply/confirm", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                var request = await ReadJsonAsync<ConfirmRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var operation = await _apply.ConfirmAsync(request.OperationId, context.RequestAborted,
                    () => _access.IsAuthorized(principal, TrustRole.Admin)).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, new OperationResponse { Operation = operation })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/apply/rollback", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                var request = await ReadJsonAsync<RollbackRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                if (string.IsNullOrWhiteSpace(request.OperationId))
                {
                    throw new ApplyException("invalid_operation", "The operation ID is required.");
                }

                var operation = await _apply.RollbackAsync(request.OperationId, context.RequestAborted,
                    () => _access.IsAuthorized(principal, TrustRole.Admin)).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, new RollbackResponse { Operation = operation })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/reconcile", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                var request = await ReadJsonAsync<ReconcileRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var outcome = await _apply.ReconcileFromApiAsync(
                    request.OperationId, principal.Actor, requestId,
                    () => _access.IsAuthorized(principal, TrustRole.Admin), context.RequestAborted).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, outcome).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/diagnostics", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                if (_diagnostics is null)
                {
                    await WriteJsonAsync(context, StatusCodes.Status503ServiceUnavailable, new ErrorResponse
                    {
                        Code = "diagnostics_failed",
                        Message = "Diagnostics are not available on this daemon.",
                        RequestId = requestId
                    }).ConfigureAwait(false);
                    return;
                }

                if (await ReadJsonAsync<EmptyRequest>(context, requestId).ConfigureAwait(false) is null)
                {
                    return;
                }

                var diagnostics = await _diagnostics.RunAsync(context.RequestAborted).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, diagnostics).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/daemon/config", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                if (await ReadJsonAsync<EmptyRequest>(context, requestId).ConfigureAwait(false) is null)
                {
                    return;
                }

                var view = DaemonConfigProjection.Create(_configuration, includeBirdDetails);
                await WriteJsonAsync(context, StatusCodes.Status200OK, view).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/files", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<FilesRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var blobs = ReadGenerationBlobs(request);
                await WriteJsonAsync(context, StatusCodes.Status200OK, new FilesResponse { Blobs = blobs })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/generations/rollback", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                var request = await ReadJsonAsync<RollbackRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                if (request.Generation is null or <= 0)
                {
                    throw new ApplyException("invalid_generation", "A positive generation is required.");
                }

                ApplyCoordinator.RequireOperationId(request.OperationId);
                var operation = await _apply.RollbackToGenerationAsync(
                    request.Generation.Value,
                    principal.Actor,
                    context.RequestAborted,
                    () => _access.IsAuthorized(principal, TrustRole.Admin),
                    request.OperationId).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, new OperationResponse { Operation = operation })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/generations/list", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<GenerationsRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var generations = GenerationCatalog.List(_stateStore, request.Limit);
                await WriteJsonAsync(context, StatusCodes.Status200OK, new GenerationsResponse
                {
                    Generations = [.. generations]
                }).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/generations/get", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<GenerationRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                if (request.Generation <= 0)
                {
                    throw new ApplyException("invalid_generation", "A positive generation is required.");
                }

                var record = GenerationCatalog.Get(_stateStore, request.Generation);
                await WriteJsonAsync(context, StatusCodes.Status200OK, record).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/audit", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (!await RequireAdminAsync(context, principal, requestId).ConfigureAwait(false))
                {
                    return;
                }

                var request = await ReadJsonAsync<AuditRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var month = DateTimeOffset.UtcNow;
                if (!string.IsNullOrWhiteSpace(request.Month) &&
                    DateTimeOffset.TryParseExact(
                        request.Month,
                        "yyyyMM",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal,
                        out var parsedMonth))
                {
                    month = parsedMonth;
                }

                var entries = _audit.Read(month, Math.Clamp(request.Limit, 1, 1000));
                var chain = _audit.VerifyChain();
                await WriteJsonAsync(context, StatusCodes.Status200OK, new AuditResponse
                {
                    Entries = [.. entries],
                    ChainValid = chain.Valid,
                    ChainLength = chain.Count,
                    ChainError = chain.Error
                }).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/history", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<HistoryRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                if (request.Offset is < 0 or > 10_000)
                {
                    throw new ApplyException("invalid_offset", "History offset must be between 0 and 10000.");
                }

                var limit = Math.Clamp(request.Limit, 1, 200);
                var entries = _history.Read(limit + 1, request.Offset);
                await WriteJsonAsync(context, StatusCodes.Status200OK, new HistoryResponse
                {
                    Entries = [.. entries.Take(limit)],
                    NextOffset = entries.Count > limit && request.Offset + limit <= 10_000
                        ? request.Offset + limit
                        : null
                })
                    .ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/bird/config", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (await ReadJsonAsync<BirdStatusRequest>(context, requestId).ConfigureAwait(false) is null)
                {
                    return;
                }

                var config = await _apply.GetGeneratedBirdConfigAsync(context.RequestAborted).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, config).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/network/state", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (await ReadJsonAsync<StateRequest>(context, requestId).ConfigureAwait(false) is null)
                {
                    return;
                }

                var includeDetails = string.Equals(
                    context.Request.Headers[SshApiProtocol.NetworkDetailsHeader].ToString(), "1", StringComparison.Ordinal);
                var includeWireGuardDetails = string.Equals(
                    context.Request.Headers[SshApiProtocol.NetworkWireGuardDetailsHeader].ToString(), "1", StringComparison.Ordinal);
                var network = await _apply.GetNetworkStateAsync(context.RequestAborted, includeDetails, includeWireGuardDetails)
                    .ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, network).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/bird/status", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                if (await ReadJsonAsync<BirdStatusRequest>(context, requestId).ConfigureAwait(false) is null)
                {
                    return;
                }

                var status = _bird.ReadStatus(includeBirdDetails);
                await WriteJsonAsync(context, StatusCodes.Status200OK, status).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/bird/protocols", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<BirdProtocolsRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var protocols = _bird.ReadProtocols(request, includeBirdDetails);
                await WriteJsonAsync(context, StatusCodes.Status200OK, protocols).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/bird/routes", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<BirdRoutesRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var routes = await _bird.ReadRoutesAsync(request, context.RequestAborted).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, routes).ConfigureAwait(false);
                return;
            }

            if (string.Equals(path, "/v2/bird/raw", StringComparison.Ordinal) && HttpMethods.IsPost(method))
            {
                var request = await ReadJsonAsync<BirdRawRequest>(context, requestId).ConfigureAwait(false);
                if (request is null)
                {
                    return;
                }

                var raw = await _bird.ReadRawAsync(request, includeBirdDetails, context.RequestAborted).ConfigureAwait(false);
                await WriteJsonAsync(context, StatusCodes.Status200OK, raw).ConfigureAwait(false);
                return;
            }

            await WriteJsonAsync(
                context,
                StatusCodes.Status501NotImplemented,
                new ErrorResponse
                {
                    Code = "not_implemented",
                    Message = "This endpoint is not implemented yet.",
                    RequestId = requestId
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
        }
        catch (ApplyException exception)
        {
            var statusCode = exception.Code switch
            {
                "forbidden" => StatusCodes.Status403Forbidden,
                "operation_not_found" or "generation_not_found" => StatusCodes.Status404NotFound,
                "generation_conflict" or "pending_confirmation" or "drift_detected" or "operation_conflict" or "recovery_required" or "tunnel_adoption_mismatch" => StatusCodes.Status409Conflict,
                "operation_journal_full" => StatusCodes.Status503ServiceUnavailable,
                "body_too_large" or "file_budget_exceeded" => StatusCodes.Status413PayloadTooLarge,
                "validation_failed" or "invalid_manifest" or "invalid_blob" or "schema_unsupported" or "missing_secret" => StatusCodes.Status422UnprocessableEntity,
                _ => StatusCodes.Status400BadRequest
            };
            await WriteErrorAsync(context, statusCode, exception.Code, exception.Message, requestId)
                .ConfigureAwait(false);
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            await WriteErrorAsync(context, StatusCodes.Status413PayloadTooLarge, "body_too_large",
                "Request body is too large.", requestId).ConfigureAwait(false);
        }
        catch (BirdQueryBusyException exception)
        {
            await WriteErrorAsync(context, StatusCodes.Status429TooManyRequests, "bird_query_busy",
                exception.Message, requestId).ConfigureAwait(false);
        }
        catch (BirdCommandException exception)
        {
            await WriteErrorAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "bird_unavailable",
                exception.Message,
                requestId).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            LogUnhandledError(_logger, exception, method, path, requestId);
            if (!context.Response.HasStarted)
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status500InternalServerError,
                    "internal_error",
                    "Internal server error.",
                    requestId).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Reads a request body with a deadline and source-generated JSON metadata.</summary>
    /// <typeparam name="T">Request body contract.</typeparam>
    /// <param name="context">HTTP context containing the request body.</param>
    /// <param name="requestId">Identifier to use for an error response.</param>
    /// <returns>The request or null after writing an error.</returns>
    private async Task<T?> ReadJsonAsync<T>(HttpContext context, string requestId)
        where T : class
    {
        if (context.Request.ContentLength > _configuration.Security.MaxBodyBytes)
        {
            throw new ApplyException("body_too_large", "Request body is too large.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var value = await JsonSerializer.DeserializeAsync(
                context.Request.Body, GetTypeInfo<T>(), deadline.Token).ConfigureAwait(false);
            if (value is not null)
            {
                return value;
            }
        }
        catch (JsonException)
        {
        }
        catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
        {
            await WriteErrorAsync(context, StatusCodes.Status408RequestTimeout, "body_timeout",
                "Request body was not received in time.", requestId).ConfigureAwait(false);
            return null;
        }

        await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_json",
            "A valid JSON request body is required.", requestId).ConfigureAwait(false);
        return null;
    }

    /// <summary>Checks the current role for an administrative operation.</summary>
    /// <param name="context">HTTP context for the error response.</param>
    /// <param name="principal">SSH account bound to the connection.</param>
    /// <param name="requestId">Identifier to use for an error response.</param>
    /// <returns>Whether the account may perform the operation.</returns>
    private async Task<bool> RequireAdminAsync(HttpContext context, SshPrincipal principal, string requestId)
    {
        if (_access.IsAuthorized(principal, TrustRole.Admin))
        {
            return true;
        }

        await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "forbidden",
            "Administrator role is required.", requestId).ConfigureAwait(false);
        return false;
    }

    /// <summary>Checks that a manifest is present in a decoded request.</summary>
    /// <param name="manifest">Manifest received in the request.</param>
    /// <returns>The manifest to send to the apply coordinator.</returns>
    /// <exception cref="ApplyException">The manifest is missing.</exception>
    private static ApplyManifest RequireManifest(ApplyManifest? manifest)
    {
        return manifest ?? throw new ApplyException("invalid_manifest", "The manifest is required.");
    }

    /// <summary>Checks that a preflight request contains no secret values.</summary>
    /// <param name="manifest">Manifest received in the preview request.</param>
    /// <returns>The validated manifest.</returns>
    /// <exception cref="ApplyException">The manifest is missing or includes secret values.</exception>
    private static ApplyManifest RequirePreviewManifest(ApplyManifest? manifest)
    {
        var preview = RequireManifest(manifest);
        if (preview.SecretValues is { Count: > 0 })
        {
            throw new ApplyException("invalid_manifest", "Secret values may only be sent to apply.");
        }

        return preview;
    }

    /// <summary>Reads requested content referenced by active or retained generations under a byte budget.</summary>
    /// <param name="request">Request containing the blob hashes.</param>
    /// <returns>Available referenced blobs keyed by hash.</returns>
    /// <exception cref="ApplyException">The request exceeds the blob count or byte limit.</exception>
    private Dictionary<string, byte[]> ReadGenerationBlobs(FilesRequest request)
    {
        if (request.Hashes is null || request.Hashes.Count > 128)
        {
            throw new ApplyException("invalid_hashes", "At most 128 blob hashes are allowed.");
        }

        var reachable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in _stateStore.ListGenerations().Take(_configuration.Storage.KeepGenerations))
        {
            reachable.UnionWith(record.Blocks.Select(static block => block.Sha256));
            reachable.UnionWith(record.Assets.Select(static asset => asset.Sha256));
        }

        if (_stateStore.LoadState() is { } current)
        {
            reachable.UnionWith(current.Blocks.Select(static block => block.Sha256));
            reachable.UnionWith(current.Assets.Select(static asset => asset.Sha256));
        }

        var remaining = 8 * 1024 * 1024L;
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var hash in request.Hashes.Distinct(StringComparer.Ordinal))
        {
            if (hash is null || !reachable.Contains(hash))
            {
                continue;
            }

            try
            {
                if (_stateStore.TryGetBlob(hash, remaining, out var content))
                {
                    blobs.Add(hash, content);
                    remaining -= content.Length;
                }
            }
            catch (InvalidDataException)
            {
                throw new ApplyException("file_budget_exceeded", "Requested blobs exceed the response budget.");
            }
        }

        return blobs;
    }

    /// <summary>
    /// Creates a minimal state snapshot for a daemon that has not applied a configuration yet.
    /// </summary>
    /// <returns>A snapshot with the configured node name and generation zero.</returns>
    private StateSnapshot CreateEmptyState()
    {
        return new StateSnapshot
        {
            NodeName = _configuration.NodeName,
            CurrentGeneration = 0,
            CurrentGenerationId = string.Empty
        };
    }

    /// <summary>
    /// Serializes a value as JSON and writes it to the response with the cache headers already set by the router.
    /// </summary>
    /// <typeparam name="T">Contract type of the value to serialize.</typeparam>
    /// <param name="context">HTTP context containing the response.</param>
    /// <param name="statusCode">HTTP status code to write.</param>
    /// <param name="value">Value to serialize as JSON.</param>
    /// <returns>A task that completes after the JSON body has been written.</returns>
    /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for T.</exception>
    /// <exception cref="OperationCanceledException">The response body cannot be written because the request was canceled.</exception>
    private static async Task WriteJsonAsync<T>(HttpContext context, int statusCode, T value)
    {
        var typeInfo = GetTypeInfo<T>();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(context.Response.Body, value, typeInfo, context.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a protocol error response through the SSH channel.
    /// </summary>
    /// <param name="context">HTTP context containing the response.</param>
    /// <param name="statusCode">HTTP status code to write.</param>
    /// <param name="code">Stable protocol error code.</param>
    /// <param name="message">Human-readable error message.</param>
    /// <param name="requestId">Identifier written to the error response.</param>
    /// <returns>A task that completes after the error response has been written.</returns>
    /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the error response.</exception>
    /// <exception cref="OperationCanceledException">The response cannot be written because the request was canceled.</exception>
    private static async Task WriteErrorAsync(
        HttpContext context,
        int statusCode,
        string code,
        string message,
        string requestId)
    {
        var error = new ErrorResponse
        {
            Code = code,
            Message = message,
            RequestId = requestId
        };
        await WriteJsonAsync(context, statusCode, error).ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves source-generated JSON metadata for a contract type.
    /// AOT serialization relies on this metadata instead of reflection.
    /// </summary>
    /// <typeparam name="T">Contract type whose metadata is requested.</typeparam>
    /// <returns>Source-generated metadata for T.</returns>
    /// <exception cref="InvalidOperationException">No JSON type information is registered for T.</exception>
    private static JsonTypeInfo<T> GetTypeInfo<T>()
    {
        return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
               ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
    }

    /// <summary>
    /// Logs an unexpected API error with the method, path, and request identifier.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Unexpected exception that triggered the error response.</param>
    /// <param name="method">HTTP method of the failing request.</param>
    /// <param name="path">Request path of the failing request.</param>
    /// <param name="requestId">Identifier correlating the request with the client.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Error,
        Message = "Unhandled API error for {Method} {Path} ({RequestId})")]
    private static partial void LogUnhandledError(
        ILogger logger,
        Exception exception,
        string method,
        string path,
        string requestId);

}
