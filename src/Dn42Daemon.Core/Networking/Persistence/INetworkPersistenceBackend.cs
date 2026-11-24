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

        Task<PersistenceApplyResult> ApplyAsync(
            IReadOnlyList<InterfaceDesired> interfaces,
            PersistenceApplyContext context,
            CancellationToken cancellationToken = default);

        Task<PersistenceRollbackResult> RollbackAsync(
            PersistenceSnapshot snapshot,
            CancellationToken cancellationToken = default);
    }
}
