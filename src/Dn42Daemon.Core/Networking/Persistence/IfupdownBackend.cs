using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Process;
using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Networking.Persistence
{
    /// <summary>
    /// Persists dn42-daemon interfaces through the Debian ifupdown configuration.
    /// </summary>
    /// <remarks>
    /// Owned virtual interfaces are written to <c>/etc/network/interfaces.d/dn42-&lt;name&gt;</c>.
    /// Physical interfaces that are started automatically get a single shared hook,
    /// <c>/etc/network/if-up.d/dn42-extras</c>, which only ever adds or replaces owned addresses
    /// (removal is the daemon reconcile loop's job). Files are written atomically, always carry the
    /// <c># Managed by dn42-daemon</c> header, are never overwritten when the header is missing and
    /// are validated with <c>sh -n</c> and, when available, <c>ifup --no-act</c> before they are
    /// moved into place.
    /// </remarks>
    public sealed class IfupdownBackend : INetworkPersistenceBackend
    {
        public const string ManagedHeader = "# Managed by dn42-daemon";

        private const string ShellExecutable = "sh";
        private const string IfupExecutable = "ifup";

        private static readonly UnixFileMode s_stanzaMode =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

        private static readonly UnixFileMode s_scriptMode =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

        private readonly IProcessRunner _runner;
        private readonly IfupdownOptions _options;

        public IfupdownBackend(IProcessRunner runner, IfupdownOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _runner = runner;
            _options = options ?? new IfupdownOptions();
        }

        public string Name => "ifupdown";

        public string InterfacesDirectory => _options.InterfacesDirectory;

        public string IfUpDownDirectory => _options.IfUpDownDirectory;

        public async Task<PersistenceApplyResult> ApplyAsync(
            IReadOnlyList<InterfaceDesired> interfaces,
            PersistenceApplyContext context,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(interfaces);
            ArgumentNullException.ThrowIfNull(context);

            var warnings = new List<string>();
            var stanzas = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            var physicals = new List<InterfaceDesired>();

            foreach (var iface in interfaces)
            {
                ValidateInterface(iface);
                if (!names.Add(iface.Name))
                {
                    throw new IfupdownException($"Duplicate interface '{iface.Name}' in the desired state.");
                }

                if (iface.Kind == InterfaceKind.Physical)
                {
                    if (iface.DesiredState != DesiredPresence.Absent && iface.AutoStart)
                    {
                        physicals.Add(iface);
                    }

                    continue;
                }

                if (iface.DesiredState == DesiredPresence.Absent)
                {
                    continue;
                }

                stanzas[GetStanzaPath(iface.Name)] = BuildStanza(iface);
            }

            var physicalEntries = physicals
                .Where(static iface => iface.Mtu is not null || iface.Addresses.Any(static address => address.Owned))
                .OrderBy(static iface => iface.Name, StringComparer.Ordinal)
                .ToList();
            if (physicalEntries.Count > 0)
            {
                stanzas[GetExtrasPath()] = BuildExtrasScript(physicalEntries);
            }

            foreach (var path in stanzas.Keys)
            {
                EnsureOverwritable(path);
            }

            var removals = new List<string>();
            foreach (var path in EnumerateStaleFiles(stanzas))
            {
                if (!File.Exists(path))
                {
                    continue;
                }

                if (!IsManagedFile(path))
                {
                    warnings.Add($"Refusing to remove unmanaged file '{path}'.");
                    continue;
                }

                removals.Add(path);
            }

            var sourced = SourcesInterfacesDirectory(warnings);
            if (!sourced)
            {
                warnings.Add(
                    "The generated ifupdown files are inert until the interfaces file sources the " +
                    "interfaces.d directory; the running daemon remains authoritative.");
            }

            if (context.DryRun)
            {
                return new PersistenceApplyResult
                {
                    Backend = Name,
                    Changed = stanzas.Count > 0 || removals.Count > 0,
                    FallbackRequired = !sourced,
                    InterfacesDirectorySourced = sourced,
                    Warnings = warnings,
                    WrittenFiles = [.. stanzas.Keys],
                    RemovedFiles = removals,
                    Snapshot = new PersistenceSnapshot { Backend = Name }
                };
            }

            var plans = new List<PlannedWrite>();
            var written = new List<string>();
            var backups = new List<PersistenceFileBackup>();
            try
            {
                Directory.CreateDirectory(_options.InterfacesDirectory);
                Directory.CreateDirectory(_options.IfUpDownDirectory);

                foreach (var pair in stanzas)
                {
                    var isScript = string.Equals(pair.Key, GetExtrasPath(), StringComparison.Ordinal);
                    var mode = isScript ? s_scriptMode : s_stanzaMode;
                    var tempPath = pair.Key + ".tmp." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
                    await WriteFileAsync(tempPath, pair.Value, mode, cancellationToken).ConfigureAwait(false);
                    plans.Add(new PlannedWrite
                    {
                        Path = pair.Key,
                        Content = pair.Value,
                        Mode = mode,
                        TempPath = tempPath,
                        IsScript = isScript
                    });
                }

                if (_options.ValidateScripts)
                {
                    foreach (var plan in plans)
                    {
                        if (plan.IsScript)
                        {
                            await ValidateShellScriptAsync(plan.TempPath, context, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }

                var stanzaPlans = plans.Where(static plan => !plan.IsScript).ToList();
                if (_options.ValidateWithIfup && stanzaPlans.Count > 0)
                {
                    await ValidateStanzasWithIfupAsync(stanzaPlans, context, warnings, cancellationToken)
                        .ConfigureAwait(false);
                }

                foreach (var plan in plans)
                {
                    backups.Add(CreateBackup(plan.Path));
                }

                foreach (var path in removals)
                {
                    backups.Add(CreateBackup(path));
                }

                foreach (var plan in plans)
                {
                    File.Move(plan.TempPath, plan.Path, overwrite: true);
                    SetMode(plan.Path, plan.Mode);
                    written.Add(plan.Path);
                }

                foreach (var path in removals)
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new IfupdownException(
                    $"Unable to write ifupdown persistence files under '{_options.InterfacesDirectory}': {exception.Message}",
                    exception);
            }
            finally
            {
                foreach (var plan in plans)
                {
                    TryDelete(plan.TempPath);
                }
            }

            return new PersistenceApplyResult
            {
                Backend = Name,
                Changed = written.Count > 0 || removals.Count > 0,
                FallbackRequired = !sourced,
                InterfacesDirectorySourced = sourced,
                Warnings = warnings,
                WrittenFiles = written,
                RemovedFiles = removals,
                Snapshot = new PersistenceSnapshot { Backend = Name, Files = backups }
            };
        }

        public async Task<PersistenceRollbackResult> RollbackAsync(
            PersistenceSnapshot snapshot,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(snapshot);

            var restored = new List<string>();
            var deleted = new List<string>();
            var failures = new List<string>();

            for (var index = snapshot.Files.Count - 1; index >= 0; index--)
            {
                var backup = snapshot.Files[index];
                try
                {
                    if (backup.PreviousContent is null)
                    {
                        if (File.Exists(backup.Path))
                        {
                            File.Delete(backup.Path);
                            deleted.Add(backup.Path);
                        }

                        continue;
                    }

                    var mode = backup.PreviousMode ?? GetModeForPath(backup.Path);
                    await WriteFileAsync(backup.Path, backup.PreviousContent, mode, cancellationToken)
                        .ConfigureAwait(false);
                    restored.Add(backup.Path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    failures.Add($"{backup.Path}: {exception.Message}");
                }
            }

            return new PersistenceRollbackResult
            {
                RestoredFiles = restored,
                DeletedFiles = deleted,
                Failures = failures
            };
        }

        private static void ValidateInterface(InterfaceDesired iface)
        {
            ArgumentNullException.ThrowIfNull(iface);
            if (!PathRules.IsValidInterfaceName(iface.Name))
            {
                throw new IfupdownException($"Invalid interface name '{iface.Name}'.");
            }

            if (!NetworkRules.IsValidMtu(iface.Mtu))
            {
                throw new IfupdownException(
                    $"Invalid MTU '{iface.Mtu?.ToString(CultureInfo.InvariantCulture)}' for interface '{iface.Name}'.");
            }

            foreach (var address in iface.Addresses)
            {
                if (address is null || !CidrValues.TryParse(address.Cidr, out _, out _))
                {
                    throw new IfupdownException($"Invalid address '{address?.Cidr}' on interface '{iface.Name}'.");
                }
            }
        }

        private static string BuildStanza(InterfaceDesired iface)
        {
            var builder = new StringBuilder();
            builder.Append(ManagedHeader).Append('\n');
            builder.Append("# Interface: ").Append(iface.Name).Append(" (").Append(iface.Kind).Append(")\n");
            if (iface.AutoStart)
            {
                builder.Append("auto ").Append(iface.Name).Append('\n');
            }

            builder.Append("iface ").Append(iface.Name).Append(" inet manual\n");
            builder.Append("    pre-up ip link add name ").Append(iface.Name)
                .Append(" type dummy 2>/dev/null || true\n");
            if (iface.Mtu is int mtu)
            {
                builder.Append("    up ip link set dev ").Append(iface.Name).Append(" mtu ")
                    .Append(mtu.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }

            foreach (var address in iface.Addresses)
            {
                if (!address.Owned || !CidrValues.TryParse(address.Cidr, out var parsed, out var prefixLength))
                {
                    continue;
                }

                builder.Append("    up ip addr replace ").Append(CidrValues.Format(parsed, prefixLength))
                    .Append(" dev ").Append(iface.Name).Append('\n');
            }

            builder.Append("    up ip link set dev ").Append(iface.Name).Append(" up\n");
            builder.Append("    post-down ip link delete dev ").Append(iface.Name)
                .Append(" 2>/dev/null || true\n");
            return builder.ToString();
        }

        private static string BuildExtrasScript(IReadOnlyList<InterfaceDesired> physicals)
        {
            var builder = new StringBuilder();
            builder.Append("#!/bin/sh\n");
            builder.Append(ManagedHeader).Append('\n');
            builder.Append("# Regenerated from the dn42-daemon desired state; do not edit by hand.\n");
            builder.Append("# This hook only adds or replaces owned addresses and the MTU of physical\n");
            builder.Append("# interfaces. Removing addresses is performed by the daemon reconcile loop.\n");
            builder.Append("[ -n \"$IFACE\" ] || exit 0\n");
            builder.Append('\n');
            builder.Append("case \"$IFACE\" in\n");
            foreach (var iface in physicals)
            {
                builder.Append("    ").Append(iface.Name).Append(")\n");
                if (iface.Mtu is int mtu)
                {
                    builder.Append("        ip link set dev \"$IFACE\" mtu ")
                        .Append(mtu.ToString(CultureInfo.InvariantCulture)).Append('\n');
                }

                foreach (var address in iface.Addresses)
                {
                    if (!address.Owned || !CidrValues.TryParse(address.Cidr, out var parsed, out var prefixLength))
                    {
                        continue;
                    }

                    builder.Append("        ip addr replace ").Append(CidrValues.Format(parsed, prefixLength))
                        .Append(" dev \"$IFACE\"\n");
                }

                builder.Append("        ;;\n");
            }

            builder.Append("    *)\n");
            builder.Append("        ;;\n");
            builder.Append("esac\n");
            builder.Append('\n');
            builder.Append("exit 0\n");
            return builder.ToString();
        }

        private List<string> EnumerateStaleFiles(SortedDictionary<string, string> stanzas)
        {
            var stale = new List<string>();
            var extrasPath = GetExtrasPath();
            if (!stanzas.ContainsKey(extrasPath) && File.Exists(extrasPath))
            {
                stale.Add(extrasPath);
            }

            if (Directory.Exists(_options.InterfacesDirectory))
            {
                foreach (var path in Directory.EnumerateFiles(
                    _options.InterfacesDirectory,
                    _options.FilePrefix + "*",
                    SearchOption.TopDirectoryOnly))
                {
                    if (path.EndsWith(".tmp", StringComparison.Ordinal) || path.Contains(".tmp.", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!stanzas.ContainsKey(path))
                    {
                        stale.Add(path);
                    }
                }
            }

            stale.Sort(StringComparer.Ordinal);
            return stale;
        }

        private bool SourcesInterfacesDirectory(List<string> warnings)
        {
            var interfacesFile = _options.InterfacesFile;
            if (!File.Exists(interfacesFile))
            {
                warnings.Add(
                    $"'{interfacesFile}' does not exist; add 'source-directory " +
                    $"{Path.GetFileName(_options.InterfacesDirectory)}' so the dn42-daemon stanzas load at boot.");
                return false;
            }

            var directory = Path.GetFullPath(_options.InterfacesDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var directoryName = Path.GetDirectoryName(interfacesFile) ?? string.Empty;

            foreach (var rawLine in File.ReadLines(interfacesFile))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                if (!line.StartsWith("source", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                {
                    continue;
                }

                var argument = parts[1].TrimEnd('*');
                var resolved = Path.IsPathRooted(argument)
                    ? argument
                    : Path.Combine(directoryName, argument);
                var full = Path.GetFullPath(resolved)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(full, directory, StringComparison.Ordinal) ||
                    full.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            warnings.Add(
                $"'{interfacesFile}' does not source '{_options.InterfacesDirectory}'; add 'source-directory " +
                $"{Path.GetFileName(_options.InterfacesDirectory)}' so the dn42-daemon stanzas load at boot.");
            return false;
        }

        private async Task ValidateShellScriptAsync(
            string path,
            PersistenceApplyContext context,
            CancellationToken cancellationToken)
        {
            ProcessResult result;
            try
            {
                result = await _runner.RunAsync(
                    ShellExecutable,
                    ["-n", path],
                    context.CommandTimeout,
                    null,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Win32Exception exception)
            {
                throw new IfupdownException(
                    $"Unable to validate generated script '{Path.GetFileName(path)}': '{ShellExecutable}' is not available.",
                    exception);
            }

            if (result.ExitCode != 0)
            {
                throw new IfupdownException(
                    $"Generated script '{Path.GetFileName(path)}' failed '{ShellExecutable} -n' validation: " +
                    ProcessOutput.Describe(result));
            }
        }

        private async Task ValidateStanzasWithIfupAsync(
            IReadOnlyList<PlannedWrite> stanzas,
            PersistenceApplyContext context,
            List<string> warnings,
            CancellationToken cancellationToken)
        {
            if (!await IsIfupAvailableAsync(context, cancellationToken).ConfigureAwait(false))
            {
                warnings.Add("'ifup' is not available; skipped 'ifup --no-act' validation of the generated stanzas.");
                return;
            }

            var directory = Path.Combine(
                Path.GetTempPath(),
                "dn42-ifupdown-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(directory);
            try
            {
                var wrapper = Path.Combine(directory, "interfaces");
                var builder = new StringBuilder();
                builder.Append("# dn42-daemon validation wrapper\n");
                foreach (var stanza in stanzas)
                {
                    builder.Append("source ").Append(stanza.TempPath.Replace('\\', '/')).Append('\n');
                }

                await File.WriteAllTextAsync(wrapper, builder.ToString(), new UTF8Encoding(false), cancellationToken)
                    .ConfigureAwait(false);

                foreach (var stanza in stanzas)
                {
                    var name = Path.GetFileName(stanza.Path);
                    if (name.StartsWith(_options.FilePrefix, StringComparison.Ordinal))
                    {
                        name = name[_options.FilePrefix.Length..];
                    }

                    var result = await _runner.RunAsync(
                        IfupExecutable,
                        ["--no-act", "-i", wrapper, name],
                        context.CommandTimeout,
                        null,
                        cancellationToken).ConfigureAwait(false);
                    if (result.ExitCode != 0)
                    {
                        throw new IfupdownException(
                            $"Stanza for '{name}' failed 'ifup --no-act' validation: {ProcessOutput.Describe(result)}");
                    }
                }
            }
            finally
            {
                TryDeleteDirectory(directory);
            }
        }

        private async Task<bool> IsIfupAvailableAsync(
            PersistenceApplyContext context,
            CancellationToken cancellationToken)
        {
            try
            {
                var result = await _runner.RunAsync(
                    IfupExecutable,
                    ["--version"],
                    context.CommandTimeout,
                    null,
                    cancellationToken).ConfigureAwait(false);
                return result.ExitCode == 0;
            }
            catch (Win32Exception)
            {
                return false;
            }
        }

        private static void EnsureOverwritable(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            if (!IsManagedFile(path))
            {
                throw new IfupdownException(
                    $"Refusing to overwrite '{path}' because it was not generated by dn42-daemon " +
                    $"(missing '{ManagedHeader}' header).");
            }
        }

        private static bool IsManagedFile(string path)
        {
            var content = File.ReadAllText(path);
            return content.Contains(ManagedHeader, StringComparison.Ordinal);
        }

        private static PersistenceFileBackup CreateBackup(string path)
        {
            if (!File.Exists(path))
            {
                return new PersistenceFileBackup { Path = path };
            }

            UnixFileMode? mode = OperatingSystem.IsLinux() ? File.GetUnixFileMode(path) : null;
            return new PersistenceFileBackup
            {
                Path = path,
                PreviousContent = File.ReadAllText(path),
                PreviousMode = mode
            };
        }

        private static async Task WriteFileAsync(
            string path,
            string content,
            UnixFileMode mode,
            CancellationToken cancellationToken)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), cancellationToken)
                .ConfigureAwait(false);
            SetMode(path, mode);
        }

        private static void SetMode(string path, UnixFileMode mode)
        {
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(path, mode);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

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

        private string GetStanzaPath(string name)
        {
            return Path.Combine(_options.InterfacesDirectory, _options.FilePrefix + name);
        }

        private string GetExtrasPath()
        {
            return Path.Combine(_options.IfUpDownDirectory, _options.ExtrasFileName);
        }

        private UnixFileMode GetModeForPath(string path)
        {
            return string.Equals(path, GetExtrasPath(), StringComparison.Ordinal) ? s_scriptMode : s_stanzaMode;
        }

        private sealed class PlannedWrite
        {
            public required string Path { get; init; }

            public required string Content { get; init; }

            public required UnixFileMode Mode { get; init; }

            public required string TempPath { get; init; }

            public bool IsScript { get; init; }
        }
    }
}
