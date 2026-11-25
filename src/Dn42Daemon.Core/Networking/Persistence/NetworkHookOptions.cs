namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Options for the generated physical persistence hook shared by the native backends.
/// </summary>
public sealed class NetworkHookOptions
{
    /// <summary>
    /// Gets or initializes the generated hook script path.
    /// </summary>
    public string ScriptPath { get; init; } = "/usr/local/lib/dn42-daemon/network-persist.sh";

    /// <summary>
    /// Gets or initializes the static systemd unit path that invokes the hook at boot.
    /// </summary>
    public string UnitPath { get; init; } = "/etc/systemd/system/dn42-daemon-network-persist.service";

    /// <summary>
    /// Gets or initializes the shell used to validate and execute the script.
    /// </summary>
    public string ShellBinary { get; init; } = "sh";

    /// <summary>
    /// Gets or initializes a value indicating whether the generated script is validated with
    /// <c>sh -n</c> before it is moved into place.
    /// </summary>
    public bool ValidateScript { get; init; } = true;

    /// <summary>
    /// Gets or initializes a value indicating whether a missing static unit should be reported
    /// as a boot-time fallback.
    /// </summary>
    public bool RequireUnit { get; init; } = true;
}
