using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Protocol;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Provides the test data implementation used by tests.
    /// </summary>
    public static class TestData
    {
        /// <summary>
        /// Defines the NodeName value used by tests.
        /// </summary>
        public const string NodeName = "cn1";

        /// <summary>
        /// Defines the ClientIdentity value used by tests.
        /// </summary>
        public const string ClientIdentity = "alice@example.dn42";

        /// <summary>
        /// Defines the Fingerprint value used by tests.
        /// </summary>
        public const string Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";

        /// <summary>
        /// Defines the SshPublicKey value used by tests.
        /// </summary>
        public const string SshPublicKey =
            "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIDPpR3pb0lqMDcI+tqe+Csn38zfkkWxm3j0eQjtoKzed dn42-test";

        /// <summary>
        /// Stores the DefaultNow value used by tests.
        /// </summary>
        public static readonly DateTimeOffset DefaultNow = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        /// <summary>
        /// Performs session id.
        /// </summary>
        /// <param name="seed">The seed.</param>
        /// <returns>The resulting collection.</returns>
        public static byte[] SessionId(byte seed = 0x10)
        {
            return Enumerable.Range(0, ProtocolConstants.SessionIdBytes)
                .Select(index => (byte)(seed + index))
                .ToArray();
        }

        /// <summary>
        /// Performs nonce.
        /// </summary>
        /// <param name="seed">The seed.</param>
        /// <returns>The resulting collection.</returns>
        public static byte[] Nonce(byte seed = 0x20)
        {
            return Enumerable.Range(0, ProtocolConstants.NonceBytes)
                .Select(index => (byte)(seed + index))
                .ToArray();
        }

        /// <summary>
        /// Performs session key.
        /// </summary>
        /// <param name="seed">The seed.</param>
        /// <returns>The resulting collection.</returns>
        public static byte[] SessionKey(byte seed = 0x40)
        {
            return Enumerable.Range(0, ProtocolConstants.SessionKeyBytes)
                .Select(index => (byte)(seed + index))
                .ToArray();
        }

        /// <summary>
        /// Creates payload.
        /// </summary>
        /// <param name="sessionId">The session id.</param>
        /// <param name="clientNonce">The client nonce.</param>
        /// <param name="sessionKey">The session key.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="nodeName">The node name.</param>
        /// <param name="issuedAt">The issued at.</param>
        /// <param name="expiresAt">The expires at.</param>
        /// <returns>The computed result.</returns>
        public static SessionKeyPayload CreatePayload(
            byte[] sessionId,
            byte[] clientNonce,
            byte[] sessionKey,
            string identity = ClientIdentity,
            string nodeName = NodeName,
            long issuedAt = 0,
            long expiresAt = 0)
        {
            return new SessionKeyPayload
            {
                V = ProtocolConstants.Version,
                SessionId = sessionId,
                SessionKey = sessionKey,
                ClientNonce = clientNonce,
                ClientIdentity = identity,
                IssuedAt = issuedAt,
                ExpiresAt = expiresAt,
                NodeName = nodeName
            };
        }

        /// <summary>
        /// Performs serialize payload.
        /// </summary>
        /// <param name="payload">The payload.</param>
        /// <returns>The resulting collection.</returns>
        public static byte[] SerializePayload(SessionKeyPayload payload)
        {
            return JsonSerializer.SerializeToUtf8Bytes(
                payload,
                Dn42JsonContext.Default.SessionKeyPayload);
        }

        /// <summary>
        /// Performs copy payload.
        /// </summary>
        /// <param name="payload">The payload.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="nodeName">The node name.</param>
        /// <param name="sessionKey">The session key.</param>
        /// <param name="sessionId">The session id.</param>
        /// <param name="clientNonce">The client nonce.</param>
        /// <param name="issuedAt">The issued at.</param>
        /// <param name="expiresAt">The expires at.</param>
        /// <param name="version">The version.</param>
        /// <returns>The computed result.</returns>
        public static SessionKeyPayload CopyPayload(
            SessionKeyPayload payload,
            string? identity = null,
            string? nodeName = null,
            byte[]? sessionKey = null,
            byte[]? sessionId = null,
            byte[]? clientNonce = null,
            long? issuedAt = null,
            long? expiresAt = null,
            int? version = null)
        {
            return new SessionKeyPayload
            {
                V = version ?? payload.V,
                SessionId = sessionId ?? payload.SessionId,
                SessionKey = sessionKey ?? payload.SessionKey,
                ClientNonce = clientNonce ?? payload.ClientNonce,
                ClientIdentity = identity ?? payload.ClientIdentity,
                IssuedAt = issuedAt ?? payload.IssuedAt,
                ExpiresAt = expiresAt ?? payload.ExpiresAt,
                NodeName = nodeName ?? payload.NodeName
            };
        }

        /// <summary>
        /// Creates request.
        /// </summary>
        /// <param name="payload">The payload.</param>
        /// <param name="encryptedSessionKey">The encrypted session key.</param>
        /// <param name="signature">The signature.</param>
        /// <param name="method">The method.</param>
        /// <returns>The computed result.</returns>
        public static SessionRequest CreateRequest(
            SessionKeyPayload payload,
            byte[] encryptedSessionKey,
            byte[] signature,
            AuthenticationMethod method = AuthenticationMethod.OpenPgp)
        {
            return new SessionRequest
            {
                V = ProtocolConstants.Version,
                AuthMethod = method,
                ClientIdentity = payload.ClientIdentity,
                SessionId = payload.SessionId,
                ClientNonce = payload.ClientNonce,
                IssuedAt = payload.IssuedAt,
                ExpiresAt = payload.ExpiresAt,
                EncryptedSessionKey = encryptedSessionKey,
                Signature = signature
            };
        }

        /// <summary>
        /// Builds handshake.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="nodeName">The node name.</param>
        /// <returns>The resulting collection.</returns>
        public static byte[] BuildHandshake(SessionRequest request, string nodeName = NodeName)
        {
            return SessionCanonicalizer.BuildHandshakeBytes(request, nodeName);
        }

        /// <summary>
        /// Creates handshake.
        /// </summary>
        /// <param name="method">The method.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="nodeName">The node name.</param>
        /// <param name="now">The now.</param>
        /// <param name="issuedOffsetSeconds">The issued offset seconds.</param>
        /// <param name="lifetimeSeconds">The lifetime seconds.</param>
        /// <param name="sessionKey">The session key.</param>
        /// <param name="sessionId">The session id.</param>
        /// <param name="clientNonce">The client nonce.</param>
        /// <param name="mutatePayload">The mutate payload.</param>
        /// <param name="signer">The signer.</param>
        /// <param name="encryptedSessionKeyOverride">The encrypted session key override.</param>
        /// <returns>The computed result.</returns>
        public static ClientHandshake CreateHandshake(
            AuthenticationMethod method = AuthenticationMethod.OpenPgp,
            string identity = ClientIdentity,
            string nodeName = NodeName,
            DateTimeOffset? now = null,
            long issuedOffsetSeconds = -10,
            long lifetimeSeconds = 60,
            byte[]? sessionKey = null,
            byte[]? sessionId = null,
            byte[]? clientNonce = null,
            Func<SessionKeyPayload, SessionKeyPayload>? mutatePayload = null,
            Func<byte[], byte[]>? signer = null,
            byte[]? encryptedSessionKeyOverride = null)
        {
            var effectiveNow = now ?? DefaultNow;
            var effectiveSessionId = sessionId ?? SessionId();
            var effectiveNonce = clientNonce ?? Nonce();
            var effectiveSessionKey = sessionKey ?? SessionKey();
            var ephemeral = X25519.GenerateKeyPair();

            var issuedAt = effectiveNow.ToUnixTimeSeconds() + issuedOffsetSeconds;
            var expiresAt = issuedAt + lifetimeSeconds;

            var payload = CreatePayload(
                effectiveSessionId,
                effectiveNonce,
                effectiveSessionKey,
                identity,
                nodeName,
                issuedAt,
                expiresAt);

            if (mutatePayload is not null)
            {
                payload = mutatePayload(payload);
            }

            var payloadBytes = SerializePayload(payload);
            var unsignedRequest = new SessionRequest
            {
                V = ProtocolConstants.Version,
                AuthMethod = method,
                ClientIdentity = payload.ClientIdentity,
                SessionId = payload.SessionId,
                ClientNonce = payload.ClientNonce,
                IssuedAt = payload.IssuedAt,
                ExpiresAt = payload.ExpiresAt,
                EncryptedSessionKey = encryptedSessionKeyOverride ?? payloadBytes,
                ClientEphemeralPublicKey = ephemeral.PublicKey,
                Signature = []
            };

            var handshake = BuildHandshake(unsignedRequest, nodeName);
            var signature = signer is null ? handshake : signer(handshake);

            var request = new SessionRequest
            {
                V = unsignedRequest.V,
                AuthMethod = unsignedRequest.AuthMethod,
                ClientIdentity = unsignedRequest.ClientIdentity,
                SessionId = unsignedRequest.SessionId,
                ClientNonce = unsignedRequest.ClientNonce,
                IssuedAt = unsignedRequest.IssuedAt,
                ExpiresAt = unsignedRequest.ExpiresAt,
                EncryptedSessionKey = unsignedRequest.EncryptedSessionKey,
                ClientEphemeralPublicKey = unsignedRequest.ClientEphemeralPublicKey,
                Signature = signature
            };

            return new ClientHandshake
            {
                NodeName = nodeName,
                Identity = identity,
                Method = method,
                SessionId = effectiveSessionId,
                ClientNonce = effectiveNonce,
                SessionKey = effectiveSessionKey,
                Payload = payload,
                PayloadBytes = payloadBytes,
                Handshake = handshake,
                Request = request,
                ClientEphemeralPrivateKey = ephemeral.PrivateKey
            };
        }

        /// <summary>
        /// Creates envelope.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="sessionId">The session id.</param>
        /// <param name="counter">The counter.</param>
        /// <param name="requestId">The request id.</param>
        /// <param name="plaintext">The plaintext.</param>
        /// <param name="method">The method.</param>
        /// <param name="path">The path.</param>
        /// <returns>The computed result.</returns>
        public static EncryptedEnvelope CreateEnvelope(
            byte[] key,
            byte[] sessionId,
            long counter,
            string requestId,
            byte[] plaintext,
            string method = "POST",
            string path = "/v1/state")
        {
            return CreateEnvelope(
                key,
                EnvelopeDirection.ClientToServer,
                sessionId,
                counter,
                requestId,
                plaintext,
                method,
                path);
        }

        /// <summary>
        /// Creates envelope.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="direction">The direction.</param>
        /// <param name="sessionId">The session id.</param>
        /// <param name="counter">The counter.</param>
        /// <param name="requestId">The request id.</param>
        /// <param name="plaintext">The plaintext.</param>
        /// <param name="method">The method.</param>
        /// <param name="path">The path.</param>
        /// <returns>The computed result.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the requested operation cannot be completed.</exception>
        public static EncryptedEnvelope CreateEnvelope(
            byte[] key,
            EnvelopeDirection direction,
            byte[] sessionId,
            long counter,
            string requestId,
            byte[] plaintext,
            string method = "POST",
            string path = "/v1/state")
        {
            var encrypted = EnvelopeCrypto.Encrypt(
                key,
                direction,
                ProtocolConstants.Version,
                counter,
                sessionId,
                method,
                path,
                requestId,
                plaintext);

            if (!encrypted.Success)
            {
                throw new InvalidOperationException("Test envelope encryption failed: " + encrypted.Failure);
            }

            return new EncryptedEnvelope
            {
                V = ProtocolConstants.Version,
                Sid = Base64Url.Encode(sessionId),
                Counter = counter,
                RequestId = requestId,
                Ciphertext = encrypted.Ciphertext,
                Tag = encrypted.Tag
            };
        }

        /// <summary>
        /// Performs decrypt envelope.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="direction">The direction.</param>
        /// <param name="sessionId">The session id.</param>
        /// <param name="envelope">The envelope.</param>
        /// <param name="method">The method.</param>
        /// <param name="path">The path.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the requested operation cannot be completed.</exception>
        public static byte[] DecryptEnvelope(
            byte[] key,
            EnvelopeDirection direction,
            byte[] sessionId,
            EncryptedEnvelope envelope,
            string method = "POST",
            string path = "/v1/state")
        {
            var decrypted = EnvelopeCrypto.Decrypt(
                key,
                direction,
                envelope.V,
                envelope.Counter,
                sessionId,
                method,
                path,
                envelope.RequestId,
                envelope.Ciphertext,
                envelope.Tag);

            if (!decrypted.Success)
            {
                throw new InvalidOperationException("Test envelope decryption failed: " + decrypted.Failure);
            }

            return decrypted.Plaintext;
        }

        /// <summary>
        /// Performs sha256.
        /// </summary>
        /// <param name="data">The data.</param>
        /// <returns>The resulting collection.</returns>
        public static byte[] Sha256(byte[] data)
        {
            return SHA256.HashData(data);
        }

        /// <summary>
        /// Performs utf8.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting collection.</returns>
        public static byte[] Utf8(string value)
        {
            return Encoding.UTF8.GetBytes(value);
        }
    }

    /// <summary>
    /// Provides the client handshake implementation used by tests.
    /// </summary>
    public sealed class ClientHandshake
    {
        /// <summary>
        /// Gets or sets the node name.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets or sets the identity.
        /// </summary>
        public required string Identity { get; init; }

        /// <summary>
        /// Gets or sets the method.
        /// </summary>
        public required AuthenticationMethod Method { get; init; }

        /// <summary>
        /// Gets or sets the session id.
        /// </summary>
        public required byte[] SessionId { get; init; }

        /// <summary>
        /// Gets or sets the client nonce.
        /// </summary>
        public required byte[] ClientNonce { get; init; }

        /// <summary>
        /// Gets or sets the session key.
        /// </summary>
        public required byte[] SessionKey { get; init; }

        /// <summary>
        /// Gets or sets the payload.
        /// </summary>
        public required SessionKeyPayload Payload { get; init; }

        /// <summary>
        /// Gets or sets the payload bytes.
        /// </summary>
        public required byte[] PayloadBytes { get; init; }

        /// <summary>
        /// Gets or sets the handshake.
        /// </summary>
        public required byte[] Handshake { get; init; }

        /// <summary>
        /// Gets or sets the request.
        /// </summary>
        public required SessionRequest Request { get; init; }

        /// <summary>
        /// Gets or sets the client ephemeral private key.
        /// </summary>
        public required byte[] ClientEphemeralPrivateKey { get; init; }

        /// <summary>
        /// Gets the transcript hash.
        /// </summary>
        public byte[] TranscriptHash => SessionCanonicalizer.ComputeTranscriptHash(Handshake);

        /// <summary>
        /// Performs effective session key.
        /// </summary>
        /// <param name="response">The response.</param>
        /// <returns>The resulting collection.</returns>
        public byte[] EffectiveSessionKey(SessionResponse response)
        {
            var shared = X25519.DeriveSharedSecret(
                ClientEphemeralPrivateKey,
                response.ServerEphemeralPublicKey);
            return SessionKeyDerivation.DeriveForwardSecretKey(shared, SessionKey);
        }

        /// <summary>
        /// Performs request key.
        /// </summary>
        /// <param name="response">The response.</param>
        /// <returns>The resulting collection.</returns>
        public byte[] RequestKey(SessionResponse response)
        {
            return SessionKeyDerivation.DeriveRequestKey(EffectiveSessionKey(response), TranscriptHash);
        }

        /// <summary>
        /// Performs response key.
        /// </summary>
        /// <param name="response">The response.</param>
        /// <returns>The resulting collection.</returns>
        public byte[] ResponseKey(SessionResponse response)
        {
            return SessionKeyDerivation.DeriveResponseKey(EffectiveSessionKey(response), TranscriptHash);
        }
    }
}
