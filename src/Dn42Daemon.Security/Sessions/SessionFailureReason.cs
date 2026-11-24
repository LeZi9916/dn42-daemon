namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Reason why a session operation was rejected. Values intentionally carry no secret material.
    /// </summary>
    public enum SessionFailureReason
    {
        None = 0,
        InvalidRequest = 1,
        UnsupportedVersion = 2,
        UnsupportedAuthMethod = 3,
        UntrustedIdentity = 4,
        SignatureInvalid = 5,
        RequestExpired = 6,
        RequestNotYetValid = 7,
        HandshakeLifetimeExceeded = 8,
        ReplayDetected = 9,
        PayloadDecryptFailed = 10,
        PayloadInvalid = 11,
        PayloadMismatch = 12,
        PayloadTooLarge = 13,
        SigningFailed = 14,
        TooManySessions = 15,
        UnknownSession = 16,
        SessionExpired = 17,
        TrustChanged = 18,
        EnvelopeInvalid = 19,
        CounterRejected = 20,
        DecryptionFailed = 21,
        InternalError = 22
    }
}
