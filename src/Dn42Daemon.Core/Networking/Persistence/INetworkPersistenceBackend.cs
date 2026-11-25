using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Networking.Persistence
{
    /// <summary>
    /// Persists the desired interface configuration so that it survives a reboot even when the
    /// daemon is not running.
    /// </summary>
    public interface INetworkPersistenceBackend
    {
        /// <summary>
        /// Stable backend identifier, for example <c>ifupdown</c> or <c>runtime-only</c>.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Applies the configuration.
        /// </summary>
        /// <param name="interfaces">The interfaces.</param>
        /// <param name="context">The context.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        Task<PersistenceApplyResult> ApplyAsync(
            IReadOnlyList<InterfaceDesired> interfaces,
            PersistenceApplyContext context,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Rolls back the type.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        Task<PersistenceRollbackResult> RollbackAsync(
            PersistenceSnapshot snapshot,
            CancellationToken cancellationToken = default);
    }
}
