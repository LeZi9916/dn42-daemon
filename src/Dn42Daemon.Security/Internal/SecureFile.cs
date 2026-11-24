namespace Dn42Daemon.Security.Internal
{
    /// <summary>
    /// Helpers for writing files that contain key material or signatures. On Unix the file mode is
    /// restricted to the owner; on Windows ACLs are inherited from the containing directory, which
    /// callers create with <see cref="CreateOwnerOnlyDirectory"/>.
    /// </summary>
    internal static class SecureFile
    {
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

        public static void WriteAllText(string path, string content)
        {
            ArgumentNullException.ThrowIfNull(content);
            WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(content));
        }

        public static string CreateOwnerOnlyDirectory(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            Directory.CreateDirectory(path);
            EnsureOwnerOnly(path);
            return path;
        }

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
