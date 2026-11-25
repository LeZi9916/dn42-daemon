namespace Dn42Daemon.Security.Internal
{
    /// <summary>
    /// Temporary working directory used for external tool input and output files. The directory is
    /// removed on dispose; removal is retried briefly because Windows tools may release handles late.
    /// </summary>
    internal sealed class TempWorkspace : IDisposable
    {
        /// <summary>The number of times cleanup is retried before giving up.</summary>
        private const int CleanupAttempts = 5;
        /// <summary>The absolute path of the temporary working directory.</summary>
        private readonly string _path;

        /// <summary>
        /// Initializes a new instance of the <see cref="TempWorkspace"/> class.
        /// </summary>
        /// <param name="path">The temporary working directory path.</param>
        private TempWorkspace(string path)
        {
            _path = path;
        }

        /// <summary>Gets the absolute path of the temporary working directory.</summary>
        public string Path => _path;

        /// <summary>Creates an owner-only temporary working directory.</summary>
        /// <param name="rootDirectory">The optional parent directory; the system temp path is used when omitted.</param>
        /// <returns>The newly created temporary workspace.</returns>
        /// <exception cref="IOException">The directory could not be created.</exception>
        /// <exception cref="UnauthorizedAccessException">The directory cannot be created.</exception>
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

        /// <summary>Writes a byte file into the workspace.</summary>
        /// <param name="name">The file name inside the workspace.</param>
        /// <param name="content">The bytes to write.</param>
        /// <returns>The full path of the written file.</returns>
        /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace.</exception>
        /// <exception cref="IOException">The file could not be written.</exception>
        /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
        public string WriteFile(string name, ReadOnlySpan<byte> content)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            var path = System.IO.Path.Combine(_path, name);
            SecureFile.WriteAllBytes(path, content);
            return path;
        }

        /// <summary>Writes a UTF-8 text file into the workspace.</summary>
        /// <param name="name">The file name inside the workspace.</param>
        /// <param name="content">The text to write.</param>
        /// <returns>The full path of the written file.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace.</exception>
        /// <exception cref="IOException">The file could not be written.</exception>
        /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
        public string WriteTextFile(string name, string content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var path = System.IO.Path.Combine(_path, name);
            SecureFile.WriteAllText(path, content);
            return path;
        }

        /// <summary>Gets the full path for a file name inside the workspace.</summary>
        /// <param name="name">The file name inside the workspace.</param>
        /// <returns>The combined full path.</returns>
        /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace.</exception>
        public string GetPath(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return System.IO.Path.Combine(_path, name);
        }

        /// <summary>Deletes the workspace directory, retrying briefly while files may still be locked.</summary>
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
