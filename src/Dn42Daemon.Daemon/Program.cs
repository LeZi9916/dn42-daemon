using Dn42Daemon.Daemon.Cli;

namespace Dn42Daemon.Daemon
{
    public static class Program
    {
        public static async Task<int> Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            using var cancellationSource = new CancellationTokenSource();
            Console.CancelKeyPress += (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellationSource.Cancel();
            };

            return await CliApplication.RunAsync(args, cancellationSource.Token).ConfigureAwait(false);
        }
    }
}
