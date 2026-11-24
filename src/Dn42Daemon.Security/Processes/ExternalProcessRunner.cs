using System.Diagnostics;

namespace Dn42Daemon.Security.Processes
{
    /// <summary>
    /// Default <see cref="IExternalProcessRunner"/> implementation. Standard output and standard
    /// error are captured as raw bytes, each stream is bounded, and the process tree is terminated
    /// when the timeout elapses.
    /// </summary>
    public sealed class ExternalProcessRunner : IExternalProcessRunner
    {
        private const int MaxCapturedBytesPerStream = 1_048_576;

        public async Task<ExternalProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            ReadOnlyMemory<byte>? standardInput,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            ArgumentNullException.ThrowIfNull(arguments);

            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                startInfo.WorkingDirectory = workingDirectory;
            }

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            var startedAt = Stopwatch.GetTimestamp();

            try
            {
                if (!process.Start())
                {
                    return ExternalProcessResult.StartFailed(Stopwatch.GetElapsedTime(startedAt));
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return ExternalProcessResult.StartFailed(Stopwatch.GetElapsedTime(startedAt));
            }
            catch (InvalidOperationException)
            {
                return ExternalProcessResult.StartFailed(Stopwatch.GetElapsedTime(startedAt));
            }

            var outputTask = ReadBoundedAsync(process.StandardOutput.BaseStream);
            var errorTask = ReadBoundedAsync(process.StandardError.BaseStream);
            var inputTask = WriteInputAsync(process, standardInput, cancellationToken);

            var timedOut = false;
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeout);

            try
            {
                await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                timedOut = true;
                TryKill(process);
                await WaitForExitAfterKillAsync(process).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                throw;
            }

            var output = await AwaitCaptureAsync(outputTask).ConfigureAwait(false);
            var error = await AwaitCaptureAsync(errorTask).ConfigureAwait(false);
            await AwaitInputAsync(inputTask).ConfigureAwait(false);

            var exitCode = -1;
            if (!timedOut)
            {
                try
                {
                    exitCode = process.ExitCode;
                }
                catch (InvalidOperationException)
                {
                    exitCode = -1;
                }
            }

            return new ExternalProcessResult
            {
                Started = true,
                ExitCode = exitCode,
                StandardOutput = output.Data,
                StandardError = System.Text.Encoding.UTF8.GetString(error.Data),
                TimedOut = timedOut,
                OutputTruncated = output.Truncated || error.Truncated,
                Duration = Stopwatch.GetElapsedTime(startedAt)
            };
        }

        private static async Task WriteInputAsync(
            Process process,
            ReadOnlyMemory<byte>? standardInput,
            CancellationToken cancellationToken)
        {
            try
            {
                if (standardInput is { } input && input.Length > 0)
                {
                    await process.StandardInput.BaseStream
                        .WriteAsync(input, cancellationToken)
                        .ConfigureAwait(false);
                    await process.StandardInput.BaseStream
                        .FlushAsync(cancellationToken)
                        .ConfigureAwait(false);
                }

                process.StandardInput.Close();
            }
            catch (IOException)
            {
                TryCloseStandardInput(process);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (OperationCanceledException)
            {
                TryCloseStandardInput(process);
                throw;
            }
        }

        private static void TryCloseStandardInput(Process process)
        {
            try
            {
                process.StandardInput.Close();
            }
            catch (IOException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static async Task<(byte[] Data, bool Truncated)> ReadBoundedAsync(Stream stream)
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            var truncated = false;

            while (true)
            {
                int read;
                try
                {
                    read = await stream.ReadAsync(chunk.AsMemory()).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                if (read == 0)
                {
                    break;
                }

                if (buffer.Length < MaxCapturedBytesPerStream)
                {
                    var remaining = MaxCapturedBytesPerStream - (int)buffer.Length;
                    if (read <= remaining)
                    {
                        buffer.Write(chunk, 0, read);
                    }
                    else
                    {
                        buffer.Write(chunk, 0, remaining);
                        truncated = true;
                    }
                }
                else
                {
                    truncated = true;
                }
            }

            return (buffer.ToArray(), truncated);
        }

        private static async Task<(byte[] Data, bool Truncated)> AwaitCaptureAsync(
            Task<(byte[] Data, bool Truncated)> capture)
        {
            try
            {
                return await capture.ConfigureAwait(false);
            }
            catch (IOException)
            {
                return ([], false);
            }
        }

        private static async Task AwaitInputAsync(Task input)
        {
            try
            {
                await input.ConfigureAwait(false);
            }
            catch (IOException)
            {
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static async Task WaitForExitAfterKillAsync(Process process)
        {
            try
            {
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
            }
        }

        private static void TryKill(Process process)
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
            catch (NotSupportedException)
            {
            }
        }
    }
}
