namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Reason why a session operation was rejected. Values intentionally carry no secret material.
    /// </summary>
    public enum SessionFailureReason
    {
        /// <summary>No failure occurred.</summary>
        None = 0,
        /// <summary>The request was malformed.</summary>
        InvalidRequest = 1,
        /// <summary>The protocol version is not supported.</summary>
        UnsupportedVersion = 2,
        /// <summary>The authentication method is not supported.</summary>
        UnsupportedAuthMethod = 3,
        /// <summary>The client identity is not trusted.</summary>
        UntrustedIdentity = 4,
        /// <summary>The client signature failed verification.</summary>
        SignatureInvalid = 5,
        /// <summary>The request expiration time has passed.</summary>
        RequestExpired = 6,
        /// <summary>The request issue time is in the future.</summary>
        RequestNotYetValid = 7,
        /// <summary>The handshake validity period is too long.</summary>
        HandshakeLifetimeExceeded = 8,
        /// <summary>A session identifier or signature was already used.</summary>
        ReplayDetected = 9,
        /// <summary>The protected session key payload could not be decrypted.</summary>
        PayloadDecryptFailed = 10,
        /// <summary>The session key payload is malformed.</summary>
        PayloadInvalid = 11,
        /// <summary>The payload fields do not match the handshake fields.</summary>
        PayloadMismatch = 12,
        /// <summary>The payload exceeds the configured size limit.</summary>
        PayloadTooLarge = 13,
        /// <summary>The server response could not be signed.</summary>
        SigningFailed = 14,
        /// <summary>The active session limit has been reached.</summary>
        TooManySessions = 15,
        /// <summary>The session identifier is unknown.</summary>
        UnknownSession = 16,
        /// <summary>The session has exceeded its lifetime or idle timeout.</summary>
        SessionExpired = 17,
        /// <summary>The trust store version changed after the session was created.</summary>
        TrustChanged = 18,
        /// <summary>The encrypted envelope is malformed.</summary>
        EnvelopeInvalid = 19,
        /// <summary>The envelope counter did not match the expected counter.</summary>
        CounterRejected = 20,
        /// <summary>The envelope could not be authenticated and decrypted.</summary>
        DecryptionFailed = 21,
        /// <summary>An internal error prevented the operation from completing.</summary>
        InternalError = 22
    }
}
