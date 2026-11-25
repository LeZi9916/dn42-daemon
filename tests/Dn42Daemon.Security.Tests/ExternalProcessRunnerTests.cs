using Dn42Daemon.Security.Processes;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for external process runner.
    /// </summary>
    public sealed class ExternalProcessRunnerTests
    {
        /// <summary>
        /// Captures standard output and exit code.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task CapturesStandardOutputAndExitCode()
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "The process tests use cmd.exe.");

            var result = await new ExternalProcessRunner().RunAsync(
                "cmd.exe",
                ["/c", "echo", "hello"],
                null,
                TimeSpan.FromSeconds(10),
                null,
                CancellationToken.None);

            Assert.True(result.Started);
            Assert.Equal(0, result.ExitCode);
            Assert.True(result.Succeeded);
            Assert.Contains("hello", result.GetStandardOutputText(), StringComparison.OrdinalIgnoreCase);
            Assert.False(result.TimedOut);
        }

        /// <summary>
        /// Writes standard input and captures output.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task WritesStandardInputAndCapturesOutput()
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "The process tests use cmd.exe.");

            var result = await new ExternalProcessRunner().RunAsync(
                "cmd.exe",
                ["/c", "findstr", "hello"],
                Encoding.UTF8.GetBytes("hello dn42\nother line\n"),
                TimeSpan.FromSeconds(10),
                null,
                CancellationToken.None);

            Assert.True(result.Started);
            Assert.Equal(0, result.ExitCode);
            Assert.Contains("hello dn42", result.GetStandardOutputText(), StringComparison.Ordinal);
        }

        /// <summary>
        /// Reports non zero exit code.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReportsNonZeroExitCode()
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "The process tests use cmd.exe.");

            var result = await new ExternalProcessRunner().RunAsync(
                "cmd.exe",
                ["/c", "exit", "7"],
                null,
                TimeSpan.FromSeconds(10),
                null,
                CancellationToken.None);

            Assert.True(result.Started);
            Assert.Equal(7, result.ExitCode);
            Assert.False(result.Succeeded);
        }

        /// <summary>
        /// Missing tool reports start failure.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task MissingToolReportsStartFailure()
        {
            var result = await new ExternalProcessRunner().RunAsync(
                "dn42-no-such-tool-" + Guid.NewGuid().ToString("N"),
                [],
                null,
                TimeSpan.FromSeconds(5),
                null,
                CancellationToken.None);

            Assert.False(result.Started);
            Assert.False(result.Succeeded);
            Assert.Equal(-1, result.ExitCode);
        }

        /// <summary>
        /// Timeout kills process and reports timed out.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task TimeoutKillsProcessAndReportsTimedOut()
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "The process tests use cmd.exe.");

            var result = await new ExternalProcessRunner().RunAsync(
                "cmd.exe",
                ["/c", "ping", "-n", "10", "127.0.0.1"],
                null,
                TimeSpan.FromMilliseconds(250),
                null,
                CancellationToken.None);

            Assert.True(result.Started);
            Assert.True(result.TimedOut);
            Assert.False(result.Succeeded);
        }
    }
}
