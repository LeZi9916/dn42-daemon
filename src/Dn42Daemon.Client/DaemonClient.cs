using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Pgp;
using Dn42Daemon.Security.Protocol;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Client
{
    /// <summary>
    /// A client for the dn42 daemon protocol, handling handshake, encrypted envelopes and node management calls.
    /// </summary>
    public sealed class DaemonClient : IAsyncDisposable, IBatchNodeClient
    {
        /// <summary>
        /// The HTTP client used for requests to the connected node.
        /// </summary>
        private HttpClient? _http;
        /// <summary>
        /// The SSH tunnel used for the current connection, when enabled.
        /// </summary>
        private SshTunnel? _tunnel;
        /// <summary>
        /// The negotiated session used to encrypt and authenticate requests.
        /// </summary>
        private ClientSession? _session;
        /// <summary>
        /// The daemon's public key material, used to verify server signatures.
        /// </summary>
        private PgpPublicKeyMaterial? _nodeKey;
        /// <summary>
        /// The OpenPGP fingerprint of the connected daemon.
        /// </summary>
        private string _nodeFingerprint = string.Empty;
        /// <summary>
        /// The name of the connected daemon node.
        /// </summary>
        private string _nodeName = string.Empty;
        /// <summary>
        /// Tracks whether <see cref="DisposeAsync"/> has already run.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Gets a value indicating whether an active session has been established.
        /// </summary>
        public bool IsConnected => _session is not null;

        /// <summary>
        /// Gets the name of the connected daemon node.
        /// </summary>
        public string NodeName => _nodeName;

        /// <summary>
        /// Gets the OpenPGP fingerprint of the connected daemon.
        /// </summary>
        public string NodeFingerprint => _nodeFingerprint;

        /// <summary>
        /// Connects to a daemon, verifies its identity and negotiates an encrypted session.
        /// </summary>
        /// <param name="profile">The connection settings, including the pinned fingerprint and node name.</param>
        /// <param name="identity">The client identity used to authenticate and encrypt the session key.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the daemon's identity response.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="profile"/> or <paramref name="identity"/> is null.</exception>
        /// <exception cref="DaemonClientException">Thrown when the profile is invalid, the daemon identity does not match the pin, or the handshake fails.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public async Task<IdentityResponse> ConnectAsync(
            ClientConnectionProfile profile,
            IClientIdentity identity,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(identity);
            await DisconnectAsync().ConfigureAwait(false);

            Uri baseAddress;
            if (profile.UseSshTunnel)
            {
                if (string.IsNullOrWhiteSpace(profile.SshHost) || string.IsNullOrWhiteSpace(profile.SshUser))
                {
                    throw new DaemonClientException("invalid_profile", "SSH tunnel requires host and user.");
                }

                _tunnel = await SshTunnel.StartAsync(
                    profile.SshHost,
                    profile.SshUser,
                    profile.SshPort,
                    profile.RemotePort,
                    profile.SshIdentityFile,
                    cancellationToken).ConfigureAwait(false);
                baseAddress = _tunnel.LocalBaseAddress;
            }
            else
            {
                baseAddress = profile.BaseAddress;
            }

            _http = new HttpClient
            {
                BaseAddress = baseAddress,
                Timeout = Timeout.InfiniteTimeSpan
            };
            _http.DefaultRequestHeaders.Add(ProtocolConstants.ClientHeader, ProtocolConstants.ClientHeaderValue);

            var identityResponse = await GetIdentityAsync(cancellationToken).ConfigureAwait(false);
            if (!string.Equals(identityResponse.NodeName, profile.NodeName, StringComparison.Ordinal))
            {
                throw new DaemonClientException(
                    "node_mismatch",
                    $"Daemon reports node '{identityResponse.NodeName}', expected '{profile.NodeName}'.");
            }

            if (!string.Equals(identityResponse.PgpFingerprint, profile.PinnedPgpFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                throw new DaemonClientException(
                    "fingerprint_mismatch",
                    $"Daemon fingerprint '{identityResponse.PgpFingerprint}' does not match the pinned fingerprint.");
            }

            _nodeFingerprint = identityResponse.PgpFingerprint;
            _nodeName = identityResponse.NodeName;
            var armoredKey = profile.PinnedPgpPublicKeyArmored ?? identityResponse.PgpPublicKeyArmored;
            _nodeKey = PgpPublicKeyMaterial.Import(armoredKey);
            if (!string.Equals(_nodeKey.Fingerprint, _nodeFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                throw new DaemonClientException("fingerprint_mismatch", "Pinned public key does not match the pinned fingerprint.");
            }

            var sessionId = RandomNumberGenerator.GetBytes(ProtocolConstants.SessionIdBytes);
            var clientNonce = RandomNumberGenerator.GetBytes(ProtocolConstants.NonceBytes);
            var sessionKey = RandomNumberGenerator.GetBytes(ProtocolConstants.SessionKeyBytes);
            var ephemeral = X25519.GenerateKeyPair();
            var issuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var expiresAt = issuedAt + ProtocolConstants.MaxHandshakeLifetimeSeconds;
            var payload = new SessionKeyPayload
            {
                SessionId = sessionId,
                SessionKey = sessionKey,
                ClientNonce = clientNonce,
                ClientIdentity = identity.Identity,
                IssuedAt = issuedAt,
                ExpiresAt = expiresAt,
                NodeName = profile.NodeName
            };
            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, GetTypeInfo<SessionKeyPayload>());
            var encryptedSessionKey = await identity.EncryptSessionKeyAsync(
                payloadBytes,
                armoredKey,
                cancellationToken).ConfigureAwait(false);

            var request = new SessionRequest
            {
                AuthMethod = identity.Method,
                ClientIdentity = identity.Identity,
                SessionId = sessionId,
                ClientNonce = clientNonce,
                IssuedAt = issuedAt,
                ExpiresAt = expiresAt,
                EncryptedSessionKey = encryptedSessionKey,
                ClientEphemeralPublicKey = ephemeral.PublicKey
            };
            var handshakeBytes = SessionCanonicalizer.BuildHandshakeBytes(request, profile.NodeName);
            request.Signature = await identity.SignAsync(handshakeBytes, cancellationToken).ConfigureAwait(false);

            var response = await PostJsonAsync<SessionRequest, SessionResponse>(
                "/v1/session",
                request,
                cancellationToken).ConfigureAwait(false);
            if (!string.Equals(Base64Url.Encode(response.SessionId), Base64Url.Encode(sessionId), StringComparison.Ordinal))
            {
                throw new DaemonClientException("session_mismatch", "Server returned a different session id.");
            }

            if (response.ServerEphemeralPublicKey.Length != X25519.KeyBytes)
            {
                throw new DaemonClientException(
                    "forward_secrecy_unavailable",
                    "Server did not return an X25519 ephemeral public key.");
            }

            var ephemeralSharedSecret = X25519.DeriveSharedSecret(
                ephemeral.PrivateKey,
                response.ServerEphemeralPublicKey);
            var effectiveSessionKey = SessionKeyDerivation.DeriveForwardSecretKey(
                ephemeralSharedSecret,
                sessionKey);
            var transcriptHash = SessionCanonicalizer.ComputeTranscriptHash(handshakeBytes);
            var expectedHmac = SessionKeyDerivation.ComputeServerConfirmation(effectiveSessionKey, transcriptHash, response.ServerNonce);
            if (!CryptographicOperations.FixedTimeEquals(expectedHmac, response.Hmac))
            {
                throw new DaemonClientException("session_hmac_invalid", "Server confirmation HMAC is invalid.");
            }

            if (!string.IsNullOrWhiteSpace(response.ServerIdentity) &&
                response.ServerIdentity.StartsWith("pgp:", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(response.ServerIdentity[4..], _nodeFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                throw new DaemonClientException("server_identity_mismatch", "Server identity does not match the pinned fingerprint.");
            }

            if (response.Signature.Length > 0)
            {
                var responseBytes = SessionCanonicalizer.BuildResponseBytes(response, transcriptHash);
                if (!_nodeKey.VerifyDetached(responseBytes, response.Signature))
                {
                    throw new DaemonClientException("server_signature_invalid", "Server response signature is invalid.");
                }
            }

            _session = new ClientSession
            {
                SessionId = sessionId,
                RequestKey = SessionKeyDerivation.DeriveRequestKey(effectiveSessionKey, transcriptHash),
                ResponseKey = SessionKeyDerivation.DeriveResponseKey(effectiveSessionKey, transcriptHash)
            };
            CryptographicOperations.ZeroMemory(sessionKey);
            CryptographicOperations.ZeroMemory(effectiveSessionKey);
            CryptographicOperations.ZeroMemory(ephemeralSharedSecret);
            CryptographicOperations.ZeroMemory(ephemeral.PrivateKey);
            return identityResponse;
        }

        /// <summary>
        /// Drops the current session, disposes the HTTP client and tears down any SSH tunnel.
        /// </summary>
        /// <returns>A task that completes when the connection has been fully released.</returns>
        public async Task DisconnectAsync()
        {
            _session = null;
            _nodeKey = null;
            _http?.Dispose();
            _http = null;
            if (_tunnel is not null)
            {
                await _tunnel.DisposeAsync().ConfigureAwait(false);
                _tunnel = null;
            }
        }

        /// <summary>
        /// Reads the identity document from the daemon without requiring a session.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the daemon's identity response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error or returns an empty response.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public async Task<IdentityResponse> GetIdentityAsync(CancellationToken cancellationToken)
        {
            using var response = await GetAsync("/v1/identity", cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            return await ReadJsonAsync<IdentityResponse>(response, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Reads <c>/v1/health</c>. Works without a session and without the client header, which makes
        /// it the cheapest way to check reachability and daemon version before trusting anything else.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the daemon's health response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error or returns an empty response.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public async Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken)
        {
            using var response = await GetAsync("/v1/health", cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            return await ReadJsonAsync<HealthResponse>(response, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Revokes the session on the daemon. The local session is dropped even when the call fails
        /// (for example because the session already expired), so the client never keeps using a
        /// session the daemon may have forgotten.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the daemon's acknowledgement.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error or the client is not connected.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public async Task<AckResponse> LogoutAsync(CancellationToken cancellationToken)
        {
            try
            {
                return await SendAsync<EmptyRequest, AckResponse>(
                    "/v1/session/logout",
                    new EmptyRequest(),
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _session = null;
            }
        }

        /// <summary>
        /// Reads the current configuration state from the connected daemon.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the daemon state response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<StateResponse> GetStateAsync(CancellationToken cancellationToken)
        {
            return SendAsync<StateRequest, StateResponse>("/v1/state", new StateRequest(), cancellationToken);
        }

        /// <summary>
        /// Computes the changes a manifest would make without applying them.
        /// </summary>
        /// <param name="manifest">The manifest to plan.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the computed plan.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<PlanResponse> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return SendAsync<PlanRequest, PlanResponse>("/v1/plan", new PlanRequest { Manifest = manifest }, cancellationToken);
        }

        /// <summary>
        /// Validates a manifest against the daemon's current configuration.
        /// </summary>
        /// <param name="manifest">The manifest to validate.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the validation result.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return SendAsync<ValidateRequest, ValidateResponse>("/v1/validate", new ValidateRequest { Manifest = manifest }, cancellationToken);
        }

        /// <summary>
        /// Applies a manifest to the daemon configuration.
        /// </summary>
        /// <param name="manifest">The manifest to apply.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the apply operation details.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return SendAsync<ApplyRequest, ApplyResponse>("/v1/apply", new ApplyRequest { Manifest = manifest }, cancellationToken);
        }

        /// <summary>
        /// Retrieves a previously recorded apply operation by its identifier.
        /// </summary>
        /// <param name="operationId">The identifier of the operation to retrieve.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the operation details.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<OperationResponse> GetOperationAsync(string operationId, CancellationToken cancellationToken)
        {
            return SendAsync<OperationRequest, OperationResponse>(
                "/v1/operations/get",
                new OperationRequest { OperationId = operationId },
                cancellationToken);
        }

        /// <summary>
        /// Confirms a pending two-phase apply operation.
        /// </summary>
        /// <param name="operationId">The identifier of the operation to confirm.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the confirmed operation details.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<OperationResponse> ConfirmAsync(string operationId, CancellationToken cancellationToken)
        {
            return SendAsync<ConfirmRequest, OperationResponse>(
                "/v1/apply/confirm",
                new ConfirmRequest { OperationId = operationId },
                cancellationToken);
        }

        /// <summary>
        /// Rolls back a pending apply operation.
        /// </summary>
        /// <param name="operationId">The identifier of the operation to roll back.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the rollback result.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<RollbackResponse> RollbackAsync(string operationId, CancellationToken cancellationToken)
        {
            return SendAsync<RollbackRequest, RollbackResponse>(
                "/v1/apply/rollback",
                new RollbackRequest { OperationId = operationId },
                cancellationToken);
        }

        /// <summary>
        /// Reads the most recent audit history entries.
        /// </summary>
        /// <param name="limit">The maximum number of entries to return.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the history response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<HistoryResponse> GetHistoryAsync(int limit, CancellationToken cancellationToken)
        {
            return SendAsync<HistoryRequest, HistoryResponse>("/v1/history", new HistoryRequest { Limit = limit }, cancellationToken);
        }

        /// <summary>
        /// Reads the current status of the Bird routing daemon.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the Bird status response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<BirdStatusResponse> GetBirdStatusAsync(CancellationToken cancellationToken)
        {
            return SendAsync<BirdStatusRequest, BirdStatusResponse>("/v1/bird/status", new BirdStatusRequest(), cancellationToken);
        }

        /// <summary>
        /// Reads the Bird configuration currently generated on the daemon.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the generated configuration response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken)
        {
            return SendAsync<BirdStatusRequest, GeneratedBirdConfResponse>(
                "/v1/bird/config",
                new BirdStatusRequest(),
                cancellationToken);
        }

        /// <summary>
        /// Reads the daemon's view of the managed network state.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the network state response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
        {
            return SendAsync<StateRequest, NetworkStateResponse>(
                "/v1/network/state",
                new StateRequest(),
                cancellationToken);
        }

        /// <summary>
        /// Fetches file contents from the daemon by their content hashes.
        /// </summary>
        /// <param name="hashes">The content hashes of the files to fetch.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the requested files.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="hashes"/> is null.</exception>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<FilesResponse> GetFilesAsync(
            IReadOnlyList<string> hashes,
            CancellationToken cancellationToken)
        {
            return SendAsync<FilesRequest, FilesResponse>(
                "/v1/files",
                new FilesRequest { Hashes = [.. hashes] },
                cancellationToken);
        }

        /// <summary>
        /// Reads audit log entries, optionally filtered by month.
        /// </summary>
        /// <param name="month">An optional month filter in <c>yyyy-MM</c> form.</param>
        /// <param name="limit">The maximum number of entries to return.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the audit response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<AuditResponse> GetAuditAsync(
            string? month,
            int limit,
            CancellationToken cancellationToken)
        {
            return SendAsync<AuditRequest, AuditResponse>(
                "/v1/audit",
                new AuditRequest { Month = month, Limit = limit },
                cancellationToken);
        }

        /// <summary>
        /// Rolls the daemon configuration back to a specific generation.
        /// </summary>
        /// <param name="generation">The generation number to roll back to.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the rollback operation details.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<OperationResponse> RollbackToGenerationAsync(
            long generation,
            CancellationToken cancellationToken)
        {
            return SendAsync<RollbackRequest, OperationResponse>(
                "/v1/generations/rollback",
                new RollbackRequest { Generation = generation },
                cancellationToken);
        }

        /// <summary>
        /// Reads the Bird protocols reported by the daemon.
        /// </summary>
        /// <param name="includeAll">Whether to include protocols that are not currently active.</param>
        /// <param name="protocolName">An optional protocol name to filter the results.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the Bird protocols response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<BirdProtocolsResponse> GetBirdProtocolsAsync(
            bool includeAll,
            string? protocolName,
            CancellationToken cancellationToken)
        {
            return SendAsync<BirdProtocolsRequest, BirdProtocolsResponse>(
                "/v1/bird/protocols",
                new BirdProtocolsRequest { IncludeAll = includeAll, ProtocolName = protocolName },
                cancellationToken);
        }

        /// <summary>
        /// Reads Bird routing tables using a caller-supplied request.
        /// </summary>
        /// <param name="request">The query parameters for the route lookup.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the Bird routes response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<BirdRoutesResponse> GetBirdRoutesAsync(
            BirdRoutesRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<BirdRoutesRequest, BirdRoutesResponse>("/v1/bird/routes", request, cancellationToken);
        }

        /// <summary>
        /// Runs a raw Bird command using a caller-supplied request.
        /// </summary>
        /// <param name="request">The command and options to send to Bird.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the raw Bird response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<BirdRawResponse> GetBirdRawAsync(
            BirdRawRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<BirdRawRequest, BirdRawResponse>("/v1/bird/raw", request, cancellationToken);
        }

        /// <summary>
        /// Asks the daemon to reconcile its configuration with the observed network state.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the reconciliation result.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, ReconcileResponse>(
                "/v1/reconcile",
                new EmptyRequest(),
                cancellationToken);
        }

        /// <summary>
        /// Lists the most recent configuration generations.
        /// </summary>
        /// <param name="limit">The maximum number of generations to return.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the generations response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<GenerationsResponse> GetGenerationsAsync(int limit, CancellationToken cancellationToken)
        {
            return SendAsync<GenerationsRequest, GenerationsResponse>(
                "/v1/generations/list",
                new GenerationsRequest { Limit = limit },
                cancellationToken);
        }

        /// <summary>
        /// Reads a single configuration generation by number.
        /// </summary>
        /// <param name="generation">The generation number to retrieve.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the generation record.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken)
        {
            return SendAsync<GenerationRequest, GenerationRecord>(
                "/v1/generations/get",
                new GenerationRequest { Generation = generation },
                cancellationToken);
        }

        /// <summary>
        /// Reads diagnostic information collected by the daemon.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the diagnostics response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, DiagnosticsResponse>(
                "/v1/diagnostics",
                new EmptyRequest(),
                cancellationToken);
        }

        /// <summary>
        /// Reads the daemon's effective configuration view.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the daemon configuration view.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, DaemonConfigView>(
                "/v1/daemon/config",
                new EmptyRequest(),
                cancellationToken);
        }

        /// <summary>
        /// Lists the daemon's trusted client entries.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the trust list response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<TrustListResponse> GetTrustEntriesAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, TrustListResponse>(
                "/v1/trust/list",
                new EmptyRequest(),
                cancellationToken);
        }

        /// <summary>
        /// Adds a new entry to the daemon's trust list.
        /// </summary>
        /// <param name="request">The entry to add.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the mutation result.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<TrustMutationResponse> AddTrustEntryAsync(
            TrustAddRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<TrustAddRequest, TrustMutationResponse>("/v1/trust/add", request, cancellationToken);
        }

        /// <summary>
        /// Removes an entry from the daemon's trust list.
        /// </summary>
        /// <param name="request">The entry to remove.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the mutation result.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<TrustMutationResponse> RemoveTrustEntryAsync(
            TrustRemoveRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<TrustRemoveRequest, TrustMutationResponse>("/v1/trust/remove", request, cancellationToken);
        }

        /// <summary>
        /// Disconnects from the daemon and releases all held resources.
        /// </summary>
        /// <returns>A value task that completes when cleanup is finished.</returns>
        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await DisconnectAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Sends an encrypted request envelope and decrypts the daemon's response envelope.
        /// </summary>
        /// <typeparam name="TRequest">The type of the request payload.</typeparam>
        /// <typeparam name="TResponse">The type of the expected response payload.</typeparam>
        /// <param name="path">The relative API path to post to.</param>
        /// <param name="request">The request payload to serialize and encrypt.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the decrypted response payload.</returns>
        /// <exception cref="DaemonClientException">Thrown when the client is not connected, encryption fails, or the daemon reports an error.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private async Task<TResponse> SendAsync<TRequest, TResponse>(
            string path,
            TRequest request,
            CancellationToken cancellationToken)
        {
            var session = _session
                          ?? throw new DaemonClientException("not_connected", "The client is not connected.");
            var requestId = Guid.NewGuid().ToString("N");
            var counter = session.NextRequestCounter;
            var plaintext = JsonSerializer.SerializeToUtf8Bytes(request, GetTypeInfo<TRequest>());
            var encrypted = EnvelopeCrypto.Encrypt(
                session.RequestKey,
                EnvelopeDirection.ClientToServer,
                ProtocolConstants.Version,
                counter,
                session.SessionId,
                "POST",
                path,
                requestId,
                plaintext);
            if (!encrypted.Success)
            {
                throw new DaemonClientException("encrypt_failed", $"Unable to encrypt request: {encrypted.Failure}.");
            }

            var envelope = new EncryptedEnvelope
            {
                Sid = Base64Url.Encode(session.SessionId),
                Counter = counter,
                RequestId = requestId,
                Ciphertext = encrypted.Ciphertext,
                Tag = encrypted.Tag
            };
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = CreateJsonContent(envelope, GetTypeInfo<EncryptedEnvelope>())
            };
            httpRequest.Headers.Add(ProtocolConstants.SessionHeader, Base64Url.Encode(session.SessionId));
            using var httpResponse = await SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            var responseBytes = await ReadResponseBytesAsync(httpResponse, cancellationToken).ConfigureAwait(false);
            var responseEnvelope = Deserialize<EncryptedEnvelope>(responseBytes);

            if (!httpResponse.IsSuccessStatusCode)
            {
                if (responseEnvelope is not null &&
                    string.Equals(responseEnvelope.Sid, Base64Url.Encode(session.SessionId), StringComparison.Ordinal) &&
                    responseEnvelope.Counter == session.NextResponseCounter)
                {
                    var errorDecrypted = EnvelopeCrypto.Decrypt(
                        session.ResponseKey,
                        EnvelopeDirection.ServerToClient,
                        ProtocolConstants.Version,
                        responseEnvelope.Counter,
                        session.SessionId,
                        "POST",
                        path,
                        responseEnvelope.RequestId,
                        responseEnvelope.Ciphertext,
                        responseEnvelope.Tag);
                    var statusError = errorDecrypted.Success
                        ? Deserialize<ErrorResponse>(errorDecrypted.Plaintext)
                        : null;
                    if (statusError is not null && !string.IsNullOrWhiteSpace(statusError.Code))
                    {
                        session.NextRequestCounter++;
                        session.NextResponseCounter++;
                        throw new DaemonClientException(statusError.Code, statusError.Message);
                    }
                }

                var plaintextError = Deserialize<ErrorResponse>(responseBytes);
                if (plaintextError is not null && !string.IsNullOrWhiteSpace(plaintextError.Code))
                {
                    throw new DaemonClientException(plaintextError.Code, plaintextError.Message);
                }

                throw new DaemonClientException(
                    "http_error",
                    $"Server returned HTTP {(int)httpResponse.StatusCode} without a decryptable error response.");
            }

            if (responseEnvelope is null)
            {
                throw new DaemonClientException("invalid_response", "Server returned an invalid encrypted envelope.");
            }

            if (!string.Equals(responseEnvelope.Sid, Base64Url.Encode(session.SessionId), StringComparison.Ordinal) ||
                responseEnvelope.Counter != session.NextResponseCounter)
            {
                throw new DaemonClientException("counter_mismatch", "Server response counter or session id is invalid.");
            }

            var decrypted = EnvelopeCrypto.Decrypt(
                session.ResponseKey,
                EnvelopeDirection.ServerToClient,
                ProtocolConstants.Version,
                responseEnvelope.Counter,
                session.SessionId,
                "POST",
                path,
                responseEnvelope.RequestId,
                responseEnvelope.Ciphertext,
                responseEnvelope.Tag);
            if (!decrypted.Success)
            {
                throw new DaemonClientException("decrypt_failed", $"Unable to decrypt response: {decrypted.Failure}.");
            }

            var encryptedError = Deserialize<ErrorResponse>(decrypted.Plaintext);
            if (encryptedError is not null && !string.IsNullOrWhiteSpace(encryptedError.Code))
            {
                session.NextRequestCounter++;
                session.NextResponseCounter++;
                throw new DaemonClientException(encryptedError.Code, encryptedError.Message);
            }

            session.NextRequestCounter++;
            session.NextResponseCounter++;
            return JsonSerializer.Deserialize(decrypted.Plaintext, GetTypeInfo<TResponse>())
                   ?? throw new DaemonClientException("invalid_response", "Server returned an empty response.");
        }

        /// <summary>
        /// Sends an HTTP GET request to the connected daemon.
        /// </summary>
        /// <param name="path">The relative API path to request.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the raw HTTP response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the HTTP client is not initialized.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private async Task<HttpResponseMessage> GetAsync(string path, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            return await SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends a prepared HTTP request through the current connection.
        /// </summary>
        /// <param name="request">The HTTP request message to send.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the raw HTTP response.</returns>
        /// <exception cref="DaemonClientException">Thrown when the HTTP client is not initialized.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var http = _http ?? throw new DaemonClientException("not_connected", "The HTTP client is not initialized.");
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Posts a JSON payload as a plain HTTP request and reads the JSON response.
        /// </summary>
        /// <typeparam name="TRequest">The type of the request payload.</typeparam>
        /// <typeparam name="TResponse">The type of the expected response payload.</typeparam>
        /// <param name="path">The relative API path to post to.</param>
        /// <param name="request">The request payload to serialize.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the deserialized response payload.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error or returns an empty response.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private async Task<TResponse> PostJsonAsync<TRequest, TResponse>(
            string path,
            TRequest request,
            CancellationToken cancellationToken)
        {
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = CreateJsonContent(request, GetTypeInfo<TRequest>())
            };
            using var response = await SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            return await ReadJsonAsync<TResponse>(response, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Reads an HTTP response body as JSON and deserializes it.
        /// </summary>
        /// <typeparam name="T">The type to deserialize the body into.</typeparam>
        /// <param name="response">The HTTP response to read.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the deserialized response payload.</returns>
        /// <exception cref="DaemonClientException">Thrown when the response body is empty.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private static async Task<T> ReadJsonAsync<T>(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            var bytes = await ReadResponseBytesAsync(response, cancellationToken).ConfigureAwait(false);
            return Deserialize<T>(bytes)
                   ?? throw new DaemonClientException("invalid_response", "Server returned an empty JSON response.");
        }

        /// <summary>
        /// Copies an HTTP response body into a byte array.
        /// </summary>
        /// <param name="response">The HTTP response whose content should be read.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the response body bytes.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private static async Task<byte[]> ReadResponseBytesAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }

        /// <summary>
        /// Deserializes JSON bytes into the requested type, returning the default value on invalid JSON.
        /// </summary>
        /// <typeparam name="T">The type to deserialize into.</typeparam>
        /// <param name="bytes">The UTF-8 JSON bytes to deserialize.</param>
        /// <returns>The deserialized value, or the default value when the input is empty or invalid.</returns>
        private static T? Deserialize<T>(ReadOnlySpan<byte> bytes)
        {
            if (bytes.Length == 0)
            {
                return default;
            }

            try
            {
                return JsonSerializer.Deserialize(bytes, GetTypeInfo<T>());
            }
            catch (JsonException)
            {
                return default;
            }
        }

        /// <summary>
        /// Throws a <see cref="DaemonClientException"/> when an HTTP response does not indicate success.
        /// </summary>
        /// <param name="response">The HTTP response to inspect.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that completes when the response is successful.</returns>
        /// <exception cref="DaemonClientException">Thrown when the response status code indicates an error.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private static async Task EnsureSuccessAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var error = await TryReadErrorAsync(response, cancellationToken).ConfigureAwait(false);
            throw new DaemonClientException(
                error?.Code ?? "http_error",
                error?.Message ?? $"Server returned HTTP {(int)response.StatusCode}.");
        }

        /// <summary>
        /// Attempts to read an error payload from an unsuccessful HTTP response.
        /// </summary>
        /// <param name="response">The HTTP response whose body may contain an error payload.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the error payload, or null when the body is not valid JSON.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private static async Task<ErrorResponse?> TryReadErrorAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                return await JsonSerializer.DeserializeAsync(stream, GetTypeInfo<ErrorResponse>(), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Serializes a value to UTF-8 JSON and wraps it in an HTTP content object.
        /// </summary>
        /// <typeparam name="T">The type of the value to serialize.</typeparam>
        /// <param name="value">The value to serialize.</param>
        /// <param name="typeInfo">The source-generated metadata for <typeparamref name="T"/>.</param>
        /// <returns>HTTP content carrying the JSON body with the correct content type.</returns>
        private static ByteArrayContent CreateJsonContent<T>(T value, JsonTypeInfo<T> typeInfo)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            return content;
        }

        /// <summary>
        /// Retrieves source-generated JSON metadata for a type from the shared serializer context.
        /// </summary>
        /// <typeparam name="T">The type whose metadata is required.</typeparam>
        /// <returns>The JSON type information registered for <typeparamref name="T"/>.</returns>
        /// <exception cref="InvalidOperationException">Thrown when no metadata is registered for the type.</exception>
        private static JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }
    }
}
