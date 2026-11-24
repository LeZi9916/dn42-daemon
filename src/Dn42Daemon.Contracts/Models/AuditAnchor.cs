namespace Dn42Daemon.Contracts.Models
{
    public sealed class AuditAnchorOptions
    {
        public bool Enabled { get; init; }

        public string? Endpoint { get; init; }

        public string? BearerToken { get; init; }

        public int IntervalSeconds { get; init; } = 300;

        public int TimeoutSeconds { get; init; } = 15;

        public int MaxPending { get; init; } = 100;
    }

    public sealed class AuditAnchorPayload
    {
        public int V { get; init; } = 1;

        public required string NodeName { get; init; }

        public long GeneratedAt { get; init; }

        public long EntryCount { get; init; }

        public required string HeadHash { get; init; }

        public required string LastRequestId { get; init; }

        public required string LastTimestamp { get; init; }

        public required string Month { get; init; }
    }

    public sealed class AuditAnchorDocument
    {
        public required AuditAnchorPayload Payload { get; init; }

        public required string SigningFingerprint { get; init; }

        public byte[] Signature { get; init; } = [];
    }
}
