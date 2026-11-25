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
    /// <summary>
    /// Routes version 1 HTTP requests for the daemon.
    /// The router enforces IP and rate limits, opens encrypted request envelopes, dispatches health,
    /// identity, session, and application endpoints, and writes plain or sealed JSON responses.
    /// </summary>
    public sealed partial class ApiRouter
    {
        /// <summary>
        /// Daemon configuration that supplies storage paths and security limits.
        /// </summary>
        private readonly DaemonConfiguration _configuration;
        /// <summary>
        /// Node identity advertised by the identity endpoint.
        /// </summary>
        private readonly DaemonIdentity _identity;
        /// <summary>
        /// Access control list used to reject disallowed remote addresses.
        /// </summary>
        private readonly IpAccessControl _ipAccessControl;
        /// <summary>
        /// Session service used to open requests and seal responses, or null when identity is unavailable.
        /// </summary>
        private readonly ISessionService? _sessions;
        /// <summary>
        /// State store that supplies content blobs for the files endpoint.
        /// </summary>
        private readonly StateStore _stateStore;
        /// <summary>
        /// Coordinator for planning, validation, apply, confirmation, rollback, reconciliation, and state reads.
        /// </summary>
        private readonly ApplyCoordinator _apply;
        /// <summary>
        /// Reader for Bird status, protocols, routes, and raw command output.
        /// </summary>
        private readonly BirdStatusReader _bird;
        /// <summary>
        /// Store of past operations exposed by the history endpoint.
        /// </summary>
        private readonly HistoryStore _history;
        /// <summary>
        /// Audit log used to read entries and verify the hash chain.
        /// </summary>
        private readonly AuditLog _audit;
        /// <summary>
        /// Per-client limiter for API and session handshake requests.
        /// </summary>
        private readonly RateLimiter _rateLimiter;
        /// <summary>
        /// Lockout tracker for repeated authentication failures.
        /// </summary>
        private readonly AuthFailureLockout _authLockout;
        /// <summary>
        /// Optional diagnostics service used by the diagnostics endpoint.
        /// </summary>
        private readonly DiagnosticsService? _diagnostics;
        /// <summary>
        /// Optional trust store administration service used by the trust endpoints.
        /// </summary>
        private readonly TrustAdminService? _trustAdmin;
        /// <summary>
        /// Logger used to report unhandled API errors.
        /// </summary>
        private readonly ILogger<ApiRouter> _logger;

        /// <summary>
        /// Initializes a router with the daemon services it dispatches to.
        /// The limiter and lockout stores are created under the configured storage root.
        /// </summary>
        /// <param name="configuration">Daemon configuration that supplies storage and security settings.</param>
        /// <param name="identity">Identity data returned by the identity endpoint.</param>
        /// <param name="ipAccessControl">Access control used to authorize the remote address.</param>
        /// <param name="sessions">Session service for encrypted requests, or null when unavailable.</param>
        /// <param name="stateStore">Store that provides state and content blobs.</param>
        /// <param name="apply">Coordinator that performs apply and reconciliation operations.</param>
        /// <param name="bird">Reader for Bird runtime data.</param>
        /// <param name="history">Store that provides operation history.</param>
        /// <param name="audit">Audit log used by the audit endpoint.</param>
        /// <param name="logger">Logger used for unhandled errors.</param>
        /// <param name="diagnostics">Optional diagnostics service, or null when diagnostics are unavailable.</param>
        /// <param name="trustAdmin">Optional trust administration service, or null when trust is unavailable.</param>
        /// <exception cref="ArgumentNullException">A required configuration path is null.</exception>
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

        /// <summary>
        /// Handles one HTTP request from access control through endpoint dispatch and response writing.
        /// Errors are translated to protocol error codes; request cancellation is treated as a normal outcome.
        /// </summary>
        /// <param name="context">HTTP context containing the request, identity, and response.</param>
        /// <returns>A task that completes after the response has been written or the request has been canceled.</returns>
        /// <exception cref="ApplyException">An apply or operation lookup reports a protocol error.</exception>
        /// <exception cref="BirdCommandException">Bird is unavailable while reading runtime data.</exception>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for a response type.</exception>
        /// <exception cref="OperationCanceledException">The request is canceled while an endpoint is running.</exception>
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

        /// <summary>
        /// Handles a session handshake request and applies configured authentication lockouts.
        /// Successful handshakes return the session identifier in the protocol header.
        /// </summary>
        /// <param name="context">HTTP context containing the handshake request and response.</param>
        /// <param name="requestId">Identifier written to protocol error responses.</param>
        /// <returns>A task that completes after the handshake response has been written.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the handshake response.</exception>
        /// <exception cref="OperationCanceledException">The request is canceled during the handshake.</exception>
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

        /// <summary>
        /// Determines whether a session failure reason counts as an authentication failure for lockout purposes.
        /// </summary>
        /// <param name="reason">Failure reason returned by the session service.</param>
        /// <returns>True when the failure should contribute to authentication lockout; otherwise false.</returns>
        private static bool IsAuthenticationFailure(SessionFailureReason reason)
        {
            return reason is SessionFailureReason.SignatureInvalid
                or SessionFailureReason.UntrustedIdentity
                or SessionFailureReason.PayloadDecryptFailed
                or SessionFailureReason.PayloadInvalid
                or SessionFailureReason.PayloadMismatch
                or SessionFailureReason.ReplayDetected;
        }

        /// <summary>
        /// Writes a rate-limit response for an address or identity that is temporarily locked out.
        /// The Retry-After header is set from the remaining lockout duration.
        /// </summary>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="requestId">Identifier written to the error response.</param>
        /// <param name="lockedUntil">Time until which authentication is locked.</param>
        /// <returns>A task that completes after the error response has been written.</returns>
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

        /// <summary>
        /// Validates the session header and opens the encrypted request body.
        /// Returns null after writing an error response when the header, body, or session cannot be accepted.
        /// </summary>
        /// <param name="context">HTTP context containing the encrypted request.</param>
        /// <param name="requestId">Identifier written to protocol error responses.</param>
        /// <returns>The opened request with plaintext and identity, or null when an error response was written.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the envelope type.</exception>
        /// <exception cref="OperationCanceledException">The request is canceled while the body is read.</exception>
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

        /// <summary>
        /// Deserializes a JSON request body using source-generated metadata.
        /// Oversized or invalid bodies produce an error response and return the default value.
        /// </summary>
        /// <typeparam name="T">Contract type to deserialize from the request body.</typeparam>
        /// <param name="context">HTTP context containing the request body.</param>
        /// <param name="requestId">Identifier written to protocol error responses.</param>
        /// <returns>The deserialized value, or default when the body is missing, oversized, or invalid.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for T.</exception>
        /// <exception cref="OperationCanceledException">The request is canceled while the body is read.</exception>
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

        /// <summary>
        /// Deserializes the plaintext of an opened encrypted request.
        /// Malformed JSON yields the default value so the caller can write a bad-request response.
        /// </summary>
        /// <typeparam name="T">Contract type to deserialize from the decrypted plaintext.</typeparam>
        /// <param name="opened">Opened request containing the plaintext body.</param>
        /// <returns>The deserialized value, or default when the plaintext is not valid JSON.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for T.</exception>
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

        /// <summary>
        /// Checks whether an opened request has the administrator role.
        /// A non-administrator receives a sealed forbidden response before the method returns false.
        /// </summary>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="opened">Opened request carrying the authenticated role and session.</param>
        /// <param name="requestId">Identifier written to the forbidden response.</param>
        /// <returns>True when the caller is an administrator; otherwise false.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the error response.</exception>
        /// <exception cref="OperationCanceledException">The response cannot be written because the request was canceled.</exception>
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

        /// <summary>
        /// Writes a sealed bad-request response for an invalid encrypted request body.
        /// </summary>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="opened">Opened request used to seal the response.</param>
        /// <param name="requestId">Identifier written to the error response.</param>
        /// <returns>A task that completes after the sealed response has been written.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the error response.</exception>
        /// <exception cref="OperationCanceledException">The response cannot be written because the request was canceled.</exception>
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

        /// <summary>
        /// Re-bases the acting session and writes the result of a trust store mutation.
        /// The acting session is refreshed first so its own response remains sealable after the trust version changes.
        /// </summary>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="opened">Opened request whose session is refreshed and used to seal the response.</param>
        /// <param name="mutation">Mutation result returned by the trust administration service.</param>
        /// <returns>A task that completes after the sealed mutation response has been written.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the mutation response.</exception>
        /// <exception cref="OperationCanceledException">The response cannot be written because the request was canceled.</exception>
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

        /// <summary>
        /// Writes a sealed service-unavailable response when the trust administration service is not initialized.
        /// </summary>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="opened">Opened request used to seal the response.</param>
        /// <param name="requestId">Identifier written to the error response.</param>
        /// <returns>A task that completes after the sealed response has been written.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the error response.</exception>
        /// <exception cref="OperationCanceledException">The response cannot be written because the request was canceled.</exception>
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

        /// <summary>
        /// Serializes a value and writes it as a sealed encrypted envelope.
        /// When sealing fails, an unencrypted internal-error response is written instead.
        /// </summary>
        /// <typeparam name="T">Contract type of the value to serialize and seal.</typeparam>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="opened">Opened request that supplies the session and counters.</param>
        /// <param name="statusCode">HTTP status code to write on success.</param>
        /// <param name="value">Value to serialize as the response body.</param>
        /// <returns>A task that completes after the sealed response or the seal-failure response has been written.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for T.</exception>
        /// <exception cref="OperationCanceledException">The response cannot be written because the request was canceled.</exception>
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

        /// <summary>
        /// Writes a sealed envelope with the protocol counter header and status code.
        /// The envelope is serialized as JSON through the source-generated context.
        /// </summary>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="envelope">Sealed envelope to write as the response body.</param>
        /// <param name="statusCode">HTTP status code to write.</param>
        /// <returns>A task that completes after the envelope has been serialized to the response.</returns>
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
        /// Maps a session failure reason to the protocol error code returned to clients.
        /// </summary>
        /// <param name="reason">Failure reason returned by the session service.</param>
        /// <returns>Stable protocol error code for the supplied reason.</returns>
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

        /// <summary>
        /// Checks that a request carries the required desktop client header.
        /// A missing or incorrect header produces a bad-request response and returns false.
        /// </summary>
        /// <param name="context">HTTP context containing the request and response.</param>
        /// <param name="requestId">Identifier written to the error response.</param>
        /// <returns>True when the client header is present and correct; otherwise false.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the error response.</exception>
        /// <exception cref="OperationCanceledException">The error response cannot be written because the request was canceled.</exception>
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
        /// Writes an error response that is sealed when an opened request is available.
        /// If the response has already started, no further content is written.
        /// </summary>
        /// <param name="context">HTTP context containing the response.</param>
        /// <param name="opened">Opened request used to seal the error, or null for a plain response.</param>
        /// <param name="statusCode">HTTP status code to write.</param>
        /// <param name="code">Stable protocol error code.</param>
        /// <param name="message">Human-readable error message.</param>
        /// <param name="requestId">Identifier written to the error response.</param>
        /// <returns>A task that completes after the appropriate error response has been written.</returns>
        /// <exception cref="InvalidOperationException">No source-generated JSON metadata is registered for the error response.</exception>
        /// <exception cref="OperationCanceledException">The response cannot be written because the request was canceled.</exception>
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

        /// <summary>
        /// Writes an unencrypted protocol error response.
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

        /// <summary>
        /// Holds the authenticated context produced by successfully opening an encrypted request.
        /// </summary>
        private sealed class OpenedRequest
        {
            /// <summary>
            /// Session identifier bytes used to seal responses for this request.
            /// </summary>
            public required byte[] SessionId { get; init; }

            /// <summary>
            /// Request identifier taken from the encrypted envelope.
            /// </summary>
            public required string RequestId { get; init; }

            /// <summary>
            /// Decrypted request body to deserialize into a contract type.
            /// </summary>
            public required byte[] Plaintext { get; init; }

            /// <summary>
            /// Authenticated client identity produced by the session service.
            /// </summary>
            public required string Identity { get; init; }

            /// <summary>
            /// Authenticated trust role of the client.
            /// </summary>
            public required TrustRole Role { get; init; }

            /// <summary>
            /// HTTP method that was authenticated with the envelope.
            /// </summary>
            public required string Method { get; init; }

            /// <summary>
            /// Request path that was authenticated with the envelope.
            /// </summary>
            public required string Path { get; init; }
        }
    }
}
