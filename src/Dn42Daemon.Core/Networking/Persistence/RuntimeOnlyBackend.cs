using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Networking.Persistence
{
    /// <summary>
    /// Persistence backend that writes nothing; the running daemon reconcile loop is the only
    /// source of truth and configuration is lost across reboots.
    /// </summary>
    public sealed class RuntimeOnlyBackend : INetworkPersistenceBackend
    {
        public string Name => "runtime-only";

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

        public Task<PersistenceRollbackResult> RollbackAsync(
            PersistenceSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return Task.FromResult(new PersistenceRollbackResult());
        }
    }
}
