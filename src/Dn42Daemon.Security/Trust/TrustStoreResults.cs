namespace Dn42Daemon.Security.Trust
{
    /// <summary>
    /// Reason why a trust store operation failed.
    /// </summary>
    public enum TrustFailureReason
    {
        /// <summary>No failure occurred.</summary>
        None = 0,
        /// <summary>A trust entry is malformed.</summary>
        InvalidEntry = 1,
        /// <summary>An entry with the same identity and method already exists.</summary>
        DuplicateEntry = 2,
        /// <summary>No matching trust entry exists.</summary>
        EntryNotFound = 3,
        /// <summary>A required SSH public key was not supplied.</summary>
        KeyMissing = 4,
        /// <summary>A key fingerprint does not match the configured fingerprint.</summary>
        FingerprintMismatch = 5,
        /// <summary>The trust document is invalid.</summary>
        InvalidDocument = 6,
        /// <summary>The trust document or an SSH public key could not be read or written.</summary>
        IoError = 7
    }

    /// <summary>
    /// Raised when the trust document cannot be loaded or is structurally invalid. The message and
    /// reason never contain key material.
    /// </summary>
    public sealed class TrustStoreException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TrustStoreException"/> class.
        /// </summary>
        /// <param name="reason">The reason the trust store operation failed.</param>
        /// <param name="message">The message describing the failure.</param>
        public TrustStoreException(TrustFailureReason reason, string message)
            : base(message)
        {
            Reason = reason;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="TrustStoreException"/> class with an inner exception.
        /// </summary>
        /// <param name="reason">The reason the trust store operation failed.</param>
        /// <param name="message">The message describing the failure.</param>
        /// <param name="innerException">The underlying exception.</param>
        public TrustStoreException(TrustFailureReason reason, string message, Exception innerException)
            : base(message, innerException)
        {
            Reason = reason;
        }

        /// <summary>Gets the reason the trust store operation failed.</summary>
        public TrustFailureReason Reason { get; }
    }

    /// <summary>
    /// Result of a trust store mutation.
    /// </summary>
    public sealed class TrustChangeResult
    {
        /// <summary>Gets a value indicating whether the mutation succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the reason the mutation failed.</summary>
        public TrustFailureReason Failure { get; init; }

        /// <summary>
        /// Gets the trust version after the operation (unchanged when the operation failed).
        /// </summary>
        public string Version { get; init; } = string.Empty;

        /// <summary>Creates a successful mutation result.</summary>
        /// <param name="version">The trust version after the mutation.</param>
        /// <returns>A successful mutation result.</returns>
        public static TrustChangeResult Changed(string version)
        {
            return new TrustChangeResult
            {
                Success = true,
                Failure = TrustFailureReason.None,
                Version = version
            };
        }

        /// <summary>Creates a failed mutation result.</summary>
        /// <param name="failure">The reason the mutation failed.</param>
        /// <returns>A failed mutation result.</returns>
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
