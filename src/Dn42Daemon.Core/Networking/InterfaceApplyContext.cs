namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Options that control a single interface read or apply operation.
    /// </summary>
    public sealed class InterfaceApplyContext
    {
        public static InterfaceApplyContext Default { get; } = new();

        /// <summary>
        /// When true, the planned <c>ip</c> commands are recorded but not executed.
        /// </summary>
        public bool DryRun { get; init; }

        public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(15);

        public string IpExecutablePath { get; init; } = "ip";

        /// <summary>
        /// Addresses that a previous generation added and therefore still owns. Only these
        /// addresses are ever removed from physical interfaces.
        /// </summary>
        public IReadOnlyList<string> PreviouslyManagedAddresses { get; init; } = [];

        public string? Actor { get; init; }
    }
}
