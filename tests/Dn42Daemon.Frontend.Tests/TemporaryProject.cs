namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Provides the temporary project implementation used by tests.
    /// </summary>
    internal sealed class TemporaryProject : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the TemporaryProject class.
        /// </summary>
        public TemporaryProject()
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "dn42-daemon-frontend-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        /// <summary>
        /// Gets the root.
        /// </summary>
        public string Root { get; }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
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
