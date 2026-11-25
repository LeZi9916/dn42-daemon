namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Defines the commit confirm outcome values.
    /// </summary>
    public enum CommitConfirmOutcome
    {
        /// <summary>
        /// Represents the not found value.
        /// </summary>
        NotFound,
        /// <summary>
        /// Represents the still pending value.
        /// </summary>
        StillPending,
        /// <summary>
        /// Represents the confirmed value.
        /// </summary>
        Confirmed,
        /// <summary>
        /// Represents the timed out value.
        /// </summary>
        TimedOut,
        /// <summary>
        /// Represents the cancelled value.
        /// </summary>
        Cancelled,
        /// <summary>
        /// Represents the failed value.
        /// </summary>
        Failed
    }

    /// <summary>
    /// Represents the Commit confirm options.
    /// </summary>
    public sealed class CommitConfirmOptions
    {
        /// <summary>
        /// Gets the default.
        /// </summary>
        public static CommitConfirmOptions Default { get; } = new();

        /// <summary>
        /// Default window during which an applied change must be confirmed before it is rolled back.
        /// </summary>
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(120);

        /// <summary>
        /// Upper bound accepted for an explicitly requested timeout.
        /// </summary>
        public TimeSpan MaxTimeout { get; init; } = TimeSpan.FromMinutes(30);
    }

    /// <summary>
    /// Represents the Commit confirm restore result.
    /// </summary>
    public sealed class CommitConfirmRestoreResult
    {
        /// <summary>
        /// Gets or initializes the pending.
        /// </summary>
        public PendingCommit? Pending { get; init; }

        /// <summary>
        /// Gets or initializes the rolled back immediately.
        /// </summary>
        public bool RolledBackImmediately { get; init; }

        /// <summary>
        /// Gets or initializes the outcome.
        /// </summary>
        public CommitConfirmOutcome? Outcome { get; init; }
    }
}
