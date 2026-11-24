namespace Dn42Daemon.Security.Internal
{
    /// <summary>
    /// Temporary working directory used for external tool input and output files. The directory is
    /// removed on dispose; removal is retried briefly because Windows tools may release handles late.
    /// </summary>
    internal sealed class TempWorkspace : IDisposable
    {
        private const int CleanupAttempts = 5;
        private readonly string _path;

        private TempWorkspace(string path)
        {
            _path = path;
        }

        public string Path => _path;

        public static TempWorkspace Create(string? rootDirectory = null)
        {
            var root = string.IsNullOrWhiteSpace(rootDirectory)
                ? System.IO.Path.GetTempPath()
                : rootDirectory;

            var path = System.IO.Path.Combine(
                root,
                "dn42-sec-" + Guid.NewGuid().ToString("N")[..16]);

            SecureFile.CreateOwnerOnlyDirectory(path);
            return new TempWorkspace(path);
        }

        public string WriteFile(string name, ReadOnlySpan<byte> content)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            var path = System.IO.Path.Combine(_path, name);
            SecureFile.WriteAllBytes(path, content);
            return path;
        }

        public string WriteTextFile(string name, string content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var path = System.IO.Path.Combine(_path, name);
            SecureFile.WriteAllText(path, content);
            return path;
        }

        public string GetPath(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return System.IO.Path.Combine(_path, name);
        }

        public void Dispose()
        {
            for (var attempt = 0; attempt < CleanupAttempts; attempt++)
            {
                try
                {
                    Directory.Delete(_path, recursive: true);
                    return;
                }
                catch (DirectoryNotFoundException)
                {
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
                catch (UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }
            }
        }
    }
}
