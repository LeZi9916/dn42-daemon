namespace Dn42Daemon.Security.Processes
{
    /// <summary>
    /// Convenience overloads for callers that do not need to feed standard input.
    /// </summary>
    public static class ExternalProcessRunnerExtensions
    {
        public static Task<ExternalProcessResult> RunAsync(
            this IExternalProcessRunner runner,
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(runner);
            return runner.RunAsync(fileName, arguments, null, timeout, null, cancellationToken);
        }

        public static Task<ExternalProcessResult> RunAsync(
            this IExternalProcessRunner runner,
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(runner);
            return runner.RunAsync(fileName, arguments, null, timeout, workingDirectory, cancellationToken);
        }
    }
}
