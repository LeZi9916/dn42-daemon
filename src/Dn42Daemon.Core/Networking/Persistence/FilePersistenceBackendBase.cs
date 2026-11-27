using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Process;
using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Provides the shared atomic-file transaction used by the systemd-networkd, netplan and
/// NetworkManager persistence backends.
/// </summary>
/// <remarks>
/// The base class validates the desired interfaces, writes all files through temporary files in
/// the destination directory, validates the staged files, and only then replaces the targets.
/// Every replaced or removed file is backed up so a failure restores the previous state. Files
/// without the managed marker are never overwritten or removed.
/// </remarks>
public abstract class FilePersistenceBackendBase : INetworkPersistenceBackend
{
    /// <summary>
    /// Default mode for a generated configuration file.
    /// </summary>
    protected static readonly UnixFileMode ConfigurationMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;

    /// <summary>
    /// Default mode for a generated shell script.
    /// </summary>
    protected static readonly UnixFileMode ScriptMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    /// <summary>
    /// Default mode for a private configuration file such as a NetworkManager keyfile.
    /// </summary>
    protected static readonly UnixFileMode PrivateConfigurationMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// The process runner used by backend validation commands.
    /// </summary>
    private readonly IProcessRunner _runner;

    /// <summary>
    /// Initializes a new instance of the <see cref="FilePersistenceBackendBase"/> class.
    /// </summary>
    /// <param name="runner">Runner used for optional validation commands.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="runner"/> is null.</exception>
    protected FilePersistenceBackendBase(IProcessRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <summary>
    /// Gets the process runner used for validation commands.
    /// </summary>
    protected IProcessRunner Runner => _runner;

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
    /// <exception cref="NetworkPersistenceException">Thrown when validation or a file operation fails.</exception>
    public async Task<PersistenceApplyResult> ApplyAsync(
        IReadOnlyList<InterfaceDesired> interfaces,
        PersistenceApplyContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interfaces);
        ArgumentNullException.ThrowIfNull(context);
        ValidateInterfaces(interfaces);

        var warnings = new List<string>();
        var plan = await BuildAsync(interfaces, context, warnings, cancellationToken).ConfigureAwait(false);
        warnings.AddRange(plan.Warnings);
        plan.Files.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
        plan.StaleCandidates.Sort(StringComparer.Ordinal);

        foreach (var file in plan.Files)
        {
            EnsureOverwritable(file.Path);
        }

        var targets = new HashSet<string>(
            plan.Files.Select(static file => Path.GetFullPath(file.Path)),
            StringComparer.Ordinal);
        var removals = new List<string>();
        foreach (var candidate in plan.StaleCandidates.Distinct(StringComparer.Ordinal))
        {
            var fullPath = Path.GetFullPath(candidate);
            if (targets.Contains(fullPath) || !File.Exists(candidate))
            {
                continue;
            }

            if (!IsManagedFile(candidate))
            {
                warnings.Add($"Refusing to remove unmanaged file '{candidate}'.");
                continue;
            }

            removals.Add(candidate);
        }

        if (context.DryRun)
        {
            return new PersistenceApplyResult
            {
                Backend = Name,
                Changed = plan.Files.Count > 0 || removals.Count > 0,
                FallbackRequired = plan.FallbackRequired,
                BootActivationConfigured = plan.BootActivationConfigured,
                InterfacesDirectorySourced = false,
                Warnings = warnings,
                WrittenFiles = [.. plan.Files.Select(static file => file.Path)],
                RemovedFiles = removals,
                Snapshot = new PersistenceSnapshot { Backend = Name }
            };
        }

        var staged = new List<StagedPersistenceFile>();
        var backups = new List<PersistenceFileBackup>();
        var written = new List<string>();
        var deleted = new List<string>();
        try
        {
            foreach (var file in plan.Files)
            {
                var directory = Path.GetDirectoryName(file.Path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var tempPath = file.Path + ".tmp." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
                await WriteFileAsync(tempPath, file.Content, file.Mode, cancellationToken).ConfigureAwait(false);
                staged.Add(new StagedPersistenceFile
                {
                    Path = file.Path,
                    TempPath = tempPath,
                    Content = file.Content,
                    Mode = file.Mode,
                    IsScript = file.IsScript
                });
            }

            await ValidateAsync(plan, staged, context, warnings, cancellationToken).ConfigureAwait(false);

            foreach (var file in plan.Files)
            {
                backups.Add(CreateBackup(file.Path));
            }

            foreach (var path in removals)
            {
                backups.Add(CreateBackup(path));
            }

            context.BeforeCommit?.Invoke(new PersistenceSnapshot { Backend = Name, Files = backups });

            foreach (var file in staged)
            {
                File.Move(file.TempPath, file.Path, overwrite: true);
                SetMode(file.Path, file.Mode);
                written.Add(file.Path);
            }

            foreach (var path in removals)
            {
                File.Delete(path);
                deleted.Add(path);
            }

            await PostCommitAsync(plan, context, warnings, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            var restoreFailures = RestoreBackups(backups);
            if (restoreFailures.Count > 0)
            {
                warnings.AddRange(restoreFailures);
            }

            if (exception is NetworkPersistenceException)
            {
                throw;
            }

            if (exception is IOException or UnauthorizedAccessException)
            {
                throw new NetworkPersistenceException(
                    $"Unable to write {Name} persistence files: {exception.Message}",
                    exception);
            }

            throw;
        }
        finally
        {
            foreach (var file in staged)
            {
                TryDelete(file.TempPath);
            }
        }

        return new PersistenceApplyResult
        {
            Backend = Name,
            Changed = written.Count > 0 || deleted.Count > 0,
            FallbackRequired = plan.FallbackRequired,
            BootActivationConfigured = plan.BootActivationConfigured,
            InterfacesDirectorySourced = false,
            Warnings = warnings,
            WrittenFiles = written,
            RemovedFiles = deleted,
            Snapshot = new PersistenceSnapshot { Backend = Name, Files = backups }
        };
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="snapshot"/> is null.</exception>
    public Task<PersistenceRollbackResult> RollbackAsync(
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

                var mode = backup.PreviousMode ?? ConfigurationMode;
                Directory.CreateDirectory(Path.GetDirectoryName(backup.Path) ?? ".");
                File.WriteAllText(backup.Path, backup.PreviousContent, new UTF8Encoding(false));
                SetMode(backup.Path, mode);
                restored.Add(backup.Path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failures.Add($"{backup.Path}: {exception.Message}");
            }
        }

        return Task.FromResult(new PersistenceRollbackResult
        {
            RestoredFiles = restored,
            DeletedFiles = deleted,
            Failures = failures
        });
    }

    /// <summary>
    /// Builds the files and stale-file candidates for the requested desired state.
    /// </summary>
    /// <param name="interfaces">Validated desired interfaces.</param>
    /// <param name="context">The apply context.</param>
    /// <param name="warnings">Collects non-fatal warnings.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>The planned files and stale candidates.</returns>
    protected abstract Task<BackendFilePlan> BuildAsync(
        IReadOnlyList<InterfaceDesired> interfaces,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken);

    /// <summary>
    /// Validates staged files before they replace the current configuration.
    /// </summary>
    /// <param name="plan">The planned files.</param>
    /// <param name="staged">The staged files.</param>
    /// <param name="context">The apply context.</param>
    /// <param name="warnings">Collects non-fatal warnings.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when validation finishes.</returns>
    protected virtual Task ValidateAsync(
        BackendFilePlan plan,
        IReadOnlyList<StagedPersistenceFile> staged,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// Runs an optional action after the files have been moved into place.
    /// </summary>
    /// <param name="plan">The planned files.</param>
    /// <param name="context">The apply context.</param>
    /// <param name="warnings">Collects non-fatal warnings.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the action finishes.</returns>
    protected virtual Task PostCommitAsync(
        BackendFilePlan plan,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// Validates a generated shell script with <c>sh -n</c>.
    /// </summary>
    /// <param name="shellBinary">Shell executable to use.</param>
    /// <param name="path">Staged script path.</param>
    /// <param name="context">The apply context.</param>
    /// <param name="warnings">Collects non-fatal warnings.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns><see langword="true"/> when the script was validated; otherwise <see langword="false"/>.</returns>
    /// <exception cref="NetworkPersistenceException">Thrown when the script fails validation.</exception>
    protected async Task<bool> TryValidateShellScriptAsync(
        string shellBinary,
        string path,
        PersistenceApplyContext context,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        ProcessResult result;
        try
        {
            result = await _runner.RunAsync(
                shellBinary,
                ["-n", path],
                context.CommandTimeout,
                null,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception)
        {
            warnings.Add($"'{shellBinary}' is not available; skipped shell syntax validation of '{Path.GetFileName(path)}'.");
            return false;
        }

        if (result.ExitCode != 0)
        {
            throw new NetworkPersistenceException(
                $"Generated script '{Path.GetFileName(path)}' failed '{shellBinary} -n' validation: " +
                ProcessOutput.Describe(result));
        }

        return true;
    }

    /// <summary>
    /// Validates the interface names, MTUs, addresses and duplicate names of a desired state.
    /// </summary>
    /// <param name="interfaces">Interfaces to validate.</param>
    /// <exception cref="NetworkPersistenceException">Thrown when an interface is invalid.</exception>
    protected static void ValidateInterfaces(IReadOnlyList<InterfaceDesired> interfaces)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var iface in interfaces)
        {
            if (iface is null)
            {
                throw new NetworkPersistenceException("The desired state contains a null interface entry.");
            }

            if (!PathRules.IsValidInterfaceName(iface.Name))
            {
                throw new NetworkPersistenceException($"Invalid interface name '{iface.Name}'.");
            }

            if (!names.Add(iface.Name))
            {
                throw new NetworkPersistenceException($"Duplicate interface '{iface.Name}' in the desired state.");
            }

            if (!NetworkRules.IsValidMtu(iface.Mtu))
            {
                throw new NetworkPersistenceException(
                    $"Invalid MTU '{iface.Mtu?.ToString(CultureInfo.InvariantCulture)}' for interface '{iface.Name}'.");
            }

            foreach (var address in iface.Addresses ?? [])
            {
                if (address is null || !CidrValues.TryParse(address.Cidr, out _, out _))
                {
                    throw new NetworkPersistenceException(
                        $"Invalid address '{address?.Cidr}' on interface '{iface.Name}'.");
                }
            }
        }
    }

    /// <summary>
    /// Gets the owned addresses of an interface in normalized CIDR form.
    /// </summary>
    /// <param name="iface">The interface.</param>
    /// <returns>Normalized owned addresses sorted in ordinal order.</returns>
    protected static List<string> GetOwnedAddresses(InterfaceDesired iface)
    {
        var addresses = new List<string>();
        foreach (var address in iface.Addresses ?? [])
        {
            if (!address.Owned || !CidrValues.TryParse(address.Cidr, out var parsed, out var prefixLength))
            {
                continue;
            }

            addresses.Add(CidrValues.Format(parsed, prefixLength));
        }

        addresses.Sort(StringComparer.Ordinal);
        return addresses;
    }

    /// <summary>
    /// Adds a warning when a required physical persistence hook unit is missing.
    /// </summary>
    /// <param name="plan">The plan receiving the warning.</param>
    /// <param name="unitPath">Expected static unit path.</param>
    protected static void WarnMissingHookUnit(BackendFilePlan plan, string unitPath)
    {
        if (File.Exists(unitPath))
        {
            return;
        }

        plan.FallbackRequired = true;
        plan.Warnings.Add(
            $"Physical interface persistence requires '{unitPath}', which is not installed. " +
            "Install deploy/systemd/dn42-daemon-network-persist.service or re-run the installer.");
    }

    /// <summary>
    /// Ensures a target file may be overwritten by the daemon.
    /// </summary>
    /// <param name="path">Target path.</param>
    /// <exception cref="NetworkPersistenceException">Thrown when the file is not managed by the daemon.</exception>
    private static void EnsureOverwritable(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        if (!IsManagedFile(path))
        {
            throw new NetworkPersistenceException(
                $"Refusing to overwrite '{path}' because it was not generated by dn42-daemon " +
                $"(missing '{NetworkPersistenceManagedHeader.Value}' header).");
        }
    }

    /// <summary>
    /// Determines whether a file contains the managed marker.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <returns><see langword="true"/> when the file is managed by the daemon.</returns>
    private static bool IsManagedFile(string path)
    {
        var content = File.ReadAllText(path);
        return content.Contains(NetworkPersistenceManagedHeader.Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// Captures the current content and mode of a file.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <returns>The captured backup.</returns>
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

    /// <summary>
    /// Restores the supplied backups in reverse order.
    /// </summary>
    /// <param name="backups">Backups to restore.</param>
    /// <returns>Failure descriptions, if any.</returns>
    private static List<string> RestoreBackups(List<PersistenceFileBackup> backups)
    {
        var failures = new List<string>();
        for (var index = backups.Count - 1; index >= 0; index--)
        {
            var backup = backups[index];
            try
            {
                if (backup.PreviousContent is null)
                {
                    if (File.Exists(backup.Path))
                    {
                        File.Delete(backup.Path);
                    }

                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(backup.Path) ?? ".");
                File.WriteAllText(backup.Path, backup.PreviousContent, new UTF8Encoding(false));
                SetMode(backup.Path, backup.PreviousMode ?? ConfigurationMode);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                failures.Add($"Unable to restore '{backup.Path}': {exception.Message}");
            }
        }

        return failures;
    }

    /// <summary>
    /// Writes a file as UTF-8 without a byte-order mark and applies its mode.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <param name="content">File content.</param>
    /// <param name="mode">File mode.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that completes when the file is written.</returns>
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

        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
        SetMode(path, mode);
    }

    /// <summary>
    /// Applies a Unix file mode on Linux.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <param name="mode">File mode.</param>
    private static void SetMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(path, mode);
        }
    }

    /// <summary>
    /// Deletes a temporary file without throwing.
    /// </summary>
    /// <param name="path">File path.</param>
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

    /// <summary>
    /// Represents a generated file to be written by the backend.
    /// </summary>
    protected sealed class PersistenceFile
    {
        /// <summary>
        /// Gets or initializes the target path.
        /// </summary>
        public required string Path { get; init; }

        /// <summary>
        /// Gets or initializes the file content.
        /// </summary>
        public required string Content { get; init; }

        /// <summary>
        /// Gets or initializes the file mode.
        /// </summary>
        public UnixFileMode Mode { get; init; } = ConfigurationMode;

        /// <summary>
        /// Gets or initializes a value indicating whether the file is a shell script.
        /// </summary>
        public bool IsScript { get; init; }
    }

    /// <summary>
    /// Represents a file that has been written to a temporary path.
    /// </summary>
    protected sealed class StagedPersistenceFile
    {
        /// <summary>
        /// Gets or initializes the final path.
        /// </summary>
        public required string Path { get; init; }

        /// <summary>
        /// Gets or initializes the temporary path.
        /// </summary>
        public required string TempPath { get; init; }

        /// <summary>
        /// Gets or initializes the file content.
        /// </summary>
        public required string Content { get; init; }

        /// <summary>
        /// Gets or initializes the file mode.
        /// </summary>
        public required UnixFileMode Mode { get; init; }

        /// <summary>
        /// Gets or initializes a value indicating whether the file is a shell script.
        /// </summary>
        public bool IsScript { get; init; }
    }

    /// <summary>
    /// Represents the files and stale candidates produced by a backend.
    /// </summary>
    protected sealed class BackendFilePlan
    {
        /// <summary>
        /// Gets the files that should exist after the apply.
        /// </summary>
        public List<PersistenceFile> Files { get; } = [];

        /// <summary>
        /// Gets the paths that may be removed when they carry the managed marker.
        /// </summary>
        public List<string> StaleCandidates { get; } = [];

        /// <summary>
        /// Gets non-fatal warnings produced while building the plan.
        /// </summary>
        public List<string> Warnings { get; } = [];

        /// <summary>
        /// Gets or sets a value indicating whether a boot-time fallback is required.
        /// </summary>
        public bool FallbackRequired { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the generated files are loaded at boot.
        /// </summary>
        public bool BootActivationConfigured { get; set; } = true;

        /// <summary>
        /// Adds a generated file to the plan.
        /// </summary>
        /// <param name="path">Target path.</param>
        /// <param name="content">File content.</param>
        /// <param name="mode">File mode.</param>
        /// <param name="isScript">Whether the file is a shell script.</param>
        public void AddFile(string path, string content, UnixFileMode mode, bool isScript = false)
        {
            Files.Add(new PersistenceFile
            {
                Path = path,
                Content = content,
                Mode = mode,
                IsScript = isScript
            });
        }
    }
}
