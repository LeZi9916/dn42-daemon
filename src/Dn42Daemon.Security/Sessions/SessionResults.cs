using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Result of a session handshake.
    /// </summary>
    public sealed class SessionCreationResult
    {
        public bool Success { get; init; }

        public SessionFailureReason Failure { get; init; }

        public SessionResponse? Response { get; init; }

        public TrustRole Role { get; init; }

        public string Identity { get; init; } = string.Empty;

        public static SessionCreationResult Created(
            SessionResponse response,
            TrustRole role,
            string identity)
        {
            return new SessionCreationResult
            {
                Success = true,
                Failure = SessionFailureReason.None,
                Response = response,
                Role = role,
                Identity = identity
            };
        }

        public static SessionCreationResult Failed(SessionFailureReason reason)
        {
            return new SessionCreationResult
            {
                Success = false,
                Failure = reason
            };
        }
    }

    /// <summary>
    /// Result of looking up a live session.
    /// </summary>
    public sealed class SessionLookupResult
    {
        public bool Success { get; init; }

        public SessionFailureReason Failure { get; init; }

        public TrustRole Role { get; init; }

        public string Identity { get; init; } = string.Empty;

        public DateTimeOffset ExpiresAt { get; init; }

        public static SessionLookupResult Found(
            TrustRole role,
            string identity,
            DateTimeOffset expiresAt)
        {
            return new SessionLookupResult
            {
                Success = true,
                Failure = SessionFailureReason.None,
                Role = role,
                Identity = identity,
                ExpiresAt = expiresAt
            };
        }

        public static SessionLookupResult Failed(SessionFailureReason reason)
        {
            return new SessionLookupResult
            {
                Success = false,
                Failure = reason
            };
        }
    }

    /// <summary>
    /// Result of decrypting a request envelope.
    /// </summary>
    public sealed class SessionOpenResult
    {
        public bool Success { get; init; }

        public SessionFailureReason Failure { get; init; }

        public byte[] Plaintext { get; init; } = [];

        public long Counter { get; init; }

        public TrustRole Role { get; init; }

        public string Identity { get; init; } = string.Empty;

        public static SessionOpenResult Opened(
            byte[] plaintext,
            long counter,
            TrustRole role,
            string identity)
        {
            return new SessionOpenResult
            {
                Success = true,
                Failure = SessionFailureReason.None,
                Plaintext = plaintext,
                Counter = counter,
                Role = role,
                Identity = identity
            };
        }

        public static SessionOpenResult Failed(SessionFailureReason reason)
        {
            return new SessionOpenResult
            {
                Success = false,
                Failure = reason
            };
        }
    }

    /// <summary>
    /// Result of sealing a response envelope.
    /// </summary>
    public sealed class SessionSealResult
    {
        public bool Success { get; init; }

        public SessionFailureReason Failure { get; init; }

        public EncryptedEnvelope? Envelope { get; init; }

        public static SessionSealResult Sealed(EncryptedEnvelope envelope)
        {
            return new SessionSealResult
            {
                Success = true,
                Failure = SessionFailureReason.None,
                Envelope = envelope
            };
        }

        public static SessionSealResult Failed(SessionFailureReason reason)
        {
            return new SessionSealResult
            {
                Success = false,
                Failure = reason
            };
        }
    }
}
