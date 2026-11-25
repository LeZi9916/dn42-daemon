using System.Diagnostics;
using System.Text;

namespace Dn42Daemon.Core.Process
{
    /// <summary>
    /// Represents the Process result.
    /// </summary>
    public sealed class ProcessResult
    {
        /// <summary>
        /// Gets or initializes the exit code.
        /// </summary>
        public int ExitCode { get; init; }

        /// <summary>
        /// Gets or initializes the standard output.
        /// </summary>
        public string StandardOutput { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the standard error.
        /// </summary>
        public string StandardError { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the timed out.
        /// </summary>
        public bool TimedOut { get; init; }

        /// <summary>
        /// Gets or initializes the output truncated.
        /// </summary>
        public bool OutputTruncated { get; init; }

        /// <summary>
        /// Gets or initializes the duration.
        /// </summary>
        public TimeSpan Duration { get; init; }
    }

    /// <summary>
    /// Defines the contract for iprocess runner.
    /// </summary>
    public interface IProcessRunner
    {
        /// <summary>
        /// Runs the process result.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// Represents the Process runner.
    /// </summary>
    public sealed class ProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Defines the max output characters constant.
        /// </summary>
        private const int MaxOutputCharacters = 1_048_576;

        /// <summary>
        /// Runs the process runner.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public async Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            ArgumentNullException.ThrowIfNull(arguments);

            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false)
            };

            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                startInfo.WorkingDirectory = workingDirectory;
            }

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new System.Diagnostics.Process { StartInfo = startInfo };
            var startedAt = Stopwatch.GetTimestamp();
            if (!process.Start())
            {
                throw new InvalidOperationException($"Unable to start process '{fileName}'.");
            }

            var stdoutTask = ReadBoundedAsync(process.StandardOutput);
            var stderrTask = ReadBoundedAsync(process.StandardError);
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);
            var timedOut = false;

            try
            {
                await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                timedOut = true;
                TryKill(process);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                throw;
            }

            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            var duration = Stopwatch.GetElapsedTime(startedAt);

            return new ProcessResult
            {
                ExitCode = timedOut ? -1 : process.ExitCode,
                StandardOutput = stdout.Content,
                StandardError = stderr.Content,
                TimedOut = timedOut,
                OutputTruncated = stdout.Truncated || stderr.Truncated,
                Duration = duration
            };
        }

        /// <summary>
        /// Reads text from the specified reader up to a bounded length.
        /// </summary>
        /// <param name="reader">The reader that supplies the captured output.</param>
        /// <returns>The captured content and a value indicating whether it was truncated.</returns>
        private static async Task<(string Content, bool Truncated)> ReadBoundedAsync(StreamReader reader)
        {
            var builder = new StringBuilder();
            var buffer = new char[4096];
            var truncated = false;
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (builder.Length < MaxOutputCharacters)
                {
                    var remaining = MaxOutputCharacters - builder.Length;
                    builder.Append(buffer, 0, Math.Min(remaining, read));
                }
                else
                {
                    truncated = true;
                }
            }

            return (builder.ToString(), truncated);
        }

        /// <summary>
        /// Attempts to kill.
        /// </summary>
        /// <param name="process">The process.</param>
        private static void TryKill(System.Diagnostics.Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }
            catch (System.ComponentModel.Win32Exception)
            {
            }
        }
    }
}
