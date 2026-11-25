using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Networking.Persistence
{
    /// <summary>
    /// Persistence backend that writes nothing; the running daemon reconcile loop is the only
    /// source of truth and configuration is lost across reboots.
    /// </summary>
    public sealed class RuntimeOnlyBackend : INetworkPersistenceBackend
    {
        /// <summary>
        /// Gets the name.
        /// </summary>
        public string Name => "runtime-only";

        /// <summary>
        /// Applies the configuration.
        /// </summary>
        /// <param name="interfaces">The interfaces.</param>
        /// <param name="context">The context.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public Task<PersistenceApplyResult> ApplyAsync(
            IReadOnlyList<InterfaceDesired> interfaces,
            PersistenceApplyContext context,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(interfaces);
            ArgumentNullException.ThrowIfNull(context);

            return Task.FromResult(new PersistenceApplyResult
            {
                Backend = Name,
                Changed = false,
                FallbackRequired = false,
                InterfacesDirectorySourced = false,
                Warnings = ["Persistence is disabled (runtime-only backend); interface state is not restored after a reboot."],
                Snapshot = new PersistenceSnapshot { Backend = Name }
            });
        }

        /// <summary>
        /// Rolls back the runtime only backend.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public Task<PersistenceRollbackResult> RollbackAsync(
            PersistenceSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return Task.FromResult(new PersistenceRollbackResult());
        }
    }
}
