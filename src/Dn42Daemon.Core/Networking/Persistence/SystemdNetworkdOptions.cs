namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Options for the systemd-networkd persistence backend.
/// </summary>
public sealed class SystemdNetworkdOptions
{
    /// <summary>
    /// Gets or initializes the systemd-networkd configuration directory.
    /// </summary>
    public string NetworkDirectory { get; init; } = "/etc/systemd/network";

    /// <summary>
    /// Gets or initializes the managed file prefix. It must sort before the generic
    /// <c>99-default.network</c> file so the generated configuration wins the match.
    /// </summary>
    public string FilePrefix { get; init; } = "10-dn42-";

    /// <summary>
    /// Gets or initializes the shared physical persistence hook options.
    /// </summary>
    public NetworkHookOptions Hook { get; init; } = new();
}
