using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Represents the Network interface snapshot.
    /// </summary>
    public sealed class NetworkInterfaceSnapshot
    {
        /// <summary>
        /// Gets or initializes the name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the kind.
        /// </summary>
        public InterfaceKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the existed.
        /// </summary>
        public bool Existed { get; init; }

        /// <summary>
        /// Gets or initializes the up.
        /// </summary>
        public bool Up { get; init; }

        /// <summary>
        /// Gets or initializes the mtu.
        /// </summary>
        public int? Mtu { get; init; }

        /// <summary>
        /// Gets or initializes the addresses.
        /// </summary>
        public List<string> Addresses { get; init; } = [];
    }

    /// <summary>
    /// Snapshot of the interface state before an apply. It carries both the captured state and the
    /// explicit inverse commands, which is what commit-confirm rollback executes.
    /// </summary>
    public sealed class NetworkSnapshot
    {
        /// <summary>
        /// Gets or initializes the schema version.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the operation id.
        /// </summary>
        public string? OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the captured at.
        /// </summary>
        public DateTimeOffset CapturedAt { get; init; }

        /// <summary>
        /// Gets or initializes the interfaces.
        /// </summary>
        public List<NetworkInterfaceSnapshot> Interfaces { get; init; } = [];

        /// <summary>
        /// Gets or initializes the rollback commands.
        /// </summary>
        public List<NetworkCommand> RollbackCommands { get; init; } = [];

        /// <summary>
        /// Performs the from change sets operation.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="capturedAt">The captured at.</param>
        /// <param name="results">The results.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static NetworkSnapshot FromChangeSets(
            string operationId,
            DateTimeOffset capturedAt,
            IReadOnlyList<InterfaceApplyResult> results)
        {
            ArgumentNullException.ThrowIfNull(operationId);
            ArgumentNullException.ThrowIfNull(results);

            var interfaces = new List<NetworkInterfaceSnapshot>();
            var commands = new List<NetworkCommand>();
            for (var index = results.Count - 1; index >= 0; index--)
            {
                var result = results[index];
                var previous = result.PreviousState;
                interfaces.Add(new NetworkInterfaceSnapshot
                {
                    Name = previous.Name,
                    Kind = previous.Kind,
                    Existed = previous.Exists,
                    Up = previous.Up,
                    Mtu = previous.Mtu,
                    Addresses = [.. previous.Addresses]
                });

                commands.AddRange(result.Changes.InverseCommands);
            }

            return new NetworkSnapshot
            {
                OperationId = operationId,
                CapturedAt = capturedAt,
                Interfaces = interfaces,
                RollbackCommands = commands
            };
        }

        /// <summary>
        /// Commands that restore the captured state, in execution order.
        /// </summary>
        public IReadOnlyList<NetworkCommand> GetRollbackCommands()
        {
            if (RollbackCommands.Count > 0)
            {
                return RollbackCommands;
            }

            return BuildRestoreCommands();
        }

        /// <summary>
        /// Gets the rollback commands.
        /// </summary>
        public bool HasRollbackWork => GetRollbackCommands().Count > 0;

        /// <summary>
        /// Builds the restore commands.
        /// </summary>
        /// <returns>The resulting collection.</returns>
        private List<NetworkCommand> BuildRestoreCommands()
        {
            var commands = new List<NetworkCommand>();
            for (var index = Interfaces.Count - 1; index >= 0; index--)
            {
                var iface = Interfaces[index];
                if (!iface.Existed)
                {
                    if (iface.Kind != InterfaceKind.Physical)
                    {
                        commands.Add(NetworkCommand.Ip(
                            IpCommandBuilder.DeleteLink(iface.Name),
                            $"remove interface {iface.Name}",
                            bestEffort: true));
                    }

                    continue;
                }

                if (iface.Kind != InterfaceKind.Physical)
                {
                    commands.Add(NetworkCommand.Ip(
                        IpCommandBuilder.AddDummyLink(iface.Name),
                        $"recreate interface {iface.Name}",
                        bestEffort: true));
                }

                if (iface.Mtu is int mtu)
                {
                    commands.Add(NetworkCommand.Ip(
                        IpCommandBuilder.SetMtu(iface.Name, mtu),
                        $"restore mtu of {iface.Name}",
                        bestEffort: true));
                }

                foreach (var address in iface.Addresses)
                {
                    if (CidrValues.TryParse(address, out var parsed, out _) && CidrValues.IsLinkLocal(parsed))
                    {
                        continue;
                    }

                    commands.Add(NetworkCommand.Ip(
                        IpCommandBuilder.ReplaceAddress(iface.Name, address),
                        $"restore address {address} on {iface.Name}",
                        bestEffort: true));
                }

                commands.Add(NetworkCommand.Ip(
                    IpCommandBuilder.SetLinkState(iface.Name, iface.Up),
                    $"restore link state of {iface.Name}",
                    bestEffort: true));
            }

            return commands;
        }
    }
}
