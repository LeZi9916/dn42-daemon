using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using System.Text;

namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Persists managed virtual interfaces through systemd-networkd <c>.netdev</c> and
/// <c>.network</c> files.
/// </summary>
/// <remarks>
/// Virtual interfaces are created as dummy netdevs and receive their owned addresses and MTU
/// through the network file. Physical interfaces are deliberately not written as networkd
/// configuration because networkd applies only the first matching <c>.network</c> file and cannot
/// safely merge additional addresses into an arbitrary existing file; their incremental settings
/// are written to the shared physical persistence hook instead.
/// </remarks>
public sealed class SystemdNetworkdBackend : FilePersistenceBackendBase
{
    /// <summary>
    /// Stores the backend options.
    /// </summary>
    private readonly SystemdNetworkdOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="SystemdNetworkdBackend"/> class.
    /// </summary>
    /// <param name="runner">Runner used for optional shell validation.</param>
    /// <param name="options">Optional backend options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="runner"/> is null.</exception>
    public SystemdNetworkdBackend(IProcessRunner runner, SystemdNetworkdOptions? options = null)
        : base(runner)
    {
        _options = options ?? new SystemdNetworkdOptions();
    }

    /// <inheritdoc />
    public override string Name => NetworkBackendNames.SystemdNetworkd;

    /// <summary>
    /// Gets the systemd-networkd configuration directory.
    /// </summary>
    public string NetworkDirectory => _options.NetworkDirectory;

    /// <summary>
    /// Gets the generated physical persistence hook path.
    /// </summary>
    public string HookScriptPath => _options.Hook.ScriptPath;

    /// <inheritdoc />
    protected override Task<BackendFilePlan> BuildAsync(
        IReadOnlyList<InterfaceDesired> interfaces,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plan = new BackendFilePlan();
        var hookEntries = new List<NetworkHookEntry>();

        foreach (var iface in interfaces.OrderBy(static candidate => candidate.Name, StringComparer.Ordinal))
        {
            if (iface.Kind == InterfaceKind.Physical)
            {
                AddPhysicalHookEntry(iface, hookEntries);
                continue;
            }

            if (iface.DesiredState == DesiredPresence.Absent)
            {
                continue;
            }

            var netdevPath = GetNetdevPath(iface.Name);
            var networkPath = GetNetworkPath(iface.Name);
            plan.AddFile(netdevPath, BuildNetdev(iface), ConfigurationMode);
            plan.AddFile(
                networkPath,
                iface.AutoStart ? BuildNetwork(iface) : BuildManualNetwork(iface),
                ConfigurationMode);
        }

        if (hookEntries.Count > 0)
        {
            plan.AddFile(
                _options.Hook.ScriptPath,
                NetworkHookScript.Build(hookEntries),
                ScriptMode,
                isScript: true);
            if (_options.Hook.RequireUnit)
            {
                WarnMissingHookUnit(plan, _options.Hook.UnitPath);
            }
        }
        else
        {
            plan.StaleCandidates.Add(_options.Hook.ScriptPath);
        }

        AddStaleCandidates(plan);
        return Task.FromResult(plan);
    }

    /// <inheritdoc />
    protected override async Task ValidateAsync(
        BackendFilePlan plan,
        IReadOnlyList<StagedPersistenceFile> staged,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        foreach (var file in staged)
        {
            if (file.IsScript)
            {
                if (_options.Hook.ValidateScript)
                {
                    await TryValidateShellScriptAsync(
                        _options.Hook.ShellBinary,
                        file.TempPath,
                        context,
                        warnings,
                        cancellationToken).ConfigureAwait(false);
                }

                continue;
            }

            ValidateNetworkdFile(file.Path, file.Content);
        }
    }

    /// <summary>
    /// Adds a physical interface to the hook when it has an incremental setting to persist.
    /// </summary>
    /// <param name="iface">The physical interface.</param>
    /// <param name="entries">The hook entry collection.</param>
    private static void AddPhysicalHookEntry(InterfaceDesired iface, List<NetworkHookEntry> entries)
    {
        if (iface.DesiredState == DesiredPresence.Absent || !iface.AutoStart)
        {
            return;
        }

        var addresses = GetOwnedAddresses(iface);
        if (iface.Mtu is null && addresses.Count == 0 && iface.DesiredState != DesiredPresence.Down)
        {
            return;
        }

        entries.Add(new NetworkHookEntry
        {
            Name = iface.Name,
            Mtu = iface.Mtu,
            Addresses = addresses,
            DesiredState = iface.DesiredState,
            IncludeAddresses = true
        });
    }

    /// <summary>
    /// Builds the <c>.netdev</c> content for a virtual interface.
    /// </summary>
    /// <param name="iface">The virtual interface.</param>
    /// <returns>The generated file content.</returns>
    private static string BuildNetdev(InterfaceDesired iface)
    {
        var builder = new StringBuilder();
        builder.Append(NetworkPersistenceManagedHeader.Value).Append('\n');
        builder.Append("[NetDev]\n");
        builder.Append("Name=").Append(iface.Name).Append('\n');
        builder.Append("Kind=dummy\n");
        if (iface.Mtu is int mtu)
        {
            builder.Append("MTUBytes=").Append(mtu.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Builds the <c>.network</c> content for an automatically started virtual interface.
    /// </summary>
    /// <param name="iface">The virtual interface.</param>
    /// <returns>The generated file content.</returns>
    private static string BuildNetwork(InterfaceDesired iface)
    {
        var builder = new StringBuilder();
        builder.Append(NetworkPersistenceManagedHeader.Value).Append('\n');
        builder.Append("[Match]\n");
        builder.Append("Name=").Append(iface.Name).Append('\n');
        builder.Append('\n');
        builder.Append("[Link]\n");
        builder.Append("ActivationPolicy=")
            .Append(iface.DesiredState == DesiredPresence.Down ? "down" : "up")
            .Append('\n');
        builder.Append("RequiredForOnline=no\n");
        builder.Append('\n');
        builder.Append("[Network]\n");
        builder.Append("DHCP=no\n");
        builder.Append("ConfigureWithoutCarrier=yes\n");
        foreach (var address in GetOwnedAddresses(iface))
        {
            builder.Append("Address=").Append(address).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Builds a <c>.network</c> file for a virtual interface that is not automatically started.
    /// The link is configured but its administrative state is left to the daemon.
    /// </summary>
    /// <param name="iface">The virtual interface.</param>
    /// <returns>The generated file content.</returns>
    private static string BuildManualNetwork(InterfaceDesired iface)
    {
        var builder = new StringBuilder();
        builder.Append(NetworkPersistenceManagedHeader.Value).Append('\n');
        builder.Append("[Match]\n");
        builder.Append("Name=").Append(iface.Name).Append('\n');
        builder.Append('\n');
        builder.Append("[Link]\n");
        builder.Append("ActivationPolicy=manual\n");
        builder.Append("RequiredForOnline=no\n");
        builder.Append('\n');
        builder.Append("[Network]\n");
        builder.Append("DHCP=no\n");
        builder.Append("ConfigureWithoutCarrier=yes\n");
        foreach (var address in GetOwnedAddresses(iface))
        {
            builder.Append("Address=").Append(address).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Adds managed files from the backend's own directory to the stale candidate list.
    /// </summary>
    /// <param name="plan">The plan receiving candidates.</param>
    private void AddStaleCandidates(BackendFilePlan plan)
    {
        if (!Directory.Exists(_options.NetworkDirectory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(
                     _options.NetworkDirectory,
                     _options.FilePrefix + "*",
                     SearchOption.TopDirectoryOnly))
        {
            if (path.Contains(".tmp.", StringComparison.Ordinal))
            {
                continue;
            }

            if (path.EndsWith(".network", StringComparison.Ordinal) ||
                path.EndsWith(".netdev", StringComparison.Ordinal))
            {
                plan.StaleCandidates.Add(path);
            }
        }
    }

    /// <summary>
    /// Gets the <c>.netdev</c> path for an interface.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <returns>The target path.</returns>
    private string GetNetdevPath(string name)
    {
        return Path.Combine(_options.NetworkDirectory, _options.FilePrefix + name + ".netdev");
    }

    /// <summary>
    /// Gets the <c>.network</c> path for an interface.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <returns>The target path.</returns>
    private string GetNetworkPath(string name)
    {
        return Path.Combine(_options.NetworkDirectory, _options.FilePrefix + name + ".network");
    }

    /// <summary>
    /// Performs a structural validation of a generated networkd file.
    /// </summary>
    /// <param name="path">File path used in error messages.</param>
    /// <param name="content">File content.</param>
    /// <exception cref="NetworkPersistenceException">Thrown when the generated file is malformed.</exception>
    private static void ValidateNetworkdFile(string path, string content)
    {
        if (!content.StartsWith(NetworkPersistenceManagedHeader.Value, StringComparison.Ordinal))
        {
            throw new NetworkPersistenceException($"Generated networkd file '{path}' has no managed header.");
        }

        var name = Path.GetFileName(path);
        if (name.EndsWith(".netdev", StringComparison.Ordinal))
        {
            if (!content.Contains("[NetDev]", StringComparison.Ordinal) ||
                !content.Contains("\nName=", StringComparison.Ordinal) ||
                !content.Contains("\nKind=dummy", StringComparison.Ordinal))
            {
                throw new NetworkPersistenceException($"Generated netdev file '{path}' is missing mandatory keys.");
            }

            return;
        }

        if (!content.Contains("[Match]", StringComparison.Ordinal) ||
            !content.Contains("\nName=", StringComparison.Ordinal))
        {
            throw new NetworkPersistenceException($"Generated network file '{path}' is missing a Match section.");
        }

        if (!content.Contains("[Network]", StringComparison.Ordinal) ||
            !content.Contains("\nDHCP=no", StringComparison.Ordinal))
        {
            throw new NetworkPersistenceException($"Generated network file '{path}' is missing mandatory keys.");
        }
    }
}
