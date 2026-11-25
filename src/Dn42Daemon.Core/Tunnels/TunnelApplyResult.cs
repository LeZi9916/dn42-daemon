using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>
    /// Defines the tunnel apply outcome values.
    /// </summary>
    public enum TunnelApplyOutcome
    {
        /// <summary>
        /// Represents the created value.
        /// </summary>
        Created,
        /// <summary>
        /// Represents the updated value.
        /// </summary>
        Updated,
        /// <summary>
        /// Represents the recreated value.
        /// </summary>
        Recreated,
        /// <summary>
        /// Represents the deleted value.
        /// </summary>
        Deleted,
        /// <summary>
        /// Represents the unchanged value.
        /// </summary>
        Unchanged
    }

    /// <summary>Outcome of applying one tunnel.</summary>
    public sealed class TunnelApplyResult
    {
        /// <summary>
        /// Gets or initializes the name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the kind.
        /// </summary>
        public TunnelKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the outcome.
        /// </summary>
        public TunnelApplyOutcome Outcome { get; init; }

        /// <summary>
        /// Gets the recreated.
        /// </summary>
        public bool Recreated => Outcome == TunnelApplyOutcome.Recreated;

        /// <summary>
        /// Gets or initializes the applied at.
        /// </summary>
        public DateTimeOffset AppliedAt { get; init; }

        /// <summary>
        /// Gets or initializes the addresses.
        /// </summary>
        public IReadOnlyList<string> Addresses { get; init; } = [];
    }
}
