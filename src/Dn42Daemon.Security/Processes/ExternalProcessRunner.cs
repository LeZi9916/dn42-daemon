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
        /// <summary>The maximum number of bytes retained from each captured stream.</summary>
        private const int MaxCapturedBytesPerStream = 1_048_576;

        /// <summary>
        /// Runs an external process, captures bounded output, and terminates it on timeout.
        /// </summary>
        /// <param name="fileName">The executable name or absolute path.</param>
        /// <param name="arguments">The arguments passed verbatim to the process.</param>
        /// <param name="standardInput">Optional bytes written to standard input before it is closed.</param>
        /// <param name="timeout">The maximum allowed run time.</param>
        /// <param name="workingDirectory">The optional working directory.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the captured process result.</returns>
        /// <exception cref="ArgumentException"><paramref name="fileName"/> is empty or whitespace.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="arguments"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is not positive.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled by the caller.</exception>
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

        /// <summary>Writes optional input bytes to the process and closes standard input.</summary>
        /// <param name="process">The running process.</param>
        /// <param name="standardInput">The optional bytes to write.</param>
        /// <param name="cancellationToken">The token used to cancel the write.</param>
        /// <exception cref="OperationCanceledException">The write was canceled.</exception>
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

        /// <summary>Tries to close standard input, ignoring expected process and disposal errors.</summary>
        /// <param name="process">The process whose input stream should be closed.</param>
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

        /// <summary>Reads a process output stream up to the configured capture limit.</summary>
        /// <param name="stream">The output stream to read.</param>
        /// <returns>The captured bytes and a value indicating whether data was discarded.</returns>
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

        /// <summary>Awaits a capture task and treats stream failures as empty output.</summary>
        /// <param name="capture">The capture task to await.</param>
        /// <returns>The captured bytes and truncation flag.</returns>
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

        /// <summary>Awaits the input task while ignoring expected stream and cancellation failures.</summary>
        /// <param name="input">The input task to await.</param>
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

        /// <summary>Waits for a killed process to exit.</summary>
        /// <param name="process">The process that was killed.</param>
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

        /// <summary>Tries to kill a process tree, ignoring expected platform and state errors.</summary>
        /// <param name="process">The process to kill.</param>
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
