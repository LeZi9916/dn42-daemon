namespace Dn42Daemon.Security.Internal
{
    /// <summary>
    /// Helpers for writing files that contain key material or signatures. On Unix the file mode is
    /// restricted to the owner; on Windows ACLs are inherited from the containing directory, which
    /// callers create with <see cref="CreateOwnerOnlyDirectory"/>.
    /// </summary>
    internal static class SecureFile
    {
        /// <summary>Writes bytes to a file and restricts the file to owner access on Unix.</summary>
        /// <param name="path">The destination file path.</param>
        /// <param name="content">The bytes to write.</param>
        /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
        /// <exception cref="IOException">The file could not be written.</exception>
        /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
        public static void WriteAllBytes(string path, ReadOnlySpan<byte> content)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);

            using (var stream = new FileStream(
                path,
                new FileStreamOptions
                {
                    Mode = FileMode.Create,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    Options = FileOptions.WriteThrough
                }))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            EnsureOwnerReadWrite(path);
        }

        /// <summary>Writes UTF-8 text to a file and restricts the file to owner access on Unix.</summary>
        /// <param name="path">The destination file path.</param>
        /// <param name="content">The text to write.</param>
        /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
        /// <exception cref="IOException">The file could not be written.</exception>
        /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
        public static void WriteAllText(string path, string content)
        {
            ArgumentNullException.ThrowIfNull(content);
            WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(content));
        }

        /// <summary>Creates a directory and restricts it to owner access on Unix.</summary>
        /// <param name="path">The directory path to create.</param>
        /// <returns>The same directory path that was created.</returns>
        /// <exception cref="ArgumentException"><paramref name="path"/> is empty or whitespace.</exception>
        /// <exception cref="IOException">The directory could not be created.</exception>
        /// <exception cref="UnauthorizedAccessException">The directory cannot be created.</exception>
        public static string CreateOwnerOnlyDirectory(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            Directory.CreateDirectory(path);
            EnsureOwnerOnly(path);
            return path;
        }

        /// <summary>Tries to restrict a directory to owner read, write, and execute access on Unix.</summary>
        /// <param name="path">The directory path to protect.</param>
        public static void EnsureOwnerOnly(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                File.SetUnixFileMode(
                    path,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (PlatformNotSupportedException)
            {
            }
        }

        /// <summary>Tries to restrict a file to owner read and write access on Unix.</summary>
        /// <param name="path">The file path to protect.</param>
        public static void EnsureOwnerReadWrite(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            try
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (PlatformNotSupportedException)
            {
            }
        }
    }
}
