namespace Dn42Daemon.Contracts.Models
{
    public sealed class AuditRequest
    {
        public string? Month { get; init; }

        public int Limit { get; init; } = 100;
    }

    public sealed class AuditResponse
    {
        public List<AuditEntry> Entries { get; init; } = [];

        public bool ChainValid { get; init; }

        public int ChainLength { get; init; }

        public string? ChainError { get; init; }
    }
}
