using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Describes everything an <see cref="InterfaceManager"/> apply changed, together with the
    /// commands needed to undo it.
    /// </summary>
    public sealed class InterfaceChangeSet
    {
        /// <summary>
        /// Gets or initializes the interface name.
        /// </summary>
        public required string InterfaceName { get; init; }

        /// <summary>
        /// Gets or initializes the changed.
        /// </summary>
        public bool Changed { get; init; }

        /// <summary>
        /// Gets or initializes the link created.
        /// </summary>
        public bool LinkCreated { get; init; }

        /// <summary>
        /// Gets or initializes the link deleted.
        /// </summary>
        public bool LinkDeleted { get; init; }

        /// <summary>
        /// Gets or initializes the link was up.
        /// </summary>
        public bool? LinkWasUp { get; init; }

        /// <summary>
        /// Gets or initializes the link is up.
        /// </summary>
        public bool? LinkIsUp { get; init; }

        /// <summary>
        /// Gets or initializes the mtu before.
        /// </summary>
        public int? MtuBefore { get; init; }

        /// <summary>
        /// Gets or initializes the mtu after.
        /// </summary>
        public int? MtuAfter { get; init; }

        /// <summary>
        /// Gets or initializes the addresses added.
        /// </summary>
        public List<string> AddressesAdded { get; init; } = [];

        /// <summary>
        /// Gets or initializes the addresses removed.
        /// </summary>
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

    /// <summary>
    /// Represents the Interface apply result.
    /// </summary>
    public sealed class InterfaceApplyResult
    {
        /// <summary>
        /// Gets or initializes the interface name.
        /// </summary>
        public required string InterfaceName { get; init; }

        /// <summary>
        /// State observed before the apply (the value passed in or read through <c>ip</c>).
        /// </summary>
        public required NetworkInterfaceState PreviousState { get; init; }

        /// <summary>
        /// Predicted state after the apply. For a dry run the state is computed, not observed.
        /// </summary>
        public required NetworkInterfaceState State { get; init; }

        /// <summary>
        /// Gets or initializes the changes.
        /// </summary>
        public required InterfaceChangeSet Changes { get; init; }

        /// <summary>
        /// Gets or initializes the warnings.
        /// </summary>
        public List<string> Warnings { get; init; } = [];

        /// <summary>
        /// Gets the changed.
        /// </summary>
        public bool Changed => Changes.Changed;
    }
}
