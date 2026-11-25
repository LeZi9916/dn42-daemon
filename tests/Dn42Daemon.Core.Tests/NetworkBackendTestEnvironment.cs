using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Provides temporary paths and interface builders for the native persistence backend tests.
/// </summary>
public sealed class NetworkBackendTestEnvironment : IDisposable
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetworkBackendTestEnvironment"/> class.
    /// </summary>
    public NetworkBackendTestEnvironment()
    {
        Root = Path.Combine(
            Path.GetTempPath(),
            "dn42-network-backend-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Paths = new NetworkBackendPaths
        {
            IfupdownInterfacesDirectory = Path.Combine(Root, "interfaces.d"),
            IfupdownInterfacesFile = Path.Combine(Root, "interfaces"),
            IfupdownIfUpDirectory = Path.Combine(Root, "if-up.d"),
            SystemdNetworkDirectory = Path.Combine(Root, "systemd-network"),
            NetplanDirectory = Path.Combine(Root, "netplan"),
            NetworkManagerConnectionDirectory = Path.Combine(Root, "system-connections"),
            NetworkManagerDispatcherDirectory = Path.Combine(Root, "dispatcher.d"),
            NetworkManagerDispatcherScriptPath = Path.Combine(Root, "dispatcher.d", "90-dn42-daemon"),
            HookScriptPath = Path.Combine(Root, "hooks", "network-persist.sh"),
            HookUnitPath = Path.Combine(Root, "systemd", "dn42-daemon-network-persist.service")
        };
    }

    /// <summary>
    /// Gets the temporary root directory.
    /// </summary>
    public string Root { get; }

    /// <summary>
    /// Gets the conventional paths rooted in the temporary directory.
    /// </summary>
    public NetworkBackendPaths Paths { get; }

    /// <summary>
    /// Gets the systemd-networkd options.
    /// </summary>
    public SystemdNetworkdOptions SystemdOptions => new()
    {
        NetworkDirectory = Paths.SystemdNetworkDirectory,
        FilePrefix = Paths.SystemdFilePrefix,
        Hook = HookOptions
    };

    /// <summary>
    /// Gets the netplan options.
    /// </summary>
    public NetplanOptions NetplanOptions => new()
    {
        NetplanDirectory = Paths.NetplanDirectory,
        FilePrefix = Paths.NetplanFilePrefix,
        Hook = HookOptions
    };

    /// <summary>
    /// Gets the NetworkManager options.
    /// </summary>
    public NetworkManagerOptions NetworkManagerOptions => new()
    {
        ConnectionDirectory = Paths.NetworkManagerConnectionDirectory,
        FilePrefix = Paths.NetworkManagerFilePrefix,
        Hook = HookOptions
    };

    /// <summary>
    /// Gets the shared hook options.
    /// </summary>
    public NetworkHookOptions HookOptions => new()
    {
        ScriptPath = Paths.HookScriptPath,
        UnitPath = Paths.HookUnitPath,
        RequireUnit = false
    };

    /// <summary>
    /// Creates a desired dummy interface.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <param name="mtu">Optional MTU.</param>
    /// <param name="addresses">Owned addresses.</param>
    /// <returns>The desired interface.</returns>
    public static InterfaceDesired Dummy(string name, int? mtu, params string[] addresses)
    {
        return new InterfaceDesired
        {
            Id = name,
            Name = name,
            Kind = InterfaceKind.Dummy,
            DesiredState = DesiredPresence.Up,
            AutoStart = true,
            Mtu = mtu,
            Addresses = [.. addresses.Select(static cidr => new InterfaceAddress { Cidr = cidr })]
        };
    }

    /// <summary>
    /// Creates a desired physical interface.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <param name="mtu">Optional MTU.</param>
    /// <param name="addresses">Owned addresses.</param>
    /// <returns>The desired interface.</returns>
    public static InterfaceDesired Physical(string name, int? mtu, params string[] addresses)
    {
        return new InterfaceDesired
        {
            Id = name,
            Name = name,
            Kind = InterfaceKind.Physical,
            DesiredState = DesiredPresence.Up,
            AutoStart = true,
            Mtu = mtu,
            Addresses = [.. addresses.Select(static cidr => new InterfaceAddress { Cidr = cidr })]
        };
    }

    /// <summary>
    /// Normalizes line endings for content comparisons.
    /// </summary>
    /// <param name="value">Content to normalize.</param>
    /// <returns>LF-normalized content.</returns>
    public static string Normalize(string value)
    {
        return value.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    /// <summary>
    /// Releases the temporary directory.
    /// </summary>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
