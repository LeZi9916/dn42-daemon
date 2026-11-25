using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using System.ComponentModel;
using System.Globalization;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Persists managed virtual interfaces through NetworkManager keyfile connection profiles.
/// </summary>
/// <remarks>
/// Each virtual interface is stored as a <c>dn42-&lt;name&gt;.nmconnection</c> keyfile with a stable
/// deterministic UUID and a 0600 mode, which NetworkManager requires for keyfiles. Physical
/// interfaces are not written as profiles because a profile would replace the node's existing
/// connection; their incremental settings are written to the shared physical persistence hook.
/// </remarks>
public sealed class NetworkManagerBackend : FilePersistenceBackendBase
{
    /// <summary>
    /// Stores the backend options.
    /// </summary>
    private readonly NetworkManagerOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="NetworkManagerBackend"/> class.
    /// </summary>
    /// <param name="runner">Runner used for optional shell validation and profile reload.</param>
    /// <param name="options">Optional backend options.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="runner"/> is null.</exception>
    public NetworkManagerBackend(IProcessRunner runner, NetworkManagerOptions? options = null)
        : base(runner)
    {
        _options = options ?? new NetworkManagerOptions();
    }

    /// <inheritdoc />
    public override string Name => NetworkBackendNames.NetworkManager;

    /// <summary>
    /// Gets the NetworkManager connection directory.
    /// </summary>
    public string ConnectionDirectory => _options.ConnectionDirectory;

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
        if (!context.DryRun)
        {
            EnsureConnectionDirectory();
        }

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

            plan.AddFile(
                GetKeyfilePath(iface.Name),
                BuildKeyfile(iface),
                PrivateConfigurationMode);
            AddVirtualHookEntry(iface, hookEntries);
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

            ValidateKeyfile(file.Path, file.Content);
        }
    }

    /// <inheritdoc />
    protected override async Task PostCommitAsync(
        BackendFilePlan plan,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        if (!_options.ReloadWithNmcli)
        {
            return;
        }

        ProcessResult result;
        try
        {
            result = await Runner.RunAsync(
                _options.NmcliBinary,
                ["connection", "reload"],
                context.CommandTimeout,
                null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception)
        {
            warnings.Add(
                $"'{_options.NmcliBinary}' is not available; NetworkManager will load the generated profiles on its next start.");
            return;
        }

        if (result.ExitCode != 0)
        {
            warnings.Add(
                $"'{_options.NmcliBinary} connection reload' failed with exit code " +
                $"{result.ExitCode.ToString(CultureInfo.InvariantCulture)}: {ProcessOutput.Describe(result)}");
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
    /// Adds a virtual interface to the hook when NetworkManager's keyfile cannot express the
    /// desired MTU or down state.
    /// </summary>
    /// <param name="iface">The virtual interface.</param>
    /// <param name="entries">The hook entry collection.</param>
    private static void AddVirtualHookEntry(InterfaceDesired iface, List<NetworkHookEntry> entries)
    {
        if (!iface.AutoStart || (iface.Mtu is null && iface.DesiredState != DesiredPresence.Down))
        {
            return;
        }

        entries.Add(new NetworkHookEntry
        {
            Name = iface.Name,
            Mtu = iface.Mtu,
            Addresses = [],
            DesiredState = iface.DesiredState,
            IncludeAddresses = false
        });
    }

    /// <summary>
    /// Builds a NetworkManager keyfile for a virtual interface.
    /// </summary>
    /// <param name="iface">The virtual interface.</param>
    /// <returns>The generated keyfile content.</returns>
    private static string BuildKeyfile(InterfaceDesired iface)
    {
        var ipv4 = new List<string>();
        var ipv6 = new List<string>();
        foreach (var address in GetOwnedAddresses(iface))
        {
            if (!CidrValues.TryParse(address, out var parsed, out _))
            {
                continue;
            }

            if (parsed.AddressFamily == AddressFamily.InterNetwork)
            {
                ipv4.Add(address);
            }
            else
            {
                ipv6.Add(address);
            }
        }

        var builder = new StringBuilder();
        builder.Append(NetworkPersistenceManagedHeader.Value).Append('\n');
        builder.Append("[connection]\n");
        builder.Append("id=").Append(GetConnectionId(iface.Name)).Append('\n');
        builder.Append("uuid=").Append(CreateDeterministicUuid(iface.Name)).Append('\n');
        builder.Append("type=dummy\n");
        builder.Append("interface-name=").Append(iface.Name).Append('\n');
        builder.Append("autoconnect=").Append(iface.AutoStart ? "true" : "false").Append('\n');
        builder.Append('\n');
        builder.Append("[dummy]\n");
        builder.Append('\n');
        AppendIpSection(builder, "ipv4", ipv4);
        builder.Append('\n');
        AppendIpSection(builder, "ipv6", ipv6);
        return builder.ToString();
    }

    /// <summary>
    /// Appends one address-family section.
    /// </summary>
    /// <param name="builder">Target builder.</param>
    /// <param name="section">Section name.</param>
    /// <param name="addresses">Normalized addresses for the family.</param>
    private static void AppendIpSection(StringBuilder builder, string section, List<string> addresses)
    {
        builder.Append('[').Append(section).Append("]\n");
        builder.Append("method=").Append(addresses.Count > 0 ? "manual" : "disabled").Append('\n');
        for (var index = 0; index < addresses.Count; index++)
        {
            builder.Append("address")
                .Append((index + 1).ToString(CultureInfo.InvariantCulture))
                .Append('=')
                .Append(addresses[index])
                .Append('\n');
        }
    }

    /// <summary>
    /// Gets the connection profile identifier for an interface.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <returns>The connection identifier.</returns>
    private static string GetConnectionId(string name)
    {
        return "dn42-" + name;
    }

    /// <summary>
    /// Creates a stable RFC 4122 version 4 UUID from the interface name.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <returns>The deterministic UUID string.</returns>
    private static string CreateDeterministicUuid(string name)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("dn42-daemon:networkmanager:" + name));
        var bytes = hash[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes).ToString("D");
    }

    /// <summary>
    /// Adds managed files from the backend's own directory to the stale candidate list.
    /// </summary>
    /// <param name="plan">The plan receiving candidates.</param>
    private void AddStaleCandidates(BackendFilePlan plan)
    {
        if (!Directory.Exists(_options.ConnectionDirectory))
        {
            return;
        }

        foreach (var path in Directory.EnumerateFiles(
                     _options.ConnectionDirectory,
                     _options.FilePrefix + "*.nmconnection",
                     SearchOption.TopDirectoryOnly))
        {
            if (!path.Contains(".tmp.", StringComparison.Ordinal))
            {
                plan.StaleCandidates.Add(path);
            }
        }
    }

    /// <summary>
    /// Gets the keyfile path for an interface.
    /// </summary>
    /// <param name="name">Interface name.</param>
    /// <returns>The target path.</returns>
    private string GetKeyfilePath(string name)
    {
        return Path.Combine(_options.ConnectionDirectory, _options.FilePrefix + name + ".nmconnection");
    }

    /// <summary>
    /// Ensures the NetworkManager connection directory exists with owner-only permissions.
    /// </summary>
    private void EnsureConnectionDirectory()
    {
        if (Directory.Exists(_options.ConnectionDirectory))
        {
            return;
        }

        Directory.CreateDirectory(_options.ConnectionDirectory);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                _options.ConnectionDirectory,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>
    /// Performs a structural validation of a generated keyfile.
    /// </summary>
    /// <param name="path">File path used in error messages.</param>
    /// <param name="content">File content.</param>
    /// <exception cref="NetworkPersistenceException">Thrown when the generated keyfile is malformed.</exception>
    private static void ValidateKeyfile(string path, string content)
    {
        if (!content.StartsWith(NetworkPersistenceManagedHeader.Value, StringComparison.Ordinal))
        {
            throw new NetworkPersistenceException($"Generated NetworkManager keyfile '{path}' has no managed header.");
        }

        var sections = new HashSet<string>(StringComparer.Ordinal);
        var connectionKeys = new HashSet<string>(StringComparer.Ordinal);
        var current = string.Empty;
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = line[1..^1];
                sections.Add(current);
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                throw new NetworkPersistenceException(
                    $"Generated NetworkManager keyfile '{path}' contains an invalid line '{line}'.");
            }

            if (string.Equals(current, "connection", StringComparison.Ordinal))
            {
                connectionKeys.Add(line[..separator]);
            }
        }

        foreach (var requiredSection in new[] { "connection", "dummy", "ipv4", "ipv6" })
        {
            if (!sections.Contains(requiredSection))
            {
                throw new NetworkPersistenceException(
                    $"Generated NetworkManager keyfile '{path}' is missing section [{requiredSection}].");
            }
        }

        foreach (var requiredKey in new[] { "id", "uuid", "type", "interface-name", "autoconnect" })
        {
            if (!connectionKeys.Contains(requiredKey))
            {
                throw new NetworkPersistenceException(
                    $"Generated NetworkManager keyfile '{path}' is missing connection.{requiredKey}.");
            }
        }

        var uuidLine = content.Split('\n')
            .Select(static line => line.Trim())
            .FirstOrDefault(static line => line.StartsWith("uuid=", StringComparison.Ordinal));
        if (uuidLine is null || !Guid.TryParse(uuidLine["uuid=".Length..], out _))
        {
            throw new NetworkPersistenceException(
                $"Generated NetworkManager keyfile '{path}' contains an invalid UUID.");
        }
    }
}
