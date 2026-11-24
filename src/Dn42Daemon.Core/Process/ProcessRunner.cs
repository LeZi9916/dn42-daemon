using System.Diagnostics;
using System.Text;

namespace Dn42Daemon.Core.Process
{
    public sealed class ProcessResult
    {
        public int ExitCode { get; init; }

        public string StandardOutput { get; init; } = string.Empty;

        public string StandardError { get; init; } = string.Empty;

        public bool TimedOut { get; init; }

        public bool OutputTruncated { get; init; }

        public TimeSpan Duration { get; init; }
    }

    public interface IProcessRunner
    {
        Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken);
    }

    public sealed class ProcessRunner : IProcessRunner
    {
        private const int MaxOutputCharacters = 1_048_576;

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
