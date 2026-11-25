namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Defines the conventional file system locations used by the network persistence backends.
/// The daemon intentionally keeps these paths fixed so a backend selection does not require
/// additional configuration; the type is injectable so unit tests never touch real system paths.
/// </summary>
public sealed class NetworkBackendPaths
{
    /// <summary>
    /// Gets the default conventional paths for a Linux node.
    /// </summary>
    public static NetworkBackendPaths Default { get; } = new();

    /// <summary>
    /// Gets or initializes the ifupdown interfaces fragment directory.
    /// </summary>
    public string IfupdownInterfacesDirectory { get; init; } = "/etc/network/interfaces.d";

    /// <summary>
    /// Gets or initializes the ifupdown main interfaces file.
    /// </summary>
    public string IfupdownInterfacesFile { get; init; } = "/etc/network/interfaces";

    /// <summary>
    /// Gets or initializes the ifupdown if-up hook directory.
    /// </summary>
    public string IfupdownIfUpDirectory { get; init; } = "/etc/network/if-up.d";

    /// <summary>
    /// Gets or initializes the ifupdown extras hook file name.
    /// </summary>
    public string IfupdownExtrasFileName { get; init; } = "dn42-extras";

    /// <summary>
    /// Gets or initializes the ifupdown fragment file prefix.
    /// </summary>
    public string IfupdownFilePrefix { get; init; } = "dn42-";

    /// <summary>
    /// Gets or initializes the systemd-networkd configuration directory.
    /// </summary>
    public string SystemdNetworkDirectory { get; init; } = "/etc/systemd/network";

    /// <summary>
    /// Gets or initializes the systemd-networkd managed file prefix.
    /// </summary>
    public string SystemdFilePrefix { get; init; } = "10-dn42-";

    /// <summary>
    /// Gets or initializes the netplan configuration directory.
    /// </summary>
    public string NetplanDirectory { get; init; } = "/etc/netplan";

    /// <summary>
    /// Gets or initializes the netplan managed file prefix.
    /// </summary>
    public string NetplanFilePrefix { get; init; } = "90-dn42-";

    /// <summary>
    /// Gets or initializes the NetworkManager connection directory.
    /// </summary>
    public string NetworkManagerConnectionDirectory { get; init; } = "/etc/NetworkManager/system-connections";

    /// <summary>
    /// Gets or initializes the NetworkManager managed file prefix.
    /// </summary>
    public string NetworkManagerFilePrefix { get; init; } = "dn42-";

    /// <summary>
    /// Gets or initializes the NetworkManager dispatcher directory.
    /// </summary>
    public string NetworkManagerDispatcherDirectory { get; init; } = "/etc/NetworkManager/dispatcher.d";

    /// <summary>
    /// Gets or initializes the installed NetworkManager dispatcher script path.
    /// </summary>
    public string NetworkManagerDispatcherScriptPath { get; init; } =
        "/etc/NetworkManager/dispatcher.d/90-dn42-daemon";

    /// <summary>
    /// Gets or initializes the generated physical persistence hook script path.
    /// </summary>
    public string HookScriptPath { get; init; } = "/usr/local/lib/dn42-daemon/network-persist.sh";

    /// <summary>
    /// Gets or initializes the static systemd unit path that runs the physical persistence hook.
    /// </summary>
    public string HookUnitPath { get; init; } =
        "/etc/systemd/system/dn42-daemon-network-persist.service";
}
