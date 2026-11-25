namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Options for the NetworkManager persistence backend.
/// </summary>
public sealed class NetworkManagerOptions
{
    /// <summary>
    /// Gets or initializes the NetworkManager keyfile connection directory.
    /// </summary>
    public string ConnectionDirectory { get; init; } = "/etc/NetworkManager/system-connections";

    /// <summary>
    /// Gets or initializes the managed keyfile prefix.
    /// </summary>
    public string FilePrefix { get; init; } = "dn42-";

    /// <summary>
    /// Gets or initializes the NetworkManager command line client.
    /// </summary>
    public string NmcliBinary { get; init; } = "nmcli";

    /// <summary>
    /// Gets or initializes a value indicating whether profiles are reloaded after a successful
    /// write. Reloading only loads profiles and does not activate a connection.
    /// </summary>
    public bool ReloadWithNmcli { get; init; } = true;

    /// <summary>
    /// Gets or initializes the shared physical persistence hook options.
    /// </summary>
    public NetworkHookOptions Hook { get; init; } = new();
}
