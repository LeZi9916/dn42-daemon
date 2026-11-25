namespace Dn42Daemon.Security.Processes
{
    /// <summary>
    /// Convenience overloads for callers that do not need to feed standard input.
    /// </summary>
    public static class ExternalProcessRunnerExtensions
    {
        /// <summary>Runs a process without standard input, working directory, or shell expansion.</summary>
        /// <param name="runner">The process runner to use.</param>
        /// <param name="fileName">The executable name or absolute path.</param>
        /// <param name="arguments">The arguments passed verbatim to the process.</param>
        /// <param name="timeout">The maximum allowed run time.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the captured process result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="runner"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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

        /// <summary>Runs a process without standard input or shell expansion.</summary>
        /// <param name="runner">The process runner to use.</param>
        /// <param name="fileName">The executable name or absolute path.</param>
        /// <param name="arguments">The arguments passed verbatim to the process.</param>
        /// <param name="timeout">The maximum allowed run time.</param>
        /// <param name="workingDirectory">The optional working directory.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the captured process result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="runner"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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
