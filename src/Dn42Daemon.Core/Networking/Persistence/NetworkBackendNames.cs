namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Identifies a supported network persistence backend.
/// </summary>
public enum NetworkPersistenceBackendKind
{
    /// <summary>
    /// The Debian ifupdown backend that writes <c>interfaces.d</c> fragments.
    /// </summary>
    Ifupdown,

    /// <summary>
    /// The systemd-networkd backend that writes <c>.netdev</c> and <c>.network</c> files.
    /// </summary>
    SystemdNetworkd,

    /// <summary>
    /// The netplan backend that writes YAML fragments under <c>/etc/netplan</c>.
    /// </summary>
    Netplan,

    /// <summary>
    /// The NetworkManager backend that writes keyfile connection profiles.
    /// </summary>
    NetworkManager,

    /// <summary>
    /// A backend that writes nothing and relies on the daemon reconcile loop.
    /// </summary>
    RuntimeOnly
}

/// <summary>
/// Provides the canonical backend names and parses user supplied backend names.
/// </summary>
public static class NetworkBackendNames
{
    /// <summary>
    /// Canonical name of the ifupdown backend.
    /// </summary>
    public const string Ifupdown = "ifupdown";

    /// <summary>
    /// Canonical name of the systemd-networkd backend.
    /// </summary>
    public const string SystemdNetworkd = "systemd-networkd";

    /// <summary>
    /// Canonical name of the netplan backend.
    /// </summary>
    public const string Netplan = "netplan";

    /// <summary>
    /// Canonical name of the NetworkManager backend.
    /// </summary>
    public const string NetworkManager = "networkmanager";

    /// <summary>
    /// Canonical name of the runtime-only backend.
    /// </summary>
    public const string RuntimeOnly = "runtime-only";

    /// <summary>
    /// Gets every supported canonical backend name in documentation order.
    /// </summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Ifupdown,
        SystemdNetworkd,
        Netplan,
        NetworkManager,
        RuntimeOnly
    ];

    /// <summary>
    /// Parses a backend name without regard to case.
    /// </summary>
    /// <param name="value">The backend name to parse.</param>
    /// <param name="kind">The parsed backend kind when the name is supported.</param>
    /// <returns><see langword="true"/> when the name is supported; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(string? value, out NetworkPersistenceBackendKind kind)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            kind = default;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case Ifupdown:
                kind = NetworkPersistenceBackendKind.Ifupdown;
                return true;
            case SystemdNetworkd:
                kind = NetworkPersistenceBackendKind.SystemdNetworkd;
                return true;
            case Netplan:
                kind = NetworkPersistenceBackendKind.Netplan;
                return true;
            case NetworkManager:
                kind = NetworkPersistenceBackendKind.NetworkManager;
                return true;
            case RuntimeOnly:
                kind = NetworkPersistenceBackendKind.RuntimeOnly;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    /// <summary>
    /// Gets the canonical name for a backend kind.
    /// </summary>
    /// <param name="kind">The backend kind.</param>
    /// <returns>The canonical lowercase backend name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="kind"/> is not defined.</exception>
    public static string ToName(NetworkPersistenceBackendKind kind)
    {
        return kind switch
        {
            NetworkPersistenceBackendKind.Ifupdown => Ifupdown,
            NetworkPersistenceBackendKind.SystemdNetworkd => SystemdNetworkd,
            NetworkPersistenceBackendKind.Netplan => Netplan,
            NetworkPersistenceBackendKind.NetworkManager => NetworkManager,
            NetworkPersistenceBackendKind.RuntimeOnly => RuntimeOnly,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown network persistence backend kind.")
        };
    }

    /// <summary>
    /// Formats the supported backend names for error messages and help text.
    /// </summary>
    /// <returns>A comma separated list of canonical backend names.</returns>
    public static string FormatSupported()
    {
        return string.Join(", ", All);
    }
}
