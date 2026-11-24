using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>
    /// Applies one kind of tunnel interface. Implementations are idempotent: applying the same desired
    /// state twice produces the same live state. Secrets are only ever passed through temporary files,
    /// never through process arguments.
    /// </summary>
    public interface ITunnelProvider
    {
        TunnelKind Kind { get; }

        /// <summary>Reads live state, or returns <see langword="null"/> when the interface does not exist.</summary>
        Task<TunnelLiveState?> ReadAsync(string name, CancellationToken cancellationToken = default);

        Task<TunnelApplyResult> ApplyAsync(TunnelDesired desired, CancellationToken cancellationToken = default);

        Task DeleteAsync(string name, CancellationToken cancellationToken = default);
    }
}
