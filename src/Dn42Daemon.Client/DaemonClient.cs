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
    public sealed class DaemonClient : IAsyncDisposable, IBatchNodeClient
    {
        private HttpClient? _http;
        private SshTunnel? _tunnel;
        private ClientSession? _session;
        private PgpPublicKeyMaterial? _nodeKey;
        private string _nodeFingerprint = string.Empty;
        private string _nodeName = string.Empty;
        private bool _disposed;

        public bool IsConnected => _session is not null;

        public string NodeName => _nodeName;

        public string NodeFingerprint => _nodeFingerprint;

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

        public Task<StateResponse> GetStateAsync(CancellationToken cancellationToken)
        {
            return SendAsync<StateRequest, StateResponse>("/v1/state", new StateRequest(), cancellationToken);
        }

        public Task<PlanResponse> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return SendAsync<PlanRequest, PlanResponse>("/v1/plan", new PlanRequest { Manifest = manifest }, cancellationToken);
        }

        public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return SendAsync<ValidateRequest, ValidateResponse>("/v1/validate", new ValidateRequest { Manifest = manifest }, cancellationToken);
        }

        public Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return SendAsync<ApplyRequest, ApplyResponse>("/v1/apply", new ApplyRequest { Manifest = manifest }, cancellationToken);
        }

        public Task<OperationResponse> GetOperationAsync(string operationId, CancellationToken cancellationToken)
        {
            return SendAsync<OperationRequest, OperationResponse>(
                "/v1/operations/get",
                new OperationRequest { OperationId = operationId },
                cancellationToken);
        }

        public Task<OperationResponse> ConfirmAsync(string operationId, CancellationToken cancellationToken)
        {
            return SendAsync<ConfirmRequest, OperationResponse>(
                "/v1/apply/confirm",
                new ConfirmRequest { OperationId = operationId },
                cancellationToken);
        }

        public Task<RollbackResponse> RollbackAsync(string operationId, CancellationToken cancellationToken)
        {
            return SendAsync<RollbackRequest, RollbackResponse>(
                "/v1/apply/rollback",
                new RollbackRequest { OperationId = operationId },
                cancellationToken);
        }

        public Task<HistoryResponse> GetHistoryAsync(int limit, CancellationToken cancellationToken)
        {
            return SendAsync<HistoryRequest, HistoryResponse>("/v1/history", new HistoryRequest { Limit = limit }, cancellationToken);
        }

        public Task<BirdStatusResponse> GetBirdStatusAsync(CancellationToken cancellationToken)
        {
            return SendAsync<BirdStatusRequest, BirdStatusResponse>("/v1/bird/status", new BirdStatusRequest(), cancellationToken);
        }

        public Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken)
        {
            return SendAsync<BirdStatusRequest, GeneratedBirdConfResponse>(
                "/v1/bird/config",
                new BirdStatusRequest(),
                cancellationToken);
        }

        public Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
        {
            return SendAsync<StateRequest, NetworkStateResponse>(
                "/v1/network/state",
                new StateRequest(),
                cancellationToken);
        }

        public Task<FilesResponse> GetFilesAsync(
            IReadOnlyList<string> hashes,
            CancellationToken cancellationToken)
        {
            return SendAsync<FilesRequest, FilesResponse>(
                "/v1/files",
                new FilesRequest { Hashes = [.. hashes] },
                cancellationToken);
        }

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

        public Task<OperationResponse> RollbackToGenerationAsync(
            long generation,
            CancellationToken cancellationToken)
        {
            return SendAsync<RollbackRequest, OperationResponse>(
                "/v1/generations/rollback",
                new RollbackRequest { Generation = generation },
                cancellationToken);
        }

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

        public Task<BirdRoutesResponse> GetBirdRoutesAsync(
            BirdRoutesRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<BirdRoutesRequest, BirdRoutesResponse>("/v1/bird/routes", request, cancellationToken);
        }

        public Task<BirdRawResponse> GetBirdRawAsync(
            BirdRawRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<BirdRawRequest, BirdRawResponse>("/v1/bird/raw", request, cancellationToken);
        }

        public Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, ReconcileResponse>(
                "/v1/reconcile",
                new EmptyRequest(),
                cancellationToken);
        }

        public Task<GenerationsResponse> GetGenerationsAsync(int limit, CancellationToken cancellationToken)
        {
            return SendAsync<GenerationsRequest, GenerationsResponse>(
                "/v1/generations/list",
                new GenerationsRequest { Limit = limit },
                cancellationToken);
        }

        public Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken)
        {
            return SendAsync<GenerationRequest, GenerationRecord>(
                "/v1/generations/get",
                new GenerationRequest { Generation = generation },
                cancellationToken);
        }

        public Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, DiagnosticsResponse>(
                "/v1/diagnostics",
                new EmptyRequest(),
                cancellationToken);
        }

        public Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, DaemonConfigView>(
                "/v1/daemon/config",
                new EmptyRequest(),
                cancellationToken);
        }

        public Task<TrustListResponse> GetTrustEntriesAsync(CancellationToken cancellationToken)
        {
            return SendAsync<EmptyRequest, TrustListResponse>(
                "/v1/trust/list",
                new EmptyRequest(),
                cancellationToken);
        }

        public Task<TrustMutationResponse> AddTrustEntryAsync(
            TrustAddRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<TrustAddRequest, TrustMutationResponse>("/v1/trust/add", request, cancellationToken);
        }

        public Task<TrustMutationResponse> RemoveTrustEntryAsync(
            TrustRemoveRequest request,
            CancellationToken cancellationToken)
        {
            return SendAsync<TrustRemoveRequest, TrustMutationResponse>("/v1/trust/remove", request, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await DisconnectAsync().ConfigureAwait(false);
        }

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

        private async Task<HttpResponseMessage> GetAsync(string path, CancellationToken cancellationToken)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            return await SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        private async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var http = _http ?? throw new DaemonClientException("not_connected", "The HTTP client is not initialized.");
            return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }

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

        private static async Task<T> ReadJsonAsync<T>(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            var bytes = await ReadResponseBytesAsync(response, cancellationToken).ConfigureAwait(false);
            return Deserialize<T>(bytes)
                   ?? throw new DaemonClientException("invalid_response", "Server returned an empty JSON response.");
        }

        private static async Task<byte[]> ReadResponseBytesAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }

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

        private static ByteArrayContent CreateJsonContent<T>(T value, JsonTypeInfo<T> typeInfo)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            return content;
        }

        private static JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }
    }
}
