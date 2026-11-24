using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Networking
{
    public sealed class NetworkInterfaceSnapshot
    {
        public required string Name { get; init; }

        public InterfaceKind Kind { get; init; }

        public bool Existed { get; init; }

        public bool Up { get; init; }

        public int? Mtu { get; init; }

        public List<string> Addresses { get; init; } = [];
    }

    /// <summary>
    /// Snapshot of the interface state before an apply. It carries both the captured state and the
    /// explicit inverse commands, which is what commit-confirm rollback executes.
    /// </summary>
    public sealed class NetworkSnapshot
    {
        public int SchemaVersion { get; init; } = 1;

        public string? OperationId { get; init; }

        public DateTimeOffset CapturedAt { get; init; }

        public List<NetworkInterfaceSnapshot> Interfaces { get; init; } = [];

        public List<NetworkCommand> RollbackCommands { get; init; } = [];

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

        public bool HasRollbackWork => GetRollbackCommands().Count > 0;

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
