namespace Dn42Daemon.Contracts.Models
{
    /// <summary>
    /// One entry in the append-only audit log.
    /// </summary>
    public sealed class AuditEntry
    {
        /// <summary>
        /// Gets or initializes the time when the audited action occurred.
        /// </summary>
        public DateTimeOffset Timestamp { get; init; }

        /// <summary>
        /// Gets or initializes the actor that performed the action.
        /// </summary>
        public required string Actor { get; init; }

        /// <summary>
        /// Gets or initializes the authentication method used by the actor.
        /// </summary>
        public required string AuthMethod { get; init; }

        /// <summary>
        /// Gets or initializes the identifier of the request that produced the entry.
        /// </summary>
        public required string RequestId { get; init; }

        /// <summary>
        /// Gets or initializes the identifier of the related operation, if any.
        /// </summary>
        public string? OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the name of the node the action targeted.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets or initializes the action that was performed.
        /// </summary>
        public required string Action { get; init; }

        /// <summary>
        /// Gets or initializes the generation the action started from.
        /// </summary>
        public long BaseGeneration { get; init; }

        /// <summary>
        /// Gets or initializes the resulting generation.
        /// </summary>
        public long TargetGeneration { get; init; }

        /// <summary>
        /// Gets or initializes the number of files changed by the action.
        /// </summary>
        public int ChangedFiles { get; init; }

        /// <summary>
        /// Gets or initializes the number of network resources changed by the action.
        /// </summary>
        public int ChangedResources { get; init; }

        /// <summary>
        /// Gets or initializes the result of the action.
        /// </summary>
        public required string Result { get; init; }

        /// <summary>
        /// Gets or initializes the duration of the action in milliseconds.
        /// </summary>
        public long DurationMilliseconds { get; init; }

        /// <summary>
        /// Gets or initializes the error code when the action failed.
        /// </summary>
        public string? ErrorCode { get; init; }

        /// <summary>
        /// Gets or initializes the hash of the preceding audit entry.
        /// </summary>
        public string PreviousHash { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the hash of this audit entry.
        /// </summary>
        public string Hash { get; init; } = string.Empty;
    }
}
