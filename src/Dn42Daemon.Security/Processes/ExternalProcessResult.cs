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

        public int ExitCode { get; init; }

        public byte[] StandardOutput { get; init; } = [];

        public string StandardError { get; init; } = string.Empty;

        public bool TimedOut { get; init; }

        public bool OutputTruncated { get; init; }

        public TimeSpan Duration { get; init; }

        /// <summary>
        /// Gets a value indicating whether the process started, exited successfully and did not time out.
        /// </summary>
        public bool Succeeded => Started && !TimedOut && ExitCode == 0;

        /// <summary>
        /// Decodes the captured standard output as UTF-8 (with replacement for invalid sequences).
        /// </summary>
        public string GetStandardOutputText()
        {
            return Encoding.UTF8.GetString(StandardOutput);
        }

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
