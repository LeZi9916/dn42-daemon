using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Describes everything an <see cref="InterfaceManager"/> apply changed, together with the
    /// commands needed to undo it.
    /// </summary>
    public sealed class InterfaceChangeSet
    {
        public required string InterfaceName { get; init; }

        public bool Changed { get; init; }

        public bool LinkCreated { get; init; }

        public bool LinkDeleted { get; init; }

        public bool? LinkWasUp { get; init; }

        public bool? LinkIsUp { get; init; }

        public int? MtuBefore { get; init; }

        public int? MtuAfter { get; init; }

        public List<string> AddressesAdded { get; init; } = [];

        public List<string> AddressesRemoved { get; init; } = [];

        /// <summary>
        /// Forward commands in execution order (planned order when the context was a dry run).
        /// </summary>
        public List<NetworkCommand> Commands { get; init; } = [];

        /// <summary>
        /// Commands that restore the previous live state, already ordered for execution.
        /// </summary>
        public List<NetworkCommand> InverseCommands { get; init; } = [];
    }

    public sealed class InterfaceApplyResult
    {
        public required string InterfaceName { get; init; }

        /// <summary>
        /// State observed before the apply (the value passed in or read through <c>ip</c>).
        /// </summary>
        public required NetworkInterfaceState PreviousState { get; init; }

        /// <summary>
        /// Predicted state after the apply. For a dry run the state is computed, not observed.
        /// </summary>
        public required NetworkInterfaceState State { get; init; }

        public required InterfaceChangeSet Changes { get; init; }

        public List<string> Warnings { get; init; } = [];

        public bool Changed => Changes.Changed;
    }
}
