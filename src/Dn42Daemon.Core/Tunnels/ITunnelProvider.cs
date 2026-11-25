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
        /// <summary>
        /// Gets the tunnel kind handled by this provider.
        /// </summary>
        TunnelKind Kind { get; }

        /// <summary>Reads live state, or returns <see langword="null"/> when the interface does not exist.</summary>
        Task<TunnelLiveState?> ReadAsync(string name, CancellationToken cancellationToken = default);

        /// <summary>
        /// Applies the configuration.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        Task<TunnelApplyResult> ApplyAsync(TunnelDesired desired, CancellationToken cancellationToken = default);

        /// <summary>
        /// Deletes the type.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        Task DeleteAsync(string name, CancellationToken cancellationToken = default);
    }
}
