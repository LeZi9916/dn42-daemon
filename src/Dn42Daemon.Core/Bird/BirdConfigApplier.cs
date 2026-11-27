using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Bird;

/// <summary>Lists the installed files and removed stale paths after an apply.</summary>
public sealed class BirdApplyResult
{
    /// <summary>Gets or initializes the paths written relative to the configuration root.</summary>
    public List<string> WrittenFiles { get; init; } = [];

    /// <summary>Gets or initializes the stale paths deleted relative to the configuration root.</summary>
    public List<string> DeletedFiles { get; init; } = [];
}

/// <summary>Reads, writes and restores the root-managed BIRD configuration tree.</summary>
public static class BirdConfigApplier
{
    /// <summary>Limits a recoverable snapshot of live BIRD configuration files.</summary>
    private const int MaximumSnapshotBytes = 64 * 1024 * 1024;

    /// <summary>Applies generated configuration to the node's verified BIRD tree.</summary>
    /// <param name="birdRoot">Root of the managed BIRD configuration.</param>
    /// <param name="generated">Complete candidate to install.</param>
    /// <param name="cancellationToken">Token that cancels pending writes.</param>
    /// <param name="configReadGroup">Optional local group allowed to read files on Linux.</param>
    /// <returns>The written and removed paths.</returns>
    /// <exception cref="BirdConfigurationException">The candidate or managed tree contains an unsafe path.</exception>
    /// <exception cref="IOException">A file operation failed.</exception>
    public static Task<BirdApplyResult> ApplyAsync(
        string birdRoot,
        BirdGeneratedConfig generated,
        CancellationToken cancellationToken,
        string? configReadGroup = null)
    {
        ArgumentNullException.ThrowIfNull(generated);
        return InstallAsync(birdRoot, generated.Files, configReadGroup, cancellationToken);
    }

    /// <summary>Checks existing managed directories and files before reading or modifying host state.</summary>
    /// <param name="birdRoot">Root of the managed BIRD configuration.</param>
    /// <param name="configFile">Name of the live main configuration file.</param>
    /// <param name="configReadGroup">Optional local group allowed to read installed files.</param>
    /// <exception cref="BirdConfigurationException">A managed path or the configured BIRD read group is invalid.</exception>
    public static void ValidateTree(string birdRoot, string configFile, string? configReadGroup = null)
    {
        _ = ProtectedBirdFiles.ResolveReaderGroup(configReadGroup);
        _ = InspectTree(Path.GetFullPath(birdRoot), BirdConfigPaths.GetBirdConfRelativePath(configFile));
    }

    /// <summary>Restricts files from an already installed generation without rewriting its contents.</summary>
    /// <param name="birdRoot">Root of the managed configuration.</param>
    /// <param name="configFile">Name of the generated main configuration.</param>
    /// <param name="configReadGroup">Local group allowed to read the existing generated tree.</param>
    /// <exception cref="BirdConfigurationException">A path or the configured group is unsafe.</exception>
    public static void RestrictInstalledTree(string birdRoot, string configFile, string? configReadGroup)
    {
        var root = Path.GetFullPath(birdRoot);
        var tree = InspectTree(root, BirdConfigPaths.GetBirdConfRelativePath(configFile));
        var groupId = ProtectedBirdFiles.ResolveReaderGroup(configReadGroup);
        foreach (var file in tree.Files)
        {
            ProtectedBirdFiles.RestrictPermissions(file, groupId, isDirectory: false);
        }

        foreach (var directory in tree.Directories)
        {
            ProtectedBirdFiles.RestrictPermissions(directory, groupId, isDirectory: true);
        }
    }

    /// <summary>Captures the live configuration, including whether the main file exists.</summary>
    /// <param name="birdRoot">Root of the managed BIRD configuration.</param>
    /// <param name="configFile">Name of the live main configuration file.</param>
    /// <returns>Captured bytes indexed by their original paths relative to the root.</returns>
    /// <exception cref="BirdConfigurationException">The tree is unsafe or too large to restore reliably.</exception>
    /// <exception cref="IOException">An existing file could not be read.</exception>
    public static IReadOnlyDictionary<string, byte[]> Capture(string birdRoot, string configFile)
    {
        var root = Path.GetFullPath(birdRoot);
        var tree = InspectTree(root, BirdConfigPaths.GetBirdConfRelativePath(configFile));
        var snapshot = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var remaining = MaximumSnapshotBytes;
        foreach (var path in tree.Files)
        {
            using var stream = ProtectedBirdFiles.OpenRegularFile(path);
            var length = stream.Length;
            if (length > remaining)
            {
                throw new BirdConfigurationException("The live BIRD tree exceeds the recovery snapshot limit.");
            }

            var content = new byte[(int)length];
            stream.ReadExactly(content);
            remaining -= content.Length;
            snapshot.Add(RelativePath(root, path), content);
        }

        return snapshot;
    }

    /// <summary>Restores the exact captured managed configuration and removes files created later.</summary>
    /// <param name="birdRoot">Root of the managed BIRD configuration.</param>
    /// <param name="configFile">Name of the live main configuration file.</param>
    /// <param name="files">Existing files captured before the change.</param>
    /// <param name="cancellationToken">Token that cancels pending writes.</param>
    /// <param name="configReadGroup">Optional local group allowed to read files on Linux.</param>
    /// <returns>A task that completes after the snapshot has been restored.</returns>
    /// <exception cref="BirdConfigurationException">The snapshot or managed tree contains an unsafe path.</exception>
    /// <exception cref="IOException">A file operation failed.</exception>
    public static async Task RestoreAsync(
        string birdRoot,
        string configFile,
        IReadOnlyDictionary<string, byte[]> files,
        CancellationToken cancellationToken,
        string? configReadGroup = null)
    {
        var root = Path.GetFullPath(birdRoot);
        var mainFile = BirdConfigPaths.GetBirdConfRelativePath(configFile);
        var absoluteMainFile = Path.Combine(root, mainFile);
        _ = InspectTree(root, mainFile);
        await InstallAsync(root, files, configReadGroup, cancellationToken).ConfigureAwait(false);
        if (!files.ContainsKey(mainFile) && ProtectedBirdFiles.Inspect(absoluteMainFile) == ProtectedEntry.Regular)
        {
            File.Delete(absoluteMainFile);
        }
    }

    /// <summary>Installs a checked immutable file set with restrictive permissions.</summary>
    /// <param name="birdRoot">Root of the managed configuration.</param>
    /// <param name="files">Candidate files relative to the root.</param>
    /// <param name="configReadGroup">Optional local group allowed to read files.</param>
    /// <param name="cancellationToken">Token that cancels pending writes.</param>
    /// <returns>The installed and removed paths.</returns>
    private static async Task<BirdApplyResult> InstallAsync(
        string birdRoot,
        IReadOnlyDictionary<string, byte[]> files,
        string? configReadGroup,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(birdRoot);
        ArgumentNullException.ThrowIfNull(files);

        var root = Path.GetFullPath(birdRoot);
        var tree = InspectTree(root, mainFile: null);
        var groupId = ProtectedBirdFiles.ResolveReaderGroup(configReadGroup);
        var expected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var relativePath in files.Keys)
        {
            if (!PathRules.TryNormalizeRelativePath(relativePath, out var normalized) || relativePath != normalized ||
                !expected.Add(relativePath))
            {
                throw new BirdConfigurationException($"Invalid generated file path '{relativePath}'.");
            }

            var target = BirdConfigPaths.ToAbsolutePath(root, relativePath);
            ProtectedBirdFiles.VerifyDirectory(Path.GetDirectoryName(target)!, allowMissing: true);
            if (ProtectedBirdFiles.Inspect(target) == ProtectedEntry.Directory)
            {
                throw new BirdConfigurationException($"Generated BIRD file '{target}' conflicts with a directory.");
            }
        }

        var directories = new HashSet<string>(StringComparer.Ordinal);
        EnsureReadDirectory(root, root, directories, groupId);
        var result = new BirdApplyResult();
        foreach (var (relativePath, content) in files.OrderByDescending(static pair => pair.Key.Contains('/', StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = BirdConfigPaths.ToAbsolutePath(root, relativePath);
            EnsureReadDirectory(Path.GetDirectoryName(target)!, root, directories, groupId);
            await WriteFileAsync(target, content, groupId, cancellationToken).ConfigureAwait(false);
            result.WrittenFiles.Add(relativePath);
        }

        foreach (var path in tree.Files)
        {
            var relativePath = RelativePath(root, path);
            if (!expected.Contains(relativePath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                ProtectedBirdFiles.VerifyDirectory(Path.GetDirectoryName(path)!);
                if (ProtectedBirdFiles.Inspect(path) == ProtectedEntry.Regular)
                {
                    File.Delete(path);
                    result.DeletedFiles.Add(relativePath);
                }
            }
        }

        foreach (var directory in tree.Directories.AsEnumerable().Reverse())
        {
            if (ProtectedBirdFiles.Inspect(directory) == ProtectedEntry.Directory &&
                !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }

        return result;
    }

    /// <summary>Reads the managed tree without traversing links or unrelated folders.</summary>
    /// <param name="root">Absolute root of the managed configuration.</param>
    /// <param name="mainFile">Optional main file to verify and capture.</param>
    /// <returns>All safely discovered managed directories and files.</returns>
    private static (List<string> Directories, List<string> Files) InspectTree(string root, string? mainFile)
    {
        ProtectedBirdFiles.VerifyDirectory(root, allowMissing: true);
        var directories = new List<string>();
        var files = new List<string>();
        if (mainFile is not null)
        {
            var path = Path.Combine(root, mainFile);
            var kind = ProtectedBirdFiles.Inspect(path);
            if (kind == ProtectedEntry.Directory)
            {
                throw new BirdConfigurationException($"The main BIRD configuration '{path}' is a directory.");
            }

            if (kind == ProtectedEntry.Regular)
            {
                files.Add(path);
            }
        }

        var pending = new Stack<string>();
        pending.Push(Path.Combine(root, BirdConfigPaths.BlocksDirectory));
        pending.Push(Path.Combine(root, BirdConfigPaths.AssetsDirectory));
        while (pending.TryPop(out var directory))
        {
            var kind = ProtectedBirdFiles.Inspect(directory);
            if (kind == ProtectedEntry.Missing)
            {
                continue;
            }

            if (kind != ProtectedEntry.Directory)
            {
                throw new BirdConfigurationException($"Managed BIRD path '{directory}' is not a directory.");
            }

            directories.Add(directory);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                switch (ProtectedBirdFiles.Inspect(entry))
                {
                    case ProtectedEntry.Directory:
                        pending.Push(entry);
                        break;
                    case ProtectedEntry.Regular:
                        files.Add(entry);
                        break;
                }
            }
        }

        return (directories, files);
    }

    /// <summary>Ensures each managed directory grants access only to its owner and configured readers.</summary>
    /// <param name="directory">Managed directory to prepare.</param>
    /// <param name="root">Root of the managed tree.</param>
    /// <param name="prepared">Directories already prepared by this operation.</param>
    /// <param name="groupId">Optional group allowed to traverse the directory.</param>
    private static void EnsureReadDirectory(string directory, string root, HashSet<string> prepared, uint? groupId)
    {
        if (!prepared.Add(directory))
        {
            return;
        }

        if (directory != root)
        {
            EnsureReadDirectory(Path.GetDirectoryName(directory)!, root, prepared, groupId);
        }

        ProtectedBirdFiles.VerifyDirectory(directory, allowMissing: true);
        if (directory == root && Directory.Exists(directory))
        {
            return;
        }

        if (OperatingSystem.IsLinux())
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(directory);
        }

        ProtectedBirdFiles.RestrictPermissions(directory, groupId, isDirectory: true);
    }

    /// <summary>Writes a new protected inode and renames it over the old configuration file.</summary>
    /// <param name="path">Absolute target pathname.</param>
    /// <param name="content">Verified contents of the candidate file.</param>
    /// <param name="groupId">Optional group permitted to read the file.</param>
    /// <param name="cancellationToken">Token that cancels the write.</param>
    /// <returns>A task that completes when the destination contains the replacement content.</returns>
    private static async Task WriteFileAsync(string path, byte[] content, uint? groupId, CancellationToken cancellationToken)
    {
        var temporaryPath = path + ".tmp." + Guid.NewGuid().ToString("N");
        var options = new FileStreamOptions
        {
            Access = FileAccess.Write,
            Mode = FileMode.CreateNew,
            Options = FileOptions.Asynchronous
        };
        if (OperatingSystem.IsLinux())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            await using (var stream = new FileStream(temporaryPath, options))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            ProtectedBirdFiles.RestrictPermissions(temporaryPath, groupId, isDirectory: false);
            _ = ProtectedBirdFiles.Inspect(path);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }

    /// <summary>Converts a verified path to the canonical serialized path separator.</summary>
    /// <param name="root">Root of the managed tree.</param>
    /// <param name="path">File below the root.</param>
    /// <returns>The file's normalized relative path.</returns>
    private static string RelativePath(string root, string path)
    {
        return Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
    }
}
