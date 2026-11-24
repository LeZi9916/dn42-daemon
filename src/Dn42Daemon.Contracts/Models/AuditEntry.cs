namespace Dn42Daemon.Contracts.Models
{
    public sealed class AuditEntry
    {
        public DateTimeOffset Timestamp { get; init; }

        public required string Actor { get; init; }

        public required string AuthMethod { get; init; }

        public required string RequestId { get; init; }

        public string? OperationId { get; init; }

        public required string NodeName { get; init; }

        public required string Action { get; init; }

        public long BaseGeneration { get; init; }

        public long TargetGeneration { get; init; }

        public int ChangedFiles { get; init; }

        public int ChangedResources { get; init; }

        public required string Result { get; init; }

        public long DurationMilliseconds { get; init; }

        public string? ErrorCode { get; init; }

        public string PreviousHash { get; init; } = string.Empty;

        public string Hash { get; init; } = string.Empty;
    }
}
