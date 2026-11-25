using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Daemon.Security;
using Dn42Daemon.Daemon.Versioning;
using Dn42Daemon.Security.Sessions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.Api
{
    public sealed partial class ApiRouter
    {
        private readonly DaemonConfiguration _configuration;
        private readonly DaemonIdentity _identity;
        private readonly IpAccessControl _ipAccessControl;
        private readonly ISessionService? _sessions;
        private readonly StateStore _stateStore;
        private readonly ApplyCoordinator _apply;
        private readonly BirdStatusReader _bird;
        private readonly HistoryStore _history;
        private readonly AuditLog _audit;
        private readonly RateLimiter _rateLimiter;
        private readonly AuthFailureLockout _authLockout;
        private readonly DiagnosticsService? _diagnostics;
        private readonly TrustAdminService? _trustAdmin;
        private readonly ILogger<ApiRouter> _logger;

        public ApiRouter(
            DaemonConfiguration configuration,
            DaemonIdentity identity,
            IpAccessControl ipAccessControl,
            ISessionService? sessions,
            StateStore stateStore,
            ApplyCoordinator apply,
            BirdStatusReader bird,
            HistoryStore history,
            AuditLog audit,
            ILogger<ApiRouter> logger,
            DiagnosticsService? diagnostics = null,
            TrustAdminService? trustAdmin = null)
        {
            _configuration = configuration;
            _identity = identity;
            _ipAccessControl = ipAccessControl;
            _sessions = sessions;
            _stateStore = stateStore;
            _apply = apply;
            _bird = bird;
            _history = history;
            _audit = audit;
            _diagnostics = diagnostics;
            _trustAdmin = trustAdmin;
            _rateLimiter = new RateLimiter(Path.Combine(configuration.Storage.Root, "rate-limit.tsv"));
            _authLockout = new AuthFailureLockout(Path.Combine(configuration.Storage.Root, "auth-lockout.tsv"));
            _logger = logger;
        }

        public async Task HandleAsync(HttpContext context)
        {
            var requestId = Guid.NewGuid().ToString("N");
            context.Response.Headers[ProtocolConstants.RequestIdHeader] = requestId;
            context.Response.Headers.CacheControl = "no-store";

            if (!_ipAccessControl.IsAllowed(context.Connection.RemoteIpAddress))
            {
                await WriteErrorAsync(context, StatusCodes.Status403Forbidden, "ip_not_allowed", "Remote address is not allowed.", requestId)
                    .ConfigureAwait(false);
                return;
            }

            var path = context.Request.Path.Value ?? string.Empty;
            var method = context.Request.Method;

            if (!string.Equals(path, "/v1/health", StringComparison.Ordinal))
            {
                var remote = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                var sessionKey = context.Request.Headers[ProtocolConstants.SessionHeader].ToString();
                var isHandshake = string.Equals(path, "/v1/session", StringComparison.Ordinal);
                var key = isHandshake
                    ? "handshake:" + remote
                    : "api:" + (string.IsNullOrEmpty(sessionKey) ? remote : sessionKey);
                var limit = isHandshake ? 5 : 120;
                if (!_rateLimiter.TryAcquire(key, limit, TimeSpan.FromMinutes(1), out var retryAfter))
                {
                    context.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    await WriteErrorAsync(
                        context,
                        StatusCodes.Status429TooManyRequests,
                        "rate_limited",
                        "Too many requests; retry later.",
                        requestId).ConfigureAwait(false);
                    return;
                }
            }

            OpenedRequest? opened = null;
            try
            {
                if (string.Equals(path, "/v1/health", StringComparison.Ordinal) && HttpMethods.IsGet(method))
                {
                    await WriteJsonAsync(context, StatusCodes.Status200OK, new HealthResponse
                    {
                        Version = DaemonVersionInfo.Version
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/identity", StringComparison.Ordinal) && HttpMethods.IsGet(method))
                {
                    if (!await RequireClientHeaderAsync(context, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    await WriteJsonAsync(context, StatusCodes.Status200OK, new IdentityResponse
                    {
                        NodeName = _identity.NodeName,
                        DaemonVersion = _identity.DaemonVersion,
                        ApiVersion = ProtocolConstants.ApiVersion,
                        PgpFingerprint = _identity.PgpFingerprint,
                        PgpPublicKeyArmored = _identity.PgpPublicKeyArmored,
                        AuthMethods = _identity.AuthMethods
                    }).ConfigureAwait(false);
                    return;
                }

                if (!path.StartsWith("/v1/", StringComparison.Ordinal))
                {
                    await WriteErrorAsync(context, StatusCodes.Status404NotFound, "not_found", "Endpoint not found.", requestId)
                        .ConfigureAwait(false);
                    return;
                }

                if (!await RequireClientHeaderAsync(context, requestId).ConfigureAwait(false))
                {
                    return;
                }

                if (string.Equals(path, "/v1/session", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    await HandleSessionCreateAsync(context, requestId).ConfigureAwait(false);
                    return;
                }

                opened = await OpenEnvelopeAsync(context, requestId).ConfigureAwait(false);
                if (opened is null)
                {
                    return;
                }

                if (string.Equals(path, "/v1/session/logout", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    // Seal before revoking: sealing looks the session up, so revoking first would make
                    // the acknowledgement impossible to encrypt and surface as a 500 to the client.
                    var plaintext = JsonSerializer.SerializeToUtf8Bytes(new AckResponse(), GetTypeInfo<AckResponse>());
                    var sealedResult = _sessions!.SealResponse(
                        opened.SessionId,
                        plaintext,
                        opened.RequestId,
                        opened.Method,
                        opened.Path);
                    if (!sealedResult.Success || sealedResult.Envelope is null)
                    {
                        await WriteErrorAsync(
                            context,
                            StatusCodes.Status500InternalServerError,
                            "seal_failed",
                            "Unable to seal the response.",
                            opened.RequestId).ConfigureAwait(false);
                        return;
                    }

                    _sessions.Revoke(opened.SessionId);
                    await WriteSealedAsync(context, sealedResult.Envelope, StatusCodes.Status200OK).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/status", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var state = await _apply.GetStateWithDriftAsync(context.RequestAborted).ConfigureAwait(false)
                                ?? CreateEmptyState();
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new StateResponse
                    {
                        State = state
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/state", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var state = await _apply.GetStateWithDriftAsync(context.RequestAborted).ConfigureAwait(false)
                                ?? CreateEmptyState();
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new StateResponse
                    {
                        State = state
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/plan", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<PlanRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var plan = _apply.Plan(request.Manifest);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new PlanResponse { Plan = plan })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/validate", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<ValidateRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var validation = await _apply.ValidateAsync(request.Manifest, context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, validation).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/apply", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (opened.Role != TrustRole.Admin)
                    {
                        await WriteEncryptedAsync(context, opened, StatusCodes.Status403Forbidden, new ErrorResponse
                        {
                            Code = "forbidden",
                            Message = "Administrator role is required.",
                            RequestId = requestId
                        }).ConfigureAwait(false);
                        return;
                    }

                    var request = ReadOpenedJson<ApplyRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var operation = await _apply.ApplyAsync(request.Manifest, opened.Identity, context.RequestAborted)
                        .ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new ApplyResponse { Operation = operation })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/operations/get", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<OperationRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var operation = _apply.Operations.Get(request.OperationId)
                                    ?? throw new ApplyException("operation_not_found", "Operation was not found.");
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new OperationResponse { Operation = operation })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/apply/confirm", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    var request = ReadOpenedJson<ConfirmRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var operation = await _apply.ConfirmAsync(request.OperationId, context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new OperationResponse { Operation = operation })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/apply/rollback", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    var request = ReadOpenedJson<RollbackRequest>(opened);
                    if (request?.OperationId is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var operation = await _apply.RollbackAsync(request.OperationId, context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new RollbackResponse { Operation = operation })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/reconcile", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (ReadOpenedJson<EmptyRequest>(opened) is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var changed = await _apply
                        .ReconcileAsync(opened.Identity, context.RequestAborted, requestId)
                        .ConfigureAwait(false);
                    var reconciledState = await _apply.GetStateWithDriftAsync(context.RequestAborted)
                        .ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new ReconcileResponse
                    {
                        Changed = changed,
                        State = reconciledState,
                        ReconciledAt = DateTimeOffset.UtcNow
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/diagnostics", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (_diagnostics is null)
                    {
                        await WriteEncryptedAsync(context, opened, StatusCodes.Status503ServiceUnavailable, new ErrorResponse
                        {
                            Code = "diagnostics_failed",
                            Message = "Diagnostics are not available on this daemon.",
                            RequestId = requestId
                        }).ConfigureAwait(false);
                        return;
                    }

                    if (ReadOpenedJson<EmptyRequest>(opened) is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var diagnostics = await _diagnostics.RunAsync(context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, diagnostics).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/daemon/config", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (ReadOpenedJson<EmptyRequest>(opened) is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var view = Admin.DaemonConfigProjection.Create(_configuration);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, view).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/trust/list", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (_trustAdmin is null)
                    {
                        await WriteTrustUnavailableAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    if (ReadOpenedJson<EmptyRequest>(opened) is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new TrustListResponse
                    {
                        Entries = [.. _trustAdmin.List()],
                        Version = _trustAdmin.Version
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/trust/add", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (_trustAdmin is null)
                    {
                        await WriteTrustUnavailableAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var request = ReadOpenedJson<TrustAddRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var mutation = await _trustAdmin.AddAsync(request, context.RequestAborted).ConfigureAwait(false);
                    await WriteTrustMutationAsync(context, opened, mutation).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/trust/remove", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    if (_trustAdmin is null)
                    {
                        await WriteTrustUnavailableAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var request = ReadOpenedJson<TrustRemoveRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var mutation = await _trustAdmin.RemoveAsync(request, context.RequestAborted).ConfigureAwait(false);
                    await WriteTrustMutationAsync(context, opened, mutation).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/files", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<FilesRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                    foreach (var hash in request.Hashes)
                    {
                        if (_stateStore.TryGetBlob(hash, out var content))
                        {
                            blobs[hash] = content;
                        }
                    }

                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new FilesResponse { Blobs = blobs })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/generations/rollback", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    var request = ReadOpenedJson<RollbackRequest>(opened);
                    if (request?.Generation is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var operation = await _apply.RollbackToGenerationAsync(
                        request.Generation.Value,
                        opened.Identity,
                        context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new OperationResponse { Operation = operation })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/generations/list", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<GenerationsRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var generations = Admin.GenerationCatalog.List(_stateStore, request.Limit);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new GenerationsResponse
                    {
                        Generations = [.. generations]
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/generations/get", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<GenerationRequest>(opened);
                    if (request is null || request.Generation <= 0)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var record = Admin.GenerationCatalog.Get(_stateStore, request.Generation);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, record).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/audit", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (!await RequireAdminAsync(context, opened, requestId).ConfigureAwait(false))
                    {
                        return;
                    }

                    var request = ReadOpenedJson<AuditRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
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
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new AuditResponse
                    {
                        Entries = [.. entries],
                        ChainValid = chain.Valid,
                        ChainLength = chain.Count,
                        ChainError = chain.Error
                    }).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/history", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<HistoryRequest>(opened);
                    var entries = _history.Read(request?.Limit ?? 20);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, new HistoryResponse { Entries = [.. entries] })
                        .ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/bird/config", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (ReadOpenedJson<BirdStatusRequest>(opened) is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var config = await _apply.GetGeneratedBirdConfigAsync(context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, config).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/network/state", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (ReadOpenedJson<StateRequest>(opened) is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var network = await _apply.GetNetworkStateAsync(context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, network).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/bird/status", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    if (ReadOpenedJson<BirdStatusRequest>(opened) is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var status = await _bird.ReadStatusAsync(context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, status).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/bird/protocols", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<BirdProtocolsRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var protocols = await _bird.ReadProtocolsAsync(request.IncludeAll, request.ProtocolName, context.RequestAborted)
                        .ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, protocols).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/bird/routes", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<BirdRoutesRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var routes = await _bird.ReadRoutesAsync(request, context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, routes).ConfigureAwait(false);
                    return;
                }

                if (string.Equals(path, "/v1/bird/raw", StringComparison.Ordinal) && HttpMethods.IsPost(method))
                {
                    var request = ReadOpenedJson<BirdRawRequest>(opened);
                    if (request is null)
                    {
                        await WriteBadInnerRequestAsync(context, opened, requestId).ConfigureAwait(false);
                        return;
                    }

                    var raw = await _bird.ReadRawAsync(request, context.RequestAborted).ConfigureAwait(false);
                    await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, raw).ConfigureAwait(false);
                    return;
                }

                await WriteEncryptedAsync(
                    context,
                    opened,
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
                    "generation_conflict" or "pending_confirmation" or "drift_detected" => StatusCodes.Status409Conflict,
                    "validation_failed" or "invalid_manifest" or "invalid_blob" or "schema_unsupported" or "missing_secret" => StatusCodes.Status422UnprocessableEntity,
                    _ => StatusCodes.Status400BadRequest
                };
                await WriteErrorForRequestAsync(context, opened, statusCode, exception.Code, exception.Message, requestId)
                    .ConfigureAwait(false);
            }
            catch (BirdCommandException exception)
            {
                await WriteErrorForRequestAsync(
                    context,
                    opened,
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
                    await WriteErrorForRequestAsync(
                        context,
                        opened,
                        StatusCodes.Status500InternalServerError,
                        "internal_error",
                        "Internal server error.",
                        requestId).ConfigureAwait(false);
                }
            }
        }

        private async Task HandleSessionCreateAsync(HttpContext context, string requestId)
        {
            if (_sessions is null)
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status503ServiceUnavailable,
                    "identity_unavailable",
                    "The daemon identity is not initialized.",
                    requestId).ConfigureAwait(false);
                return;
            }

            var remote = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var ipKey = "ip:" + remote;
            if (_authLockout.IsLocked(ipKey, out var lockedUntil))
            {
                await WriteLockedAsync(context, requestId, lockedUntil).ConfigureAwait(false);
                return;
            }

            var request = await ReadJsonAsync<SessionRequest>(context, requestId).ConfigureAwait(false);
            if (request is null)
            {
                return;
            }

            var identityKey = "identity:" + request.ClientIdentity;
            if (_authLockout.IsLocked(identityKey, out lockedUntil))
            {
                await WriteLockedAsync(context, requestId, lockedUntil).ConfigureAwait(false);
                return;
            }

            var result = await _sessions.CreateSessionAsync(request, context.RequestAborted).ConfigureAwait(false);
            if (!result.Success || result.Response is null)
            {
                if (IsAuthenticationFailure(result.Failure))
                {
                    _authLockout.RecordFailure(ipKey);
                    _authLockout.RecordFailure(identityKey);
                }

                await WriteErrorAsync(
                    context,
                    StatusCodes.Status401Unauthorized,
                    MapFailure(result.Failure),
                    "Session handshake rejected.",
                    requestId).ConfigureAwait(false);
                return;
            }

            _authLockout.RecordSuccess(ipKey);
            _authLockout.RecordSuccess(identityKey);
            context.Response.Headers[ProtocolConstants.SessionHeader] = Base64Url.Encode(result.Response.SessionId);
            await WriteJsonAsync(context, StatusCodes.Status200OK, result.Response).ConfigureAwait(false);
        }

        private static bool IsAuthenticationFailure(SessionFailureReason reason)
        {
            return reason is SessionFailureReason.SignatureInvalid
                or SessionFailureReason.UntrustedIdentity
                or SessionFailureReason.PayloadDecryptFailed
                or SessionFailureReason.PayloadInvalid
                or SessionFailureReason.PayloadMismatch
                or SessionFailureReason.ReplayDetected;
        }

        private static async Task WriteLockedAsync(
            HttpContext context,
            string requestId,
            DateTimeOffset lockedUntil)
        {
            var retry = Math.Max(1, (int)Math.Ceiling((lockedUntil - DateTimeOffset.UtcNow).TotalSeconds));
            context.Response.Headers.RetryAfter = retry.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await WriteErrorAsync(
                context,
                StatusCodes.Status429TooManyRequests,
                "auth_locked",
                "Authentication is temporarily locked after repeated failures.",
                requestId).ConfigureAwait(false);
        }

        private async Task<OpenedRequest?> OpenEnvelopeAsync(HttpContext context, string requestId)
        {
            if (_sessions is null)
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status503ServiceUnavailable,
                    "identity_unavailable",
                    "The daemon identity is not initialized.",
                    requestId).ConfigureAwait(false);
                return null;
            }

            // Validate the header before reading the body: an absent or wrong-length session id is an
            // authentication problem (401) even when the body is also malformed, and it keeps the
            // response independent of request-body parsing.
            if (!Base64Url.TryDecode(context.Request.Headers[ProtocolConstants.SessionHeader].ToString(), out var sessionId) ||
                sessionId is null ||
                sessionId.Length != ProtocolConstants.SessionIdBytes)
            {
                await WriteErrorAsync(context, StatusCodes.Status401Unauthorized, "session_required", "A valid session header is required.", requestId)
                    .ConfigureAwait(false);
                return null;
            }

            var envelope = await ReadJsonAsync<EncryptedEnvelope>(context, requestId).ConfigureAwait(false);
            if (envelope is null)
            {
                return null;
            }

            var method = context.Request.Method;
            var path = context.Request.Path.Value ?? string.Empty;
            var result = _sessions.OpenRequest(sessionId, envelope, method, path);
            if (!result.Success)
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status401Unauthorized,
                    MapFailure(result.Failure),
                    "Encrypted request rejected.",
                    requestId).ConfigureAwait(false);
                return null;
            }

            return new OpenedRequest
            {
                SessionId = sessionId,
                RequestId = envelope.RequestId,
                Plaintext = result.Plaintext,
                Identity = result.Identity,
                Role = result.Role,
                Method = method,
                Path = path
            };
        }

        private async Task<T?> ReadJsonAsync<T>(HttpContext context, string requestId)
        {
            if (context.Request.ContentLength > _configuration.Security.MaxBodyBytes)
            {
                await WriteErrorAsync(context, StatusCodes.Status413PayloadTooLarge, "body_too_large", "Request body is too large.", requestId)
                    .ConfigureAwait(false);
                return default;
            }

            try
            {
                var value = await JsonSerializer.DeserializeAsync(
                    context.Request.Body,
                    GetTypeInfo<T>(),
                    context.RequestAborted).ConfigureAwait(false);
                if (value is null)
                {
                    await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_json", "Request body is required.", requestId)
                        .ConfigureAwait(false);
                }

                return value;
            }
            catch (JsonException)
            {
                await WriteErrorAsync(context, StatusCodes.Status400BadRequest, "invalid_json", "Request body is not valid JSON.", requestId)
                    .ConfigureAwait(false);
                return default;
            }
        }

        private static T? ReadOpenedJson<T>(OpenedRequest opened)
        {
            try
            {
                return JsonSerializer.Deserialize(opened.Plaintext, GetTypeInfo<T>());
            }
            catch (JsonException)
            {
                return default;
            }
        }

        private async Task<bool> RequireAdminAsync(
            HttpContext context,
            OpenedRequest opened,
            string requestId)
        {
            if (opened.Role == TrustRole.Admin)
            {
                return true;
            }

            await WriteEncryptedAsync(context, opened, StatusCodes.Status403Forbidden, new ErrorResponse
            {
                Code = "forbidden",
                Message = "Administrator role is required.",
                RequestId = requestId
            }).ConfigureAwait(false);
            return false;
        }

        private async Task WriteBadInnerRequestAsync(
            HttpContext context,
            OpenedRequest opened,
            string requestId)
        {
            await WriteEncryptedAsync(
                context,
                opened,
                StatusCodes.Status400BadRequest,
                new ErrorResponse
                {
                    Code = "invalid_request",
                    Message = "The encrypted request body is invalid or missing.",
                    RequestId = requestId
                }).ConfigureAwait(false);
        }

        private async Task WriteTrustMutationAsync(
            HttpContext context,
            OpenedRequest opened,
            TrustMutationResponse mutation)
        {
            // A successful mutation bumps the trust store version, which invalidates every session on
            // its next request. Re-base the acting session first so its own response can be sealed;
            // other sessions still receive trust_changed as designed.
            _sessions!.RefreshTrustVersion(opened.SessionId);
            await WriteEncryptedAsync(context, opened, StatusCodes.Status200OK, mutation).ConfigureAwait(false);
        }

        private async Task WriteTrustUnavailableAsync(
            HttpContext context,
            OpenedRequest opened,
            string requestId)
        {
            await WriteEncryptedAsync(
                context,
                opened,
                StatusCodes.Status503ServiceUnavailable,
                new ErrorResponse
                {
                    Code = "trust_store_unavailable",
                    Message = "The trust store is not initialized on this daemon.",
                    RequestId = requestId
                }).ConfigureAwait(false);
        }

        private async Task WriteEncryptedAsync<T>(
            HttpContext context,
            OpenedRequest opened,
            int statusCode,
            T value)
        {
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(value, GetTypeInfo<T>());
            var sealedResult = _sessions!.SealResponse(
                opened.SessionId,
                plaintext,
                opened.RequestId,
                opened.Method,
                opened.Path);
            if (!sealedResult.Success || sealedResult.Envelope is null)
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status500InternalServerError,
                    "seal_failed",
                    "Unable to seal the response.",
                    opened.RequestId).ConfigureAwait(false);
                return;
            }

            await WriteSealedAsync(context, sealedResult.Envelope, statusCode).ConfigureAwait(false);
        }

        private static Task WriteSealedAsync(
            HttpContext context,
            EncryptedEnvelope envelope,
            int statusCode)
        {
            context.Response.StatusCode = statusCode;
            context.Response.Headers[ProtocolConstants.CounterHeader] =
                envelope.Counter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return WriteJsonAsync(context, statusCode, envelope);
        }

        private StateSnapshot CreateEmptyState()
        {
            return new StateSnapshot
            {
                NodeName = _configuration.NodeName,
                CurrentGeneration = 0,
                CurrentGenerationId = string.Empty
            };
        }

        private static string MapFailure(SessionFailureReason reason)
        {
            return reason switch
            {
                SessionFailureReason.None => "unknown",
                SessionFailureReason.TooManySessions => "too_many_sessions",
                SessionFailureReason.UnknownSession => "session_unknown",
                SessionFailureReason.SessionExpired => "session_expired",
                SessionFailureReason.TrustChanged => "trust_changed",
                SessionFailureReason.CounterRejected => "counter_rejected",
                SessionFailureReason.DecryptionFailed => "decryption_failed",
                SessionFailureReason.EnvelopeInvalid => "envelope_invalid",
                SessionFailureReason.SignatureInvalid => "signature_invalid",
                SessionFailureReason.UntrustedIdentity => "untrusted_identity",
                SessionFailureReason.ReplayDetected => "replay_detected",
                SessionFailureReason.RequestExpired => "request_expired",
                SessionFailureReason.RequestNotYetValid => "request_not_yet_valid",
                SessionFailureReason.PayloadDecryptFailed => "payload_decrypt_failed",
                SessionFailureReason.PayloadInvalid => "payload_invalid",
                SessionFailureReason.PayloadMismatch => "payload_mismatch",
                SessionFailureReason.PayloadTooLarge => "payload_too_large",
                SessionFailureReason.SigningFailed => "signing_failed",
                SessionFailureReason.InternalError => "internal_error",
                _ => "invalid_request"
            };
        }

        private static async Task<bool> RequireClientHeaderAsync(HttpContext context, string requestId)
        {
            if (string.Equals(
                    context.Request.Headers[ProtocolConstants.ClientHeader].ToString(),
                    ProtocolConstants.ClientHeaderValue,
                    StringComparison.Ordinal))
            {
                return true;
            }

            await WriteErrorAsync(
                context,
                StatusCodes.Status400BadRequest,
                "client_header_required",
                $"Header {ProtocolConstants.ClientHeader} is required.",
                requestId).ConfigureAwait(false);
            return false;
        }

        private static async Task WriteJsonAsync<T>(HttpContext context, int statusCode, T value)
        {
            var typeInfo = GetTypeInfo<T>();
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json; charset=utf-8";
            await JsonSerializer.SerializeAsync(context.Response.Body, value, typeInfo, context.RequestAborted)
                .ConfigureAwait(false);
        }

        private async Task WriteErrorForRequestAsync(
            HttpContext context,
            OpenedRequest? opened,
            int statusCode,
            string code,
            string message,
            string requestId)
        {
            if (opened is null || context.Response.HasStarted)
            {
                if (!context.Response.HasStarted)
                {
                    await WriteErrorAsync(context, statusCode, code, message, requestId).ConfigureAwait(false);
                }

                return;
            }

            await WriteEncryptedAsync(context, opened, statusCode, new ErrorResponse
            {
                Code = code,
                Message = message,
                RequestId = requestId
            }).ConfigureAwait(false);
        }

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

        private static JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }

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

        private sealed class OpenedRequest
        {
            public required byte[] SessionId { get; init; }

            public required string RequestId { get; init; }

            public required byte[] Plaintext { get; init; }

            public required string Identity { get; init; }

            public required TrustRole Role { get; init; }

            public required string Method { get; init; }

            public required string Path { get; init; }
        }
    }
}
