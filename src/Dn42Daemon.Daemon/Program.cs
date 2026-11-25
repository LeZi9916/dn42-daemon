using Dn42Daemon.Daemon.Cli;

namespace Dn42Daemon.Daemon
{
    /// <summary>
    /// Provides the daemon executable entry point.
    /// </summary>
    public static class Program
    {
        /// <summary>
        /// Runs the daemon command-line application.
        /// </summary>
        /// <param name="args">The command-line arguments.</param>
        /// <returns>The process exit code.</returns>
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
