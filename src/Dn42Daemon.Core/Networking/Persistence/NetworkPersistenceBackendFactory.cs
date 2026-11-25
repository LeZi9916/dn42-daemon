using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Creates network persistence backends from a configured or command-line backend name.
/// </summary>
public static class NetworkPersistenceBackendFactory
{
    /// <summary>
    /// Creates the backend selected by <paramref name="backend"/>.
    /// </summary>
    /// <param name="backend">Configured backend name.</param>
    /// <param name="runner">Runner used by backends for validation commands.</param>
    /// <param name="ifupdownOptions">Optional ifupdown paths from <c>daemon.json</c>.</param>
    /// <param name="paths">Optional conventional paths, primarily for tests.</param>
    /// <returns>The selected backend.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="runner"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="backend"/> is not supported.</exception>
    public static INetworkPersistenceBackend Create(
        string backend,
        IProcessRunner runner,
        IfupdownOptions? ifupdownOptions = null,
        NetworkBackendPaths? paths = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        if (!NetworkBackendNames.TryParse(backend, out var kind))
        {
            throw new ArgumentException(
                $"Unsupported network backend '{backend}'. Supported backends: {NetworkBackendNames.FormatSupported()}.",
                nameof(backend));
        }

        paths ??= NetworkBackendPaths.Default;
        return kind switch
        {
            NetworkPersistenceBackendKind.Ifupdown => new IfupdownBackend(
                runner,
                ifupdownOptions ?? new IfupdownOptions
                {
                    InterfacesDirectory = paths.IfupdownInterfacesDirectory,
                    IfUpDownDirectory = paths.IfupdownIfUpDirectory,
                    InterfacesFile = paths.IfupdownInterfacesFile
                }),
            NetworkPersistenceBackendKind.SystemdNetworkd => new SystemdNetworkdBackend(
                runner,
                new SystemdNetworkdOptions
                {
                    NetworkDirectory = paths.SystemdNetworkDirectory,
                    FilePrefix = paths.SystemdFilePrefix,
                    Hook = CreateHookOptions(paths)
                }),
            NetworkPersistenceBackendKind.Netplan => new NetplanBackend(
                runner,
                new NetplanOptions
                {
                    NetplanDirectory = paths.NetplanDirectory,
                    FilePrefix = paths.NetplanFilePrefix,
                    Hook = CreateHookOptions(paths)
                }),
            NetworkPersistenceBackendKind.NetworkManager => new NetworkManagerBackend(
                runner,
                new NetworkManagerOptions
                {
                    ConnectionDirectory = paths.NetworkManagerConnectionDirectory,
                    FilePrefix = paths.NetworkManagerFilePrefix,
                    Hook = CreateHookOptions(paths)
                }),
            NetworkPersistenceBackendKind.RuntimeOnly => new RuntimeOnlyBackend(),
            _ => throw new ArgumentOutOfRangeException(nameof(backend), backend, "Unknown backend kind.")
        };
    }

    /// <summary>
    /// Creates hook options from the conventional paths.
    /// </summary>
    /// <param name="paths">Conventional paths.</param>
    /// <returns>The hook options.</returns>
    private static NetworkHookOptions CreateHookOptions(NetworkBackendPaths paths)
    {
        return new NetworkHookOptions
        {
            ScriptPath = paths.HookScriptPath,
            UnitPath = paths.HookUnitPath
        };
    }
}
