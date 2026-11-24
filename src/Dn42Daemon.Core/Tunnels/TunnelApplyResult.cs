using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Tunnels
{
    public enum TunnelApplyOutcome
    {
        Created,
        Updated,
        Recreated,
        Deleted,
        Unchanged
    }

    /// <summary>Outcome of applying one tunnel.</summary>
    public sealed class TunnelApplyResult
    {
        public required string Name { get; init; }

        public TunnelKind Kind { get; init; }

        public TunnelApplyOutcome Outcome { get; init; }

        public bool Recreated => Outcome == TunnelApplyOutcome.Recreated;

        public DateTimeOffset AppliedAt { get; init; }

        public IReadOnlyList<string> Addresses { get; init; } = [];
    }
}
