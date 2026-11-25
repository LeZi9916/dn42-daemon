namespace Dn42Daemon.Security.Processes
{
    /// <summary>
    /// Abstraction over starting an external process without a shell. Implementations must pass
    /// arguments verbatim, enforce a timeout, bound captured output and never use shell expansion.
    /// </summary>
    public interface IExternalProcessRunner
    {
        /// <summary>
        /// Runs a process and returns its captured result. A process that cannot be started is
        /// reported with <see cref="ExternalProcessResult.Started"/> set to <see langword="false"/>.
        /// </summary>
        /// <param name="fileName">Absolute path or executable name of the tool.</param>
        /// <param name="arguments">Arguments passed verbatim through the process argument list.</param>
        /// <param name="standardInput">Optional bytes written to standard input before it is closed.</param>
        /// <param name="timeout">Maximum run time before the process tree is terminated.</param>
        /// <param name="workingDirectory">Optional working directory.</param>
        /// <param name="cancellationToken">Caller cancellation token.</param>
        /// <returns>A task that completes with the captured process result.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<ExternalProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            ReadOnlyMemory<byte>? standardInput,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken);
    }
}
