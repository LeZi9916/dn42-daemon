namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Short-lived temporary directory. The short name keeps the gpg-agent socket path within the
    /// Windows path limit.
    /// </summary>
    public sealed class TestDirectory : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the TestDirectory class.
        /// </summary>
        /// <param name="prefix">The prefix.</param>
        public TestDirectory(string prefix = "d42t")
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                prefix + "-" + Guid.NewGuid().ToString("N")[..8]);

            Directory.CreateDirectory(Path);
        }

        /// <summary>
        /// Gets the path.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Gets path.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The resulting string.</returns>
        public string GetPath(string name)
        {
            return System.IO.Path.Combine(Path, name);
        }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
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
