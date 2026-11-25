namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Provides the tunnel test directory implementation used by tests.
    /// </summary>
    internal sealed class TunnelTestDirectory : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the TunnelTestDirectory class.
        /// </summary>
        public TunnelTestDirectory()
        {
            Path = System.IO.Path.Combine(
                AppContext.BaseDirectory,
                "tunnel-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        /// <summary>
        /// Gets the path.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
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
