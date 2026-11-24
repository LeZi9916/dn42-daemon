namespace Dn42Daemon.Security.Trust
{
    /// <summary>
    /// Reason why a trust store operation failed.
    /// </summary>
    public enum TrustFailureReason
    {
        None = 0,
        InvalidEntry = 1,
        DuplicateEntry = 2,
        EntryNotFound = 3,
        KeyMissing = 4,
        FingerprintMismatch = 5,
        InvalidDocument = 6,
        IoError = 7
    }

    /// <summary>
    /// Raised when the trust document cannot be loaded or is structurally invalid. The message and
    /// reason never contain key material.
    /// </summary>
    public sealed class TrustStoreException : Exception
    {
        public TrustStoreException(TrustFailureReason reason, string message)
            : base(message)
        {
            Reason = reason;
        }

        public TrustStoreException(TrustFailureReason reason, string message, Exception innerException)
            : base(message, innerException)
        {
            Reason = reason;
        }

        public TrustFailureReason Reason { get; }
    }

    /// <summary>
    /// Result of a trust store mutation.
    /// </summary>
    public sealed class TrustChangeResult
    {
        public bool Success { get; init; }

        public TrustFailureReason Failure { get; init; }

        /// <summary>
        /// Gets the trust version after the operation (unchanged when the operation failed).
        /// </summary>
        public string Version { get; init; } = string.Empty;

        public static TrustChangeResult Changed(string version)
        {
            return new TrustChangeResult
            {
                Success = true,
                Failure = TrustFailureReason.None,
                Version = version
            };
        }

        public static TrustChangeResult Failed(TrustFailureReason failure)
        {
            return new TrustChangeResult
            {
                Success = false,
                Failure = failure
            };
        }
    }
}
