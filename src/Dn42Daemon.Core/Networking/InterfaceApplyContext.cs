namespace Dn42Daemon.Core.Networking;

/// <summary>
/// Options that control a single interface read or apply operation.
/// </summary>
public sealed class InterfaceApplyContext
{
    /// <summary>
    /// Gets the default.
    /// </summary>
    public static InterfaceApplyContext Default { get; } = new();

    /// <summary>
    /// When true, the planned <c>ip</c> commands are recorded but not executed.
    /// </summary>
    public bool DryRun { get; init; }

    /// <summary>Gets the callback that records inverse commands before a live command can run.</summary>
    public Action<IReadOnlyList<NetworkCommand>>? BeforeCommand { get; init; }

    /// <summary>
    /// Gets or initializes the command timeout.
    /// </summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Gets or initializes the ip executable path.
    /// </summary>
    public string IpExecutablePath { get; init; } = "ip";

    /// <summary>
    /// Addresses that a previous generation added and therefore still owns. Only these
    /// addresses are ever removed from physical interfaces.
    /// </summary>
    public IReadOnlyList<string> PreviouslyManagedAddresses { get; init; } = [];

    /// <summary>
    /// Gets or initializes the actor.
    /// </summary>
    public string? Actor { get; init; }
}
