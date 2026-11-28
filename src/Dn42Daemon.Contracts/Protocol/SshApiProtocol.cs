namespace Dn42Daemon.Contracts.Protocol;

/// <summary>
/// Defines the management protocol carried by the authenticated SSH channel.
/// </summary>
public static class SshApiProtocol
{
    /// <summary>Gets the supported management API version.</summary>
    public const int Version = 2;

    /// <summary>Gets the fixed command requested from the node's SSH server.</summary>
    public const string RemoteCommand = "dn42-api-v2";

    /// <summary>Gets the header carrying the daemon-generated request identifier.</summary>
    public const string RequestIdHeader = "X-Dn42-Request-Id";

    /// <summary>Gets the opt-in header accepting additional BIRD response fields.</summary>
    public const string BirdDetailsHeader = "X-Dn42-Bird-Details";

    /// <summary>Opts in to detailed interface and tunnel inventory fields.</summary>
    public const string NetworkDetailsHeader = "X-Dn42-Network-Details";

    /// <summary>Opts in to receiving WireGuard firewall marks in the detailed inventory.</summary>
    public const string NetworkWireGuardDetailsHeader = "X-Dn42-Network-WireGuard-Details";

    /// <summary>Gets the maximum encoded response size supported by the desktop client.</summary>
    public const int MaxResponseBytes = 16 * 1024 * 1024;
}
