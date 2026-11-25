using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Protocol;
using Dn42Daemon.Security.Ssh;
using Dn42Daemon.Security.Trust;
using System.Security.Cryptography;
using System.Text.Json;

namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// In-memory session service implementing the dn42-daemon session protocol. Session keys are
    /// retained in memory only and are zeroized when a session is removed.
    /// </summary>
    public sealed class SessionService : ISessionService
    {
        private readonly ITrustStore _trustStore;
        private readonly IGpgService _gpg;
        private readonly ISshKeygenService _ssh;
        private readonly SessionServiceOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly Dictionary<string, SessionRecord> _sessions = new(StringComparer.Ordinal);
        private readonly ReplayCache _replayCache;
        private readonly object _gate = new();

        public SessionService(
            ITrustStore trustStore,
            IGpgService gpg,
            ISshKeygenService ssh,
            SessionServiceOptions options,
            TimeProvider? timeProvider = null)
        {
            ArgumentNullException.ThrowIfNull(trustStore);
            ArgumentNullException.ThrowIfNull(gpg);
            ArgumentNullException.ThrowIfNull(ssh);
            ArgumentNullException.ThrowIfNull(options);

            ValidateOptions(options);

            _trustStore = trustStore;
            _gpg = gpg;
            _ssh = ssh;
            _options = options;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _replayCache = new ReplayCache(options.ReplayWindow);
        }

        public int ActiveSessionCount
        {
            get
            {
                var now = _timeProvider.GetUtcNow();
                lock (_gate)
                {
                    PurgeExpiredLocked(now);
                    return _sessions.Count;
                }
            }
        }

        public async Task<SessionCreationResult> CreateSessionAsync(
            SessionRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);

            var now = _timeProvider.GetUtcNow();
            var validationFailure = ValidateRequest(request, now);
            if (validationFailure != SessionFailureReason.None)
            {
                return SessionCreationResult.Failed(validationFailure);
            }

            var sessionIdText = Base64Url.Encode(request.SessionId);
            var signatureHash = ComputeSignatureHash(request.Signature);

            if (_replayCache.ContainsSessionId(sessionIdText, now) ||
                _replayCache.ContainsSignature(signatureHash, now))
            {
                return SessionCreationResult.Failed(SessionFailureReason.ReplayDetected);
            }

            lock (_gate)
            {
                if (_sessions.ContainsKey(sessionIdText))
                {
                    return SessionCreationResult.Failed(SessionFailureReason.ReplayDetected);
                }
            }

            var trustVersion = _trustStore.Version;
            if (!_trustStore.TryFind(request.ClientIdentity, request.AuthMethod, out var trustEntry))
            {
                return SessionCreationResult.Failed(SessionFailureReason.UntrustedIdentity);
            }

            byte[] handshake;
            try
            {
                handshake = SessionCanonicalizer.BuildHandshakeBytes(request, _options.NodeName);
            }
            catch (ArgumentException)
            {
                return SessionCreationResult.Failed(SessionFailureReason.InvalidRequest);
            }

            var signatureFailure = await VerifySignatureAsync(request, trustEntry, handshake, cancellationToken)
                .ConfigureAwait(false);

            if (signatureFailure != SessionFailureReason.None)
            {
                return SessionCreationResult.Failed(signatureFailure);
            }

            byte[] payloadBytes;
            var zeroizePayloadBytes = false;

            var isPlaintextJson = request.AuthMethod == AuthenticationMethod.Ssh &&
                                  request.EncryptedSessionKey.Length > 0 &&
                                  request.EncryptedSessionKey[0] == (byte)'{';
            if (isPlaintextJson)
            {
                // Legacy/interop path: ssh-keygen cannot encrypt. New clients should still
                // OpenPGP-encrypt the session key even when authenticating with SSH.
                payloadBytes = request.EncryptedSessionKey;
            }
            else
            {
                var decrypted = await _gpg.DecryptAsync(request.EncryptedSessionKey, cancellationToken)
                    .ConfigureAwait(false);

                if (!decrypted.Success)
                {
                    return SessionCreationResult.Failed(SessionFailureReason.PayloadDecryptFailed);
                }

                if (decrypted.Data.Length > _options.MaxEncryptedSessionKeyBytes)
                {
                    return SessionCreationResult.Failed(SessionFailureReason.PayloadTooLarge);
                }

                payloadBytes = decrypted.Data;
                zeroizePayloadBytes = true;
            }

            SessionKeyPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize(
                    payloadBytes,
                    Dn42JsonContext.Default.SessionKeyPayload);
            }
            catch (JsonException)
            {
                payload = null;
            }
            finally
            {
                if (zeroizePayloadBytes)
                {
                    CryptographicOperations.ZeroMemory(payloadBytes);
                }
            }

            if (payload is null)
            {
                return SessionCreationResult.Failed(SessionFailureReason.PayloadInvalid);
            }

            var payloadFailure = ValidatePayload(payload, request);
            if (payloadFailure != SessionFailureReason.None)
            {
                return SessionCreationResult.Failed(payloadFailure);
            }

            if (!string.Equals(_trustStore.Version, trustVersion, StringComparison.Ordinal))
            {
                return SessionCreationResult.Failed(SessionFailureReason.TrustChanged);
            }

            var payloadSessionKey = payload.SessionKey;
            byte[]? requestKey = null;
            byte[]? responseKey = null;
            byte[]? serverEphemeralPrivate = null;
            byte[]? ephemeralSharedSecret = null;
            byte[]? effectiveSessionKey = null;
            var committed = false;

            try
            {
                var pair = X25519.GenerateKeyPair();
                serverEphemeralPrivate = pair.PrivateKey;
                try
                {
                    ephemeralSharedSecret = X25519.DeriveSharedSecret(
                        serverEphemeralPrivate,
                        request.ClientEphemeralPublicKey);
                }
                catch (CryptographicException)
                {
                    return SessionCreationResult.Failed(SessionFailureReason.PayloadInvalid);
                }

                effectiveSessionKey = SessionKeyDerivation.DeriveForwardSecretKey(
                    ephemeralSharedSecret,
                    payloadSessionKey);

                var transcriptHash = SessionCanonicalizer.ComputeTranscriptHash(handshake);
                requestKey = SessionKeyDerivation.DeriveRequestKey(effectiveSessionKey, transcriptHash);
                responseKey = SessionKeyDerivation.DeriveResponseKey(effectiveSessionKey, transcriptHash);
                var serverNonce = RandomNumberGenerator.GetBytes(ProtocolConstants.NonceBytes);
                var hmac = SessionKeyDerivation.ComputeServerConfirmation(effectiveSessionKey, transcriptHash, serverNonce);

                var serverExpiresAt = now.Add(_options.MaxLifetime);
                var response = new SessionResponse
                {
                    V = ProtocolConstants.Version,
                    SessionId = [.. request.SessionId],
                    ServerNonce = serverNonce,
                    ServerEphemeralPublicKey = pair.PublicKey,
                    ServerIdentity = _options.ServerIdentity ?? _options.NodeName,
                    IssuedAt = now.ToUnixTimeSeconds(),
                    ExpiresAt = serverExpiresAt.ToUnixTimeSeconds(),
                    Hmac = hmac
                };

                if (!string.IsNullOrWhiteSpace(_options.ServerSigningFingerprint))
                {
                    var responseBytes = SessionCanonicalizer.BuildResponseBytes(response, transcriptHash);
                    var signature = await _gpg.SignDetachedAsync(
                        responseBytes,
                        _options.ServerSigningFingerprint,
                        cancellationToken).ConfigureAwait(false);

                    if (!signature.Success)
                    {
                        return SessionCreationResult.Failed(SessionFailureReason.SigningFailed);
                    }

                    response = CopyWithSignature(response, signature.Data);
                }

                var record = new SessionRecord
                {
                    SessionId = [.. request.SessionId],
                    SessionIdText = sessionIdText,
                    ClientIdentity = request.ClientIdentity,
                    Method = request.AuthMethod,
                    Role = trustEntry.Role,
                    RequestKey = requestKey,
                    ResponseKey = responseKey,
                    CreatedAt = now,
                    ExpiresAt = serverExpiresAt,
                    TrustVersion = trustVersion,
                    LastActivityAt = now
                };

                lock (_gate)
                {
                    PurgeExpiredLocked(now);

                    if (_sessions.Count >= _options.MaxSessions)
                    {
                        return SessionCreationResult.Failed(SessionFailureReason.TooManySessions);
                    }

                    if (!_sessions.TryAdd(sessionIdText, record))
                    {
                        return SessionCreationResult.Failed(SessionFailureReason.ReplayDetected);
                    }
                }

                committed = true;
                _replayCache.Add(sessionIdText, signatureHash, now);

                return SessionCreationResult.Created(response, trustEntry.Role, request.ClientIdentity);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(payloadSessionKey);
                if (effectiveSessionKey is not null &&
                    !ReferenceEquals(effectiveSessionKey, payloadSessionKey))
                {
                    CryptographicOperations.ZeroMemory(effectiveSessionKey);
                }

                if (serverEphemeralPrivate is not null)
                {
                    CryptographicOperations.ZeroMemory(serverEphemeralPrivate);
                }

                if (ephemeralSharedSecret is not null)
                {
                    CryptographicOperations.ZeroMemory(ephemeralSharedSecret);
                }

                if (!committed)
                {
                    if (requestKey is not null)
                    {
                        CryptographicOperations.ZeroMemory(requestKey);
                    }

                    if (responseKey is not null)
                    {
                        CryptographicOperations.ZeroMemory(responseKey);
                    }
                }
            }
        }

        public SessionLookupResult Lookup(ReadOnlySpan<byte> sessionId)
        {
            var now = _timeProvider.GetUtcNow();
            var failure = TryGetRecord(sessionId, now, out var record);
            if (failure != SessionFailureReason.None || record is null)
            {
                return SessionLookupResult.Failed(failure);
            }

            return SessionLookupResult.Found(record.Role, record.ClientIdentity, record.ExpiresAt);
        }

        public SessionOpenResult OpenRequest(
            ReadOnlySpan<byte> sessionId,
            EncryptedEnvelope envelope,
            string method,
            string path)
        {
            ArgumentNullException.ThrowIfNull(envelope);

            if (!IsSafeLine(method) || !IsSafeLine(path) || method.Length > 32 || path.Length > 8192)
            {
                return SessionOpenResult.Failed(SessionFailureReason.InvalidRequest);
            }

            var now = _timeProvider.GetUtcNow();
            var failure = TryGetRecord(sessionId, now, out var record);
            if (failure != SessionFailureReason.None || record is null)
            {
                return SessionOpenResult.Failed(failure);
            }

            if (envelope.V != ProtocolConstants.Version ||
                !string.Equals(envelope.Sid, record.SessionIdText, StringComparison.Ordinal) ||
                envelope.Counter < 0 ||
                !IsSafeLine(envelope.RequestId) ||
                envelope.RequestId.Length > 256 ||
                envelope.Ciphertext is null ||
                envelope.Tag is null ||
                envelope.Tag.Length != ProtocolConstants.TagBytes ||
                envelope.Ciphertext.Length > _options.MaxPayloadBytes)
            {
                return SessionOpenResult.Failed(SessionFailureReason.EnvelopeInvalid);
            }

            lock (record.Gate)
            {
                if (envelope.Counter != record.NextRequestCounter)
                {
                    return SessionOpenResult.Failed(SessionFailureReason.CounterRejected);
                }

                var decrypted = EnvelopeCrypto.Decrypt(
                    record.RequestKey,
                    EnvelopeDirection.ClientToServer,
                    envelope.V,
                    envelope.Counter,
                    record.SessionId,
                    method,
                    path,
                    envelope.RequestId,
                    envelope.Ciphertext,
                    envelope.Tag);

                if (!decrypted.Success)
                {
                    return SessionOpenResult.Failed(SessionFailureReason.DecryptionFailed);
                }

                record.NextRequestCounter++;
                record.LastActivityAt = _timeProvider.GetUtcNow();

                return SessionOpenResult.Opened(
                    decrypted.Plaintext,
                    envelope.Counter,
                    record.Role,
                    record.ClientIdentity);
            }
        }

        public SessionSealResult SealResponse(
            ReadOnlySpan<byte> sessionId,
            ReadOnlyMemory<byte> plaintext,
            string requestId,
            string method,
            string path)
        {
            if (!IsSafeLine(method) ||
                !IsSafeLine(path) ||
                !IsSafeLine(requestId) ||
                method.Length > 32 ||
                path.Length > 8192 ||
                requestId.Length > 256)
            {
                return SessionSealResult.Failed(SessionFailureReason.InvalidRequest);
            }

            if (plaintext.Length > _options.MaxPayloadBytes)
            {
                return SessionSealResult.Failed(SessionFailureReason.PayloadTooLarge);
            }

            var now = _timeProvider.GetUtcNow();
            var failure = TryGetRecord(sessionId, now, out var record);
            if (failure != SessionFailureReason.None || record is null)
            {
                return SessionSealResult.Failed(failure);
            }

            lock (record.Gate)
            {
                var counter = record.NextResponseCounter;
                var encrypted = EnvelopeCrypto.Encrypt(
                    record.ResponseKey,
                    EnvelopeDirection.ServerToClient,
                    ProtocolConstants.Version,
                    counter,
                    record.SessionId,
                    method,
                    path,
                    requestId,
                    plaintext.Span);

                if (!encrypted.Success)
                {
                    return SessionSealResult.Failed(SessionFailureReason.InternalError);
                }

                record.NextResponseCounter++;
                record.LastActivityAt = _timeProvider.GetUtcNow();

                return SessionSealResult.Sealed(new EncryptedEnvelope
                {
                    V = ProtocolConstants.Version,
                    Sid = record.SessionIdText,
                    Counter = counter,
                    RequestId = requestId,
                    Ciphertext = encrypted.Ciphertext,
                    Tag = encrypted.Tag
                });
            }
        }

        public bool Revoke(ReadOnlySpan<byte> sessionId)
        {
            if (sessionId.Length != ProtocolConstants.SessionIdBytes)
            {
                return false;
            }

            var key = Base64Url.Encode(sessionId);
            lock (_gate)
            {
                if (!_sessions.TryGetValue(key, out var record))
                {
                    return false;
                }

                RemoveSessionLocked(key, record);
                return true;
            }
        }

        public bool RefreshTrustVersion(ReadOnlySpan<byte> sessionId)
        {
            if (sessionId.Length != ProtocolConstants.SessionIdBytes)
            {
                return false;
            }

            var key = Base64Url.Encode(sessionId);
            var version = _trustStore.Version;
            var now = _timeProvider.GetUtcNow();
            lock (_gate)
            {
                if (!_sessions.TryGetValue(key, out var record))
                {
                    return false;
                }

                if (now >= record.ExpiresAt || now - record.LastActivityAt > _options.IdleTimeout)
                {
                    RemoveSessionLocked(key, record);
                    return false;
                }

                lock (record.Gate)
                {
                    record.TrustVersion = version;
                }

                return true;
            }
        }

        public void RevokeAll()
        {
            lock (_gate)
            {
                foreach (var record in _sessions.Values)
                {
                    lock (record.Gate)
                    {
                        record.ZeroizeKeys();
                    }
                }

                _sessions.Clear();
            }
        }

        private async Task<SessionFailureReason> VerifySignatureAsync(
            SessionRequest request,
            TrustEntry trustEntry,
            byte[] handshake,
            CancellationToken cancellationToken)
        {
            if (request.AuthMethod == AuthenticationMethod.OpenPgp)
            {
                if (string.IsNullOrWhiteSpace(trustEntry.Fingerprint))
                {
                    return SessionFailureReason.UntrustedIdentity;
                }

                var result = await _gpg.VerifyDetachedAsync(
                    handshake,
                    request.Signature,
                    trustEntry.Fingerprint,
                    cancellationToken).ConfigureAwait(false);

                return result.Success
                    ? SessionFailureReason.None
                    : SessionFailureReason.SignatureInvalid;
            }

            if (!_trustStore.TryGetSshPublicKey(request.ClientIdentity, out var publicKey) ||
                string.IsNullOrWhiteSpace(publicKey) ||
                publicKey.Contains('\r', StringComparison.Ordinal) ||
                publicKey.Contains('\n', StringComparison.Ordinal))
            {
                return SessionFailureReason.UntrustedIdentity;
            }

            var principal = ContainsWhitespace(request.ClientIdentity) ? "*" : request.ClientIdentity;
            var allowedSigners = principal + " " + publicKey + "\n";

            var sshResult = await _ssh.VerifyDetachedAsync(
                allowedSigners,
                request.ClientIdentity,
                _options.SshSignatureNamespace,
                handshake,
                request.Signature,
                trustEntry.Fingerprint,
                cancellationToken).ConfigureAwait(false);

            return sshResult.Success
                ? SessionFailureReason.None
                : SessionFailureReason.SignatureInvalid;
        }

        private SessionFailureReason ValidateRequest(SessionRequest request, DateTimeOffset now)
        {
            if (request.V != ProtocolConstants.Version)
            {
                return SessionFailureReason.UnsupportedVersion;
            }

            if (request.AuthMethod is not (AuthenticationMethod.OpenPgp or AuthenticationMethod.Ssh))
            {
                return SessionFailureReason.UnsupportedAuthMethod;
            }

            if (string.IsNullOrWhiteSpace(request.ClientIdentity) ||
                request.ClientIdentity.Length > 256 ||
                !IsSafeLine(request.ClientIdentity))
            {
                return SessionFailureReason.InvalidRequest;
            }

            if (request.SessionId is null ||
                request.ClientNonce is null ||
                request.Signature is null ||
                request.EncryptedSessionKey is null)
            {
                return SessionFailureReason.InvalidRequest;
            }

            if (request.SessionId.Length != ProtocolConstants.SessionIdBytes ||
                request.ClientNonce.Length != ProtocolConstants.NonceBytes ||
                request.ClientEphemeralPublicKey.Length != X25519.KeyBytes)
            {
                return SessionFailureReason.InvalidRequest;
            }

            if (request.Signature.Length == 0 || request.Signature.Length > _options.MaxSignatureBytes)
            {
                return SessionFailureReason.SignatureInvalid;
            }

            if (request.EncryptedSessionKey.Length == 0 ||
                request.EncryptedSessionKey.Length > _options.MaxEncryptedSessionKeyBytes)
            {
                return SessionFailureReason.InvalidRequest;
            }

            if (request.IssuedAt <= 0 || request.ExpiresAt <= request.IssuedAt)
            {
                return SessionFailureReason.InvalidRequest;
            }

            var lifetimeSeconds = request.ExpiresAt - request.IssuedAt;
            if (lifetimeSeconds > (long)_options.MaxHandshakeLifetime.TotalSeconds)
            {
                return SessionFailureReason.HandshakeLifetimeExceeded;
            }

            var nowSeconds = now.ToUnixTimeSeconds();
            var skewSeconds = (long)_options.ClockSkew.TotalSeconds;

            if (request.IssuedAt > nowSeconds + skewSeconds)
            {
                return SessionFailureReason.RequestNotYetValid;
            }

            if (request.ExpiresAt < nowSeconds - skewSeconds)
            {
                return SessionFailureReason.RequestExpired;
            }

            return SessionFailureReason.None;
        }

        private SessionFailureReason ValidatePayload(SessionKeyPayload payload, SessionRequest request)
        {
            if (payload.V != ProtocolConstants.Version)
            {
                return SessionFailureReason.PayloadInvalid;
            }

            if (payload.SessionKey is null ||
                payload.SessionKey.Length != ProtocolConstants.SessionKeyBytes ||
                IsAllZero(payload.SessionKey))
            {
                return SessionFailureReason.PayloadInvalid;
            }

            if (!payload.SessionId.AsSpan().SequenceEqual(request.SessionId) ||
                !payload.ClientNonce.AsSpan().SequenceEqual(request.ClientNonce) ||
                !string.Equals(payload.ClientIdentity, request.ClientIdentity, StringComparison.Ordinal) ||
                !string.Equals(payload.NodeName, _options.NodeName, StringComparison.Ordinal) ||
                payload.IssuedAt != request.IssuedAt ||
                payload.ExpiresAt != request.ExpiresAt)
            {
                return SessionFailureReason.PayloadMismatch;
            }

            return SessionFailureReason.None;
        }

        private SessionFailureReason TryGetRecord(
            ReadOnlySpan<byte> sessionId,
            DateTimeOffset now,
            out SessionRecord? record)
        {
            record = null;
            if (sessionId.Length != ProtocolConstants.SessionIdBytes)
            {
                return SessionFailureReason.InvalidRequest;
            }

            var key = Base64Url.Encode(sessionId);
            lock (_gate)
            {
                if (!_sessions.TryGetValue(key, out var candidate))
                {
                    return SessionFailureReason.UnknownSession;
                }

                if (now >= candidate.ExpiresAt)
                {
                    RemoveSessionLocked(key, candidate);
                    return SessionFailureReason.SessionExpired;
                }

                if (now - candidate.LastActivityAt > _options.IdleTimeout)
                {
                    RemoveSessionLocked(key, candidate);
                    return SessionFailureReason.SessionExpired;
                }

                if (!string.Equals(_trustStore.Version, candidate.TrustVersion, StringComparison.Ordinal))
                {
                    RemoveSessionLocked(key, candidate);
                    return SessionFailureReason.TrustChanged;
                }

                record = candidate;
                return SessionFailureReason.None;
            }
        }

        private void PurgeExpiredLocked(DateTimeOffset now)
        {
            List<string>? expired = null;
            foreach (var pair in _sessions)
            {
                if (now >= pair.Value.ExpiresAt ||
                    now - pair.Value.LastActivityAt > _options.IdleTimeout)
                {
                    expired ??= [];
                    expired.Add(pair.Key);
                }
            }

            if (expired is null)
            {
                return;
            }

            foreach (var key in expired)
            {
                if (_sessions.TryGetValue(key, out var record))
                {
                    RemoveSessionLocked(key, record);
                }
            }
        }

        private void RemoveSessionLocked(string key, SessionRecord record)
        {
            _sessions.Remove(key);
            lock (record.Gate)
            {
                record.ZeroizeKeys();
            }
        }

        private static SessionResponse CopyWithSignature(SessionResponse response, byte[] signature)
        {
            return new SessionResponse
            {
                V = response.V,
                SessionId = response.SessionId,
                ServerNonce = response.ServerNonce,
                ServerEphemeralPublicKey = response.ServerEphemeralPublicKey,
                ServerIdentity = response.ServerIdentity,
                IssuedAt = response.IssuedAt,
                ExpiresAt = response.ExpiresAt,
                Hmac = response.Hmac,
                Signature = signature
            };
        }

        private static string ComputeSignatureHash(byte[] signature)
        {
            return Convert.ToHexString(SHA256.HashData(signature));
        }

        private static bool IsAllZero(ReadOnlySpan<byte> value)
        {
            foreach (var item in value)
            {
                if (item != 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsSafeLine(string? value)
        {
            return !string.IsNullOrEmpty(value) &&
                !value.Contains('\r', StringComparison.Ordinal) &&
                !value.Contains('\n', StringComparison.Ordinal);
        }

        private static bool ContainsWhitespace(string value)
        {
            foreach (var character in value)
            {
                if (char.IsWhiteSpace(character))
                {
                    return true;
                }
            }

            return false;
        }

        private static void ValidateOptions(SessionServiceOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.NodeName) ||
                options.NodeName.Length > 256 ||
                !IsSafeLine(options.NodeName))
            {
                throw new ArgumentException("NodeName must be a non-empty single-line value.", nameof(options));
            }

            if (options.ServerIdentity is not null &&
                (string.IsNullOrWhiteSpace(options.ServerIdentity) || !IsSafeLine(options.ServerIdentity)))
            {
                throw new ArgumentException("ServerIdentity must be a non-empty single-line value.", nameof(options));
            }

            if (options.IdleTimeout <= TimeSpan.Zero ||
                options.MaxLifetime <= TimeSpan.Zero ||
                options.ReplayWindow <= TimeSpan.Zero ||
                options.MaxHandshakeLifetime <= TimeSpan.Zero)
            {
                throw new ArgumentException("Session durations must be positive.", nameof(options));
            }

            if (options.MaxHandshakeLifetime > TimeSpan.FromSeconds(ProtocolConstants.MaxHandshakeLifetimeSeconds))
            {
                throw new ArgumentException(
                    "MaxHandshakeLifetime must not exceed the protocol handshake lifetime.",
                    nameof(options));
            }

            if (options.ClockSkew < TimeSpan.Zero)
            {
                throw new ArgumentException("ClockSkew must not be negative.", nameof(options));
            }

            if (options.MaxSessions < 1 ||
                options.MaxSignatureBytes < 1 ||
                options.MaxEncryptedSessionKeyBytes < 1 ||
                options.MaxPayloadBytes < 1)
            {
                throw new ArgumentException("Session limits must be positive.", nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.SshSignatureNamespace))
            {
                throw new ArgumentException("SshSignatureNamespace must not be empty.", nameof(options));
            }

            if (ContainsLineBreak(options.SshSignatureNamespace))
            {
                throw new ArgumentException(
                    "SshSignatureNamespace must be a single-line value.",
                    nameof(options));
            }

            if (!string.IsNullOrWhiteSpace(options.ServerSigningFingerprint) &&
                !FingerprintText.TryNormalizeOpenPgpFingerprint(options.ServerSigningFingerprint, out _))
            {
                throw new ArgumentException(
                    "ServerSigningFingerprint must be a valid OpenPGP fingerprint.",
                    nameof(options));
            }
        }

        private static bool ContainsLineBreak(string value)
        {
            return value.Contains('\r', StringComparison.Ordinal) ||
                value.Contains('\n', StringComparison.Ordinal);
        }
    }
}
