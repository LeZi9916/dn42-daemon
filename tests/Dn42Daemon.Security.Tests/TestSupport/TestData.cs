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
    public static class TestData
    {
        public const string NodeName = "cn1";

        public const string ClientIdentity = "alice@example.dn42";

        public const string Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";

        public const string SshPublicKey =
            "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIDPpR3pb0lqMDcI+tqe+Csn38zfkkWxm3j0eQjtoKzed dn42-test";

        public static readonly DateTimeOffset DefaultNow = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public static byte[] SessionId(byte seed = 0x10)
        {
            return Enumerable.Range(0, ProtocolConstants.SessionIdBytes)
                .Select(index => (byte)(seed + index))
                .ToArray();
        }

        public static byte[] Nonce(byte seed = 0x20)
        {
            return Enumerable.Range(0, ProtocolConstants.NonceBytes)
                .Select(index => (byte)(seed + index))
                .ToArray();
        }

        public static byte[] SessionKey(byte seed = 0x40)
        {
            return Enumerable.Range(0, ProtocolConstants.SessionKeyBytes)
                .Select(index => (byte)(seed + index))
                .ToArray();
        }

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

        public static byte[] SerializePayload(SessionKeyPayload payload)
        {
            return JsonSerializer.SerializeToUtf8Bytes(
                payload,
                Dn42JsonContext.Default.SessionKeyPayload);
        }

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

        public static byte[] BuildHandshake(SessionRequest request, string nodeName = NodeName)
        {
            return SessionCanonicalizer.BuildHandshakeBytes(request, nodeName);
        }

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

        public static byte[] Sha256(byte[] data)
        {
            return SHA256.HashData(data);
        }

        public static byte[] Utf8(string value)
        {
            return Encoding.UTF8.GetBytes(value);
        }
    }

    public sealed class ClientHandshake
    {
        public required string NodeName { get; init; }

        public required string Identity { get; init; }

        public required AuthenticationMethod Method { get; init; }

        public required byte[] SessionId { get; init; }

        public required byte[] ClientNonce { get; init; }

        public required byte[] SessionKey { get; init; }

        public required SessionKeyPayload Payload { get; init; }

        public required byte[] PayloadBytes { get; init; }

        public required byte[] Handshake { get; init; }

        public required SessionRequest Request { get; init; }

        public required byte[] ClientEphemeralPrivateKey { get; init; }

        public byte[] TranscriptHash => SessionCanonicalizer.ComputeTranscriptHash(Handshake);

        public byte[] EffectiveSessionKey(SessionResponse response)
        {
            var shared = X25519.DeriveSharedSecret(
                ClientEphemeralPrivateKey,
                response.ServerEphemeralPublicKey);
            return SessionKeyDerivation.DeriveForwardSecretKey(shared, SessionKey);
        }

        public byte[] RequestKey(SessionResponse response)
        {
            return SessionKeyDerivation.DeriveRequestKey(EffectiveSessionKey(response), TranscriptHash);
        }

        public byte[] ResponseKey(SessionResponse response)
        {
            return SessionKeyDerivation.DeriveResponseKey(EffectiveSessionKey(response), TranscriptHash);
        }
    }
}
