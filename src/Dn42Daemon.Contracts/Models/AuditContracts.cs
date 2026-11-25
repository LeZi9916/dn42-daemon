namespace Dn42Daemon.Contracts.Models
{
    /// <summary>
    /// Request for audit log entries.
    /// </summary>
    public sealed class AuditRequest
    {
        /// <summary>
        /// Gets or initializes an optional month filter in YYYY-MM form.
        /// </summary>
        public string? Month { get; init; }

        /// <summary>
        /// Gets or initializes the maximum number of audit entries to return.
        /// </summary>
        public int Limit { get; init; } = 100;
    }

    /// <summary>
    /// Response containing audit entries and hash chain validation results.
    /// </summary>
    public sealed class AuditResponse
    {
        /// <summary>
        /// Gets or initializes the audit entries.
        /// </summary>
        public List<AuditEntry> Entries { get; init; } = [];

        /// <summary>
        /// Gets or initializes whether the hash chain is valid.
        /// </summary>
        public bool ChainValid { get; init; }

        /// <summary>
        /// Gets or initializes the number of entries in the hash chain.
        /// </summary>
        public int ChainLength { get; init; }

        /// <summary>
        /// Gets or initializes a description of the first chain validation error, if any.
        /// </summary>
        public string? ChainError { get; init; }
    }
}
