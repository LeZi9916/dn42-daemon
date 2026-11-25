using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Bird apply result.
    /// </summary>
    public sealed class BirdApplyResult
    {
        /// <summary>
        /// Gets or initializes the written files.
        /// </summary>
        public List<string> WrittenFiles { get; init; } = [];

        /// <summary>
        /// Gets or initializes the deleted files.
        /// </summary>
        public List<string> DeletedFiles { get; init; } = [];
    }

    /// <summary>
    /// Provides helper methods for bird config applier.
    /// </summary>
    public static class BirdConfigApplier
    {
        /// <summary>
        /// Applies the configuration.
        /// </summary>
        /// <param name="birdRoot">The bird root.</param>
        /// <param name="generated">The generated.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="BirdConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static async Task<BirdApplyResult> ApplyAsync(
            string birdRoot,
            BirdGeneratedConfig generated,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(birdRoot);
            ArgumentNullException.ThrowIfNull(generated);

            var root = Path.GetFullPath(birdRoot);
            Directory.CreateDirectory(root);
            var written = new List<string>();
            var expected = new HashSet<string>(generated.Files.Keys, StringComparer.Ordinal);

            foreach (var pair in generated.Files)
            {
                if (!PathRules.TryNormalizeRelativePath(pair.Key, out var relativePath))
                {
                    throw new BirdConfigurationException($"Invalid generated file path '{pair.Key}'.");
                }

                var target = BirdConfigPaths.ToAbsolutePath(root, relativePath);
                await WriteFileAsync(target, pair.Value, cancellationToken).ConfigureAwait(false);
                written.Add(relativePath);
            }

            var deleted = new List<string>();
            foreach (var directory in new[] { BirdConfigPaths.BlocksDirectory, BirdConfigPaths.AssetsDirectory })
            {
                var absoluteDirectory = Path.Combine(root, directory);
                if (!Directory.Exists(absoluteDirectory))
                {
                    continue;
                }

                foreach (var path in Directory.EnumerateFiles(absoluteDirectory, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                    if (!expected.Contains(relative))
                    {
                        File.Delete(path);
                        deleted.Add(relative);
                    }
                }
            }

            RemoveEmptyDirectories(Path.Combine(root, BirdConfigPaths.BlocksDirectory));
            RemoveEmptyDirectories(Path.Combine(root, BirdConfigPaths.AssetsDirectory));

            return new BirdApplyResult
            {
                WrittenFiles = written,
                DeletedFiles = deleted
            };
        }

        /// <summary>
        /// Writes the file.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <param name="content">The content.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        private static async Task WriteFileAsync(string path, byte[] content, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + ".tmp." + Guid.NewGuid().ToString("N");
            await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken).ConfigureAwait(false);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(temporaryPath, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }

        /// <summary>
        /// Removes the empty directories.
        /// </summary>
        /// <param name="path">The path.</param>
        private static void RemoveEmptyDirectories(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (var directory in Directory.EnumerateDirectories(path, "*", SearchOption.AllDirectories)
                         .OrderByDescending(static value => value.Length))
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
        }
    }
}
