namespace Dn42Daemon.Core.Networking
{
    public enum CommitConfirmOutcome
    {
        NotFound,
        StillPending,
        Confirmed,
        TimedOut,
        Cancelled,
        Failed
    }

    public sealed class CommitConfirmOptions
    {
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

    public sealed class CommitConfirmRestoreResult
    {
        public PendingCommit? Pending { get; init; }

        public bool RolledBackImmediately { get; init; }

        public CommitConfirmOutcome? Outcome { get; init; }
    }
}
