namespace Dn42Daemon.Frontend.Tests
{
    internal static class TestPaths
    {
        public static string RefsRoot
        {
            get
            {
                var current = new DirectoryInfo(AppContext.BaseDirectory);
                while (current is not null)
                {
                    var candidate = Path.Combine(current.FullName, "refs");
                    if (File.Exists(Path.Combine(candidate, "bird.conf")))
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
