using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Protocol
{

    /// <summary>
    /// Authentication methods accepted for client sessions.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<AuthenticationMethod>))]
    public enum AuthenticationMethod
    {
        /// <summary>OpenPGP signature-based authentication.</summary>
        OpenPgp,
        /// <summary>SSH key signature-based authentication.</summary>
        Ssh
    }

    /// <summary>
    /// Roles that can be granted to a trusted client.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<TrustRole>))]
    public enum TrustRole
    {
        /// <summary>Full administrative access.</summary>
        Admin,
        /// <summary>Read-only access.</summary>
        ReadOnly
    }

    /// <summary>
    /// Constants defining the session protocol and its HTTP headers.
    /// </summary>
    public static class ProtocolConstants
    {
        /// <summary>
        /// Session protocol version.
        /// </summary>
        public const int Version = 1;

        /// <summary>
        /// HTTP API version string.
        /// </summary>
        public const string ApiVersion = "v1";

        /// <summary>
        /// Prefix used in the client handshake signature payload.
        /// </summary>
        public const string HandshakePrefix = "dn42-daemon-session-v1";

        /// <summary>
        /// Prefix used in the server handshake response signature payload.
        /// </summary>
        public const string ResponsePrefix = "dn42-daemon-session-response-v1";

        /// <summary>
        /// Prefix used in the server confirmation signature payload.
        /// </summary>
        public const string ServerConfirmPrefix = "server-confirm";

        /// <summary>
        /// HTTP header carrying the session identifier.
        /// </summary>
        public const string SessionHeader = "X-Dn42-Session";

        /// <summary>
        /// HTTP header carrying the request counter.
        /// </summary>
        public const string CounterHeader = "X-Dn42-Counter";

        /// <summary>
        /// HTTP header carrying the request identifier.
        /// </summary>
        public const string RequestIdHeader = "X-Dn42-Request-Id";

        /// <summary>
        /// HTTP header identifying the client type.
        /// </summary>
        public const string ClientHeader = "X-Dn42-Client";

        /// <summary>
        /// Expected value of the client header for the desktop client.
        /// </summary>
        public const string ClientHeaderValue = "desktop";

        /// <summary>
        /// Media type used for request and response bodies.
        /// </summary>
        public const string ContentType = "application/json";

        /// <summary>
        /// HKDF info label for client-to-server session keys.
        /// </summary>
        public const string C2sInfo = "dn42-daemon/v1/c2s";

        /// <summary>
        /// HKDF info label for server-to-client session keys.
        /// </summary>
        public const string S2cInfo = "dn42-daemon/v1/s2c";

        /// <summary>
        /// Length of a session key in bytes.
        /// </summary>
        public const int SessionKeyBytes = 32;

        /// <summary>
        /// Length of a handshake nonce in bytes.
        /// </summary>
        public const int NonceBytes = 32;

        /// <summary>
        /// Length of a session identifier in bytes.
        /// </summary>
        public const int SessionIdBytes = 16;

        /// <summary>
        /// Length of an AES-GCM authentication tag in bytes.
        /// </summary>
        public const int TagBytes = 16;

        /// <summary>
        /// Maximum allowed age of a handshake request in seconds.
        /// </summary>
        public const int MaxHandshakeLifetimeSeconds = 120;

        /// <summary>
        /// Size of the replay-protection window in minutes.
        /// </summary>
        public const int ReplayWindowMinutes = 10;
    }

    /// <summary>
    /// Client request to establish a new session.
    /// </summary>
    public sealed class SessionRequest
    {
        /// <summary>
        /// Gets or initializes the protocol or payload version.
        /// </summary>
        public int V { get; init; } = ProtocolConstants.Version;

        /// <summary>
        /// Gets or initializes the authentication method used for this handshake.
        /// </summary>
        public AuthenticationMethod AuthMethod { get; init; }

        /// <summary>
        /// Gets or initializes the client identity string.
        /// </summary>
        public required string ClientIdentity { get; init; }

        /// <summary>
        /// Gets or initializes the session identifier.
        /// </summary>
        public byte[] SessionId { get; init; } = [];

        /// <summary>
        /// Gets or initializes the client's handshake nonce.
        /// </summary>
        public byte[] ClientNonce { get; init; } = [];

        /// <summary>
        /// Gets or initializes the time when the item was issued.
        /// </summary>
        public long IssuedAt { get; init; }

        /// <summary>
        /// Gets or initializes the time when the item expires.
        /// </summary>
        public long ExpiresAt { get; init; }

        /// <summary>
        /// Gets or initializes the encrypted session key.
        /// </summary>
        public byte[] EncryptedSessionKey { get; init; } = [];

        /// <summary>
        /// Gets or initializes the client's ephemeral public key.
        /// </summary>
        public byte[] ClientEphemeralPublicKey { get; init; } = [];

        /// <summary>
        /// Gets or initializes the client's signature over the handshake request.
        /// </summary>
        public byte[] Signature { get; set; } = [];
    }

    /// <summary>
    /// Payload encrypted for the client during session establishment.
    /// </summary>
    public sealed class SessionKeyPayload
    {
        /// <summary>
        /// Gets or initializes the protocol or payload version.
        /// </summary>
        public int V { get; init; } = ProtocolConstants.Version;

        /// <summary>
        /// Gets or initializes the session identifier.
        /// </summary>
        public byte[] SessionId { get; init; } = [];

        /// <summary>
        /// Gets or initializes the session key.
        /// </summary>
        public byte[] SessionKey { get; init; } = [];

        /// <summary>
        /// Gets or initializes the client's handshake nonce.
        /// </summary>
        public byte[] ClientNonce { get; init; } = [];

        /// <summary>
        /// Gets or initializes the client identity string.
        /// </summary>
        public required string ClientIdentity { get; init; }

        /// <summary>
        /// Gets or initializes the time when the item was issued.
        /// </summary>
        public long IssuedAt { get; init; }

        /// <summary>
        /// Gets or initializes the time when the item expires.
        /// </summary>
        public long ExpiresAt { get; init; }

        /// <summary>
        /// Gets or initializes the node name.
        /// </summary>
        public required string NodeName { get; init; }
    }

    /// <summary>
    /// Server response to a session establishment request.
    /// </summary>
    public sealed class SessionResponse
    {
        /// <summary>
        /// Gets or initializes the protocol or payload version.
        /// </summary>
        public int V { get; init; } = ProtocolConstants.Version;

        /// <summary>
        /// Gets or initializes the session identifier.
        /// </summary>
        public byte[] SessionId { get; init; } = [];

        /// <summary>
        /// Gets or initializes the server's handshake nonce.
        /// </summary>
        public byte[] ServerNonce { get; init; } = [];

        /// <summary>
        /// Gets or initializes the server's ephemeral public key.
        /// </summary>
        public byte[] ServerEphemeralPublicKey { get; init; } = [];

        /// <summary>
        /// Gets or initializes the server identity string.
        /// </summary>
        public required string ServerIdentity { get; init; }

        /// <summary>
        /// Gets or initializes the time when the item was issued.
        /// </summary>
        public long IssuedAt { get; init; }

        /// <summary>
        /// Gets or initializes the time when the item expires.
        /// </summary>
        public long ExpiresAt { get; init; }

        /// <summary>
        /// Gets or initializes the HMAC authenticating the handshake response.
        /// </summary>
        public byte[] Hmac { get; init; } = [];

        /// <summary>
        /// Gets or initializes the server's signature over the handshake response.
        /// </summary>
        public byte[] Signature { get; init; } = [];
    }

    /// <summary>
    /// Encrypted request or response envelope carrying an authenticated counter.
    /// </summary>
    public sealed class EncryptedEnvelope
    {
        /// <summary>
        /// Gets or initializes the protocol or payload version.
        /// </summary>
        public int V { get; init; } = ProtocolConstants.Version;

        /// <summary>
        /// Gets or initializes the Base64URL-encoded session identifier.
        /// </summary>
        public required string Sid { get; init; }

        /// <summary>
        /// Gets or initializes the monotonically increasing request counter.
        /// </summary>
        public long Counter { get; init; }

        /// <summary>
        /// Gets or initializes the identifier of the request.
        /// </summary>
        public required string RequestId { get; init; }

        /// <summary>
        /// Gets or initializes the encrypted payload.
        /// </summary>
        public byte[] Ciphertext { get; init; } = [];

        /// <summary>
        /// Gets or initializes the authentication tag.
        /// </summary>
        public byte[] Tag { get; init; } = [];
    }

    /// <summary>
    /// One entry in the daemon's trust store.
    /// </summary>
    public sealed class TrustEntry
    {
        /// <summary>
        /// Gets or initializes the display name of the trust entry.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the authentication method.
        /// </summary>
        public AuthenticationMethod Method { get; init; }

        /// <summary>
        /// Gets or initializes the identity of the trusted client.
        /// </summary>
        public required string Identity { get; init; }

        /// <summary>
        /// Gets or initializes the role granted to the trusted client.
        /// </summary>
        public TrustRole Role { get; init; }

        /// <summary>
        /// Gets or initializes the fingerprint of the trusted identity.
        /// </summary>
        public string? Fingerprint { get; init; }

        /// <summary>
        /// Gets or initializes the time when the entry was added.
        /// </summary>
        public DateTimeOffset AddedAt { get; init; }
    }

    /// <summary>
    /// Document containing all trusted client entries.
    /// </summary>
    public sealed class TrustStoreDocument
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the trusted client entries.
        /// </summary>
        public List<TrustEntry> Entries { get; init; } = [];
    }
}
