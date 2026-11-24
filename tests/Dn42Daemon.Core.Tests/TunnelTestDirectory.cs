namespace Dn42Daemon.Core.Tests
{
    internal sealed class TunnelTestDirectory : IDisposable
    {
        public TunnelTestDirectory()
        {
            Path = System.IO.Path.Combine(
                AppContext.BaseDirectory,
                "tunnel-tests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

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
