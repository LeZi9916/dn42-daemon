using System.Text;

namespace Dn42Daemon.Security.Processes
{
    /// <summary>
    /// Result of an external process invocation. The raw standard output is captured because some
    /// tools (for example gpg --export) produce binary or ASCII-armored data.
    /// </summary>
    public sealed class ExternalProcessResult
    {
        /// <summary>
        /// Gets a value indicating whether the process was started at all.
        /// </summary>
        public bool Started { get; init; }

        /// <summary>Gets the process exit code, or -1 when no exit code was available.</summary>
        public int ExitCode { get; init; }

        /// <summary>Gets the raw bytes captured from standard output.</summary>
        public byte[] StandardOutput { get; init; } = [];

        /// <summary>Gets the text captured from standard error.</summary>
        public string StandardError { get; init; } = string.Empty;

        /// <summary>Gets a value indicating whether the process was terminated by the timeout.</summary>
        public bool TimedOut { get; init; }

        /// <summary>Gets a value indicating whether captured output exceeded the configured bound.</summary>
        public bool OutputTruncated { get; init; }

        /// <summary>Gets the elapsed time of the process invocation.</summary>
        public TimeSpan Duration { get; init; }

        /// <summary>
        /// Gets a value indicating whether the process started, exited successfully and did not time out.
        /// </summary>
        public bool Succeeded => Started && !TimedOut && ExitCode == 0;

        /// <summary>
        /// Decodes the captured standard output as UTF-8 (with replacement for invalid sequences).
        /// </summary>
        /// <returns>The standard output bytes decoded as UTF-8 with replacement for invalid sequences.</returns>
        public string GetStandardOutputText()
        {
            return Encoding.UTF8.GetString(StandardOutput);
        }

        /// <summary>Creates a result for a process that could not be started.</summary>
        /// <param name="duration">The elapsed time before the start attempt failed.</param>
        /// <returns>A failed start result.</returns>
        public static ExternalProcessResult StartFailed(TimeSpan duration)
        {
            return new ExternalProcessResult
            {
                Started = false,
                ExitCode = -1,
                Duration = duration
            };
        }
    }
}
