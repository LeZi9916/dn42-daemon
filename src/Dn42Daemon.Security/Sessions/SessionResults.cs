using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Result of a session handshake.
    /// </summary>
    public sealed class SessionCreationResult
    {
        /// <summary>Gets a value indicating whether the handshake succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the reason the handshake failed.</summary>
        public SessionFailureReason Failure { get; init; }

        /// <summary>Gets the response to return to the client on success.</summary>
        public SessionResponse? Response { get; init; }

        /// <summary>Gets the trust role assigned to the session.</summary>
        public TrustRole Role { get; init; }

        /// <summary>Gets the authenticated client identity.</summary>
        public string Identity { get; init; } = string.Empty;

        /// <summary>Creates a successful handshake result.</summary>
        /// <param name="response">The session response to return to the client.</param>
        /// <param name="role">The trust role assigned to the session.</param>
        /// <param name="identity">The authenticated client identity.</param>
        /// <returns>A successful handshake result.</returns>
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

        /// <summary>Creates a failed handshake result.</summary>
        /// <param name="reason">The reason the handshake failed.</param>
        /// <returns>A failed handshake result.</returns>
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
        /// <summary>Gets a value indicating whether the session lookup succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the reason the lookup failed.</summary>
        public SessionFailureReason Failure { get; init; }

        /// <summary>Gets the trust role assigned to the session.</summary>
        public TrustRole Role { get; init; }

        /// <summary>Gets the authenticated client identity.</summary>
        public string Identity { get; init; } = string.Empty;

        /// <summary>Gets the absolute expiration time of the session.</summary>
        public DateTimeOffset ExpiresAt { get; init; }

        /// <summary>Creates a successful lookup result.</summary>
        /// <param name="role">The trust role assigned to the session.</param>
        /// <param name="identity">The authenticated client identity.</param>
        /// <param name="expiresAt">The absolute expiration time of the session.</param>
        /// <returns>A successful lookup result.</returns>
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

        /// <summary>Creates a failed lookup result.</summary>
        /// <param name="reason">The reason the lookup failed.</param>
        /// <returns>A failed lookup result.</returns>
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
        /// <summary>Gets a value indicating whether the request envelope was opened.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the reason the request could not be opened.</summary>
        public SessionFailureReason Failure { get; init; }

        /// <summary>Gets the authenticated request plaintext.</summary>
        public byte[] Plaintext { get; init; } = [];

        /// <summary>Gets the counter from the accepted request envelope.</summary>
        public long Counter { get; init; }

        /// <summary>Gets the trust role assigned to the session.</summary>
        public TrustRole Role { get; init; }

        /// <summary>Gets the authenticated client identity.</summary>
        public string Identity { get; init; } = string.Empty;

        /// <summary>Creates a successful request-open result.</summary>
        /// <param name="plaintext">The authenticated request plaintext.</param>
        /// <param name="counter">The counter from the request envelope.</param>
        /// <param name="role">The trust role assigned to the session.</param>
        /// <param name="identity">The authenticated client identity.</param>
        /// <returns>A successful request-open result.</returns>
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

        /// <summary>Creates a failed request-open result.</summary>
        /// <param name="reason">The reason the request could not be opened.</param>
        /// <returns>A failed request-open result.</returns>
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
        /// <summary>Gets a value indicating whether the response envelope was sealed.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the reason the response could not be sealed.</summary>
        public SessionFailureReason Failure { get; init; }

        /// <summary>Gets the encrypted response envelope on success.</summary>
        public EncryptedEnvelope? Envelope { get; init; }

        /// <summary>Creates a successful response-seal result.</summary>
        /// <param name="envelope">The encrypted response envelope.</param>
        /// <returns>A successful response-seal result.</returns>
        public static SessionSealResult Sealed(EncryptedEnvelope envelope)
        {
            return new SessionSealResult
            {
                Success = true,
                Failure = SessionFailureReason.None,
                Envelope = envelope
            };
        }

        /// <summary>Creates a failed response-seal result.</summary>
        /// <param name="reason">The reason the response could not be sealed.</param>
        /// <returns>A failed response-seal result.</returns>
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
