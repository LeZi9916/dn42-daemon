namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Short-lived temporary directory. The short name keeps the gpg-agent socket path within the
    /// Windows path limit.
    /// </summary>
    public sealed class TestDirectory : IDisposable
    {
        public TestDirectory(string prefix = "d42t")
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                prefix + "-" + Guid.NewGuid().ToString("N")[..8]);

            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string GetPath(string name)
        {
            return System.IO.Path.Combine(Path, name);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
