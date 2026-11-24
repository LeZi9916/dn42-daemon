using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Protocol
{

    [JsonConverter(typeof(JsonStringEnumConverter<AuthenticationMethod>))]
    public enum AuthenticationMethod
    {
        OpenPgp,
        Ssh
    }

    [JsonConverter(typeof(JsonStringEnumConverter<TrustRole>))]
    public enum TrustRole
    {
        Admin,
        ReadOnly
    }

    public static class ProtocolConstants
    {
        public const int Version = 1;

        public const string ApiVersion = "v1";

        public const string HandshakePrefix = "dn42-daemon-session-v1";

        public const string ResponsePrefix = "dn42-daemon-session-response-v1";

        public const string ServerConfirmPrefix = "server-confirm";

        public const string SessionHeader = "X-Dn42-Session";

        public const string CounterHeader = "X-Dn42-Counter";

        public const string RequestIdHeader = "X-Dn42-Request-Id";

        public const string ClientHeader = "X-Dn42-Client";

        public const string ClientHeaderValue = "desktop";

        public const string ContentType = "application/json";

        public const string C2sInfo = "dn42-daemon/v1/c2s";

        public const string S2cInfo = "dn42-daemon/v1/s2c";

        public const int SessionKeyBytes = 32;

        public const int NonceBytes = 32;

        public const int SessionIdBytes = 16;

        public const int TagBytes = 16;

        public const int MaxHandshakeLifetimeSeconds = 120;

        public const int ReplayWindowMinutes = 10;
    }

    public sealed class SessionRequest
    {
        public int V { get; init; } = ProtocolConstants.Version;

        public AuthenticationMethod AuthMethod { get; init; }

        public required string ClientIdentity { get; init; }

        public byte[] SessionId { get; init; } = [];

        public byte[] ClientNonce { get; init; } = [];

        public long IssuedAt { get; init; }

        public long ExpiresAt { get; init; }

        public byte[] EncryptedSessionKey { get; init; } = [];

        public byte[] ClientEphemeralPublicKey { get; init; } = [];

        public byte[] Signature { get; set; } = [];
    }

    public sealed class SessionKeyPayload
    {
        public int V { get; init; } = ProtocolConstants.Version;

        public byte[] SessionId { get; init; } = [];

        public byte[] SessionKey { get; init; } = [];

        public byte[] ClientNonce { get; init; } = [];

        public required string ClientIdentity { get; init; }

        public long IssuedAt { get; init; }

        public long ExpiresAt { get; init; }

        public required string NodeName { get; init; }
    }

    public sealed class SessionResponse
    {
        public int V { get; init; } = ProtocolConstants.Version;

        public byte[] SessionId { get; init; } = [];

        public byte[] ServerNonce { get; init; } = [];

        public byte[] ServerEphemeralPublicKey { get; init; } = [];

        public required string ServerIdentity { get; init; }

        public long IssuedAt { get; init; }

        public long ExpiresAt { get; init; }

        public byte[] Hmac { get; init; } = [];

        public byte[] Signature { get; init; } = [];
    }

    public sealed class EncryptedEnvelope
    {
        public int V { get; init; } = ProtocolConstants.Version;

        public required string Sid { get; init; }

        public long Counter { get; init; }

        public required string RequestId { get; init; }

        public byte[] Ciphertext { get; init; } = [];

        public byte[] Tag { get; init; } = [];
    }

    public sealed class TrustEntry
    {
        public required string Name { get; init; }

        public AuthenticationMethod Method { get; init; }

        public required string Identity { get; init; }

        public TrustRole Role { get; init; }

        public string? Fingerprint { get; init; }

        public DateTimeOffset AddedAt { get; init; }
    }

    public sealed class TrustStoreDocument
    {
        public int SchemaVersion { get; init; } = 1;

        public List<TrustEntry> Entries { get; init; } = [];
    }
}
