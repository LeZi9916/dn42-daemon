namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Options for the netplan persistence backend.
/// </summary>
public sealed class NetplanOptions
{
    /// <summary>
    /// Gets or initializes the netplan configuration directory.
    /// </summary>
    public string NetplanDirectory { get; init; } = "/etc/netplan";

    /// <summary>
    /// Gets or initializes the managed netplan file prefix.
    /// </summary>
    public string FilePrefix { get; init; } = "90-dn42-";

    /// <summary>
    /// Gets or initializes the netplan executable.
    /// </summary>
    public string NetplanBinary { get; init; } = "netplan";

    /// <summary>
    /// Gets or initializes a value indicating whether generated files are validated with
    /// <c>netplan generate --root-dir</c>.
    /// </summary>
    public bool ValidateWithNetplan { get; init; } = true;

    /// <summary>
    /// Gets or initializes the shared physical persistence hook options.
    /// </summary>
    public NetworkHookOptions Hook { get; init; } = new();
}
