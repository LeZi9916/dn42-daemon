using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Bird
{
    public sealed class BirdApplyResult
    {
        public List<string> WrittenFiles { get; init; } = [];

        public List<string> DeletedFiles { get; init; } = [];
    }

    public static class BirdConfigApplier
    {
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
