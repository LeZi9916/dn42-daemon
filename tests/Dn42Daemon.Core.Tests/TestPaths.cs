namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Provides the test paths implementation used by tests.
    /// </summary>
    public static class TestPaths
    {
        /// <summary>
        /// Gets the refs root.
        /// </summary>
        public static string RefsRoot
        {
            get
            {
                var current = new DirectoryInfo(AppContext.BaseDirectory);
                while (current is not null)
                {
                    var candidate = Path.Combine(current.FullName, "refs");
                    if (Directory.Exists(candidate))
                    {
                        return candidate;
                    }

                    current = current.Parent;
                }

                throw new DirectoryNotFoundException("Could not locate the repository refs directory.");
            }
        }
    }
}
