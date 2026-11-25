using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Persists managed virtual interfaces through netplan YAML fragments rendered by
/// systemd-networkd.
/// </summary>
/// <remarks>
/// Each virtual interface receives a separate <c>90-dn42-&lt;name&gt;.yaml</c> fragment containing a
/// <c>dummy-devices</c> definition. Physical interfaces are not written as netplan definitions
/// because a later netplan file cannot safely augment an existing physical definition that uses
/// <c>match:</c>; their incremental settings are written to the shared physical persistence hook.
/// </remarks>
public sealed class NetplanBackend : FilePersistenceBackendBase
{
    /// <summary>
    /// Stores the backend options.
    /// </summary>
    private readonly NetplanOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetplanBackend"/> class.
    /// </summary>
    /// <param name="runner">Runner used for netplan and shell validation.</param>
    /// <param name="options">Optional backend options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="runner"/> is null.</exception>
    public NetplanBackend(IProcessRunner runner, NetplanOptions? options = null)
        : base(runner)
    {
        _options = options ?? new NetplanOptions();
    }

    /// <inheritdoc />
    public override string Name => NetworkBackendNames.Netplan;

    /// <summary>
    /// Gets the netplan configuration directory.
    /// </summary>
    public string NetplanDirectory => _options.NetplanDirectory;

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

            plan.AddFile(GetNetplanPath(iface.Name), BuildYaml(iface), PrivateConfigurationMode);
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
        var yamlFiles = new List<StagedPersistenceFile>();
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

            ValidateYaml(file.Path, file.Content);
            yamlFiles.Add(file);
        }

        if (_options.ValidateWithNetplan && yamlFiles.Count > 0)
        {
            await ValidateWithNetplanAsync(yamlFiles, context, warnings, cancellationToken).ConfigureAwait(false);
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
    /// Builds the netplan YAML fragment for a virtual interface.
    /// </summary>
    /// <param name="iface">The virtual interface.</param>
    /// <returns>The generated YAML content.</returns>
    private static string BuildYaml(InterfaceDesired iface)
    {
        var builder = new StringBuilder();
        builder.Append(NetworkPersistenceManagedHeader.Value).Append('\n');
        builder.Append("network:\n");
        builder.Append("  version: 2\n");
        builder.Append("  renderer: networkd\n");
        builder.Append("  dummy-devices:\n");
        builder.Append("    ").Append(iface.Name).Append(":\n");
        builder.Append("      dhcp4: false\n");
        builder.Append("      dhcp6: false\n");
        builder.Append("      optional: true\n");
        if (iface.Mtu is int mtu)
        {
            builder.Append("      mtu: ").Append(mtu.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        if (!iface.AutoStart || iface.DesiredState == DesiredPresence.Down)
        {
            builder.Append("      activation-mode: manual\n");
        }

        var addresses = GetOwnedAddresses(iface);
        if (addresses.Count > 0)
        {
            builder.Append("      addresses:\n");
            foreach (var address in addresses)
            {
                builder.Append("        - \"").Append(address).Append("\"\n");
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Adds managed files from the backend's own directory to the stale candidate list.
    /// </summary>
    /// <param name="plan">The plan receiving candidates.</param>
    private void AddStaleCandidates(BackendFilePlan plan)
    {
        if (!Directory.Exists(_options.NetplanDirectory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(
                     _options.NetplanDirectory,
                     _options.FilePrefix + "*.yaml",
                     SearchOption.TopDirectoryOnly))
        {
            if (!path.Contains(".tmp.", StringComparison.Ordinal))
            {
                plan.StaleCandidates.Add(path);
            }
        }
    }

    /// <summary>
    /// Gets the netplan fragment path for an interface.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <returns>The target path.</returns>
    private string GetNetplanPath(string name)
    {
        return Path.Combine(_options.NetplanDirectory, _options.FilePrefix + name + ".yaml");
    }

    /// <summary>
    /// Performs a structural validation of a generated YAML fragment.
    /// </summary>
    /// <param name="path">File path used in error messages.</param>
    /// <param name="content">File content.</param>
    /// <exception cref="NetworkPersistenceException">Thrown when the generated file is malformed.</exception>
    private static void ValidateYaml(string path, string content)
    {
        if (!content.StartsWith(NetworkPersistenceManagedHeader.Value, StringComparison.Ordinal))
        {
            throw new NetworkPersistenceException($"Generated netplan file '{path}' has no managed header.");
        }

        if (!content.Contains("network:\n", StringComparison.Ordinal) ||
            !content.Contains("  version: 2\n", StringComparison.Ordinal) ||
            !content.Contains("  renderer: networkd\n", StringComparison.Ordinal) ||
            !content.Contains("  dummy-devices:\n", StringComparison.Ordinal))
        {
            throw new NetworkPersistenceException($"Generated netplan file '{path}' is missing mandatory keys.");
        }
    }

    /// <summary>
    /// Validates the staged YAML together with the node's existing netplan files in a temporary
    /// root directory. The real <c>/etc/netplan</c> directory is never modified.
    /// </summary>
    /// <param name="yamlFiles">Staged YAML files.</param>
    /// <param name="context">The apply context.</param>
    /// <param name="warnings">Collects non-fatal warnings.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when validation finishes.</returns>
    /// <exception cref="NetworkPersistenceException">Thrown when netplan rejects the configuration.</exception>
    private async Task ValidateWithNetplanAsync(
        IReadOnlyList<StagedPersistenceFile> yamlFiles,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "dn42-netplan-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        var netplanDirectory = Path.Combine(root, "etc", "netplan");
        Directory.CreateDirectory(netplanDirectory);
        try
        {
            if (Directory.Exists(_options.NetplanDirectory))
            {
                foreach (var existing in Directory.EnumerateFiles(
                             _options.NetplanDirectory,
                             "*.yaml",
                             SearchOption.TopDirectoryOnly))
                {
                    var target = Path.Combine(netplanDirectory, Path.GetFileName(existing));
                    File.Copy(existing, target, overwrite: true);
                    if (OperatingSystem.IsLinux())
                    {
                        File.SetUnixFileMode(target, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }
                }
            }

            foreach (var file in yamlFiles)
            {
                var tempPath = Path.Combine(netplanDirectory, Path.GetFileName(file.Path));
                await File.WriteAllTextAsync(
                    tempPath,
                    file.Content,
                    new UTF8Encoding(false),
                    cancellationToken).ConfigureAwait(false);
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }
            }

            ProcessResult result;
            try
            {
                result = await Runner.RunAsync(
                    _options.NetplanBinary,
                    ["generate", "--root-dir", root],
                    context.CommandTimeout,
                    null,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Win32Exception)
            {
                warnings.Add(
                    $"'{_options.NetplanBinary}' is not available; skipped netplan validation of the generated fragments.");
                return;
            }

            if (result.ExitCode != 0)
            {
                throw new NetworkPersistenceException(
                    $"Generated netplan configuration failed 'netplan generate' validation: " +
                    ProcessOutput.Describe(result));
            }
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    /// <summary>
    /// Deletes a temporary directory without throwing.
    /// </summary>
    /// <param name="path">Directory path.</param>
    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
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
