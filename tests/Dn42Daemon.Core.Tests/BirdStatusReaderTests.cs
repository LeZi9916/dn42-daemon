using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for bird status reader.
    /// </summary>
    public sealed class BirdStatusReaderTests
    {
        /// <summary>
        /// Read status parses common fields.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReadStatusParsesCommonFields()
        {
            var runner = new StatusTestRunner("""
                BIRD 2.15.1 ready.
                Router ID is 172.22.137.97
                Current server time is 2026-01-01 00:00:00
                Last reconfiguration on 2025-12-31 23:59:00
                Daemon is up and running
                """);
            var reader = new BirdStatusReader(runner, "/usr/sbin/birdc", null, TimeSpan.FromSeconds(1));

            var response = await reader.ReadStatusAsync(TestContext.Current.CancellationToken);

            Assert.Contains("BIRD 2.15.1", response.Status.Version, StringComparison.Ordinal);
            Assert.Equal("172.22.137.97", response.Status.RouterId);
            Assert.Contains("2026-01-01", response.Status.ServerTime, StringComparison.Ordinal);
            Assert.Contains("up and running", response.Status.Uptime, StringComparison.Ordinal);
        }

        /// <summary>
        /// Read protocols parses rows.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReadProtocolsParsesRows()
        {
            var runner = new StatusTestRunner("""
                BIRD 2.15.1 ready.
                Name       Proto      Table      State  Since                    Info
                device1    Device     ---        up     2026-01-01 00:00:00
                kernel1    Kernel     master4    up     2026-01-01 00:00:00
                """);
            var reader = new BirdStatusReader(runner, "/usr/sbin/birdc", null, TimeSpan.FromSeconds(1));

            var response = await reader.ReadProtocolsAsync(false, null, TestContext.Current.CancellationToken);
            Assert.Equal(2, response.Protocols.Count);
            Assert.Equal("device1", response.Protocols[0].Name);
            Assert.Equal("Device", response.Protocols[0].Proto);
            Assert.Equal("up", response.Protocols[0].State);
        }

        /// <summary>
        /// Read routes limits rows.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReadRoutesLimitsRows()
        {
            var runner = new StatusTestRunner("""
                BIRD 2.15.1 ready.
                Table dn42_route_v4:
                172.22.137.96/28 unicast 2026-01-01 00:00:00 100 172.22.137.97 AS4242423377
                172.23.41.80/28 unicast 2026-01-01 00:00:00 100 172.22.137.97 AS4242423377
                """);
            var reader = new BirdStatusReader(runner, "/usr/sbin/birdc", null, TimeSpan.FromSeconds(1));

            var response = await reader.ReadRoutesAsync(
                new BirdRoutesRequest { Table = "dn42_route_v4", Limit = 1 },
                TestContext.Current.CancellationToken);

            Assert.Single(response.Routes);
            Assert.True(response.Truncated);
            Assert.Equal("172.22.137.96/28", response.Routes[0].Prefix);
        }

        /// <summary>
        /// Provides the status test runner implementation used by tests.
        /// </summary>
        private sealed class StatusTestRunner : IProcessRunner
        {
            /// <summary>
            /// Stores the _output value used by tests.
            /// </summary>
            private readonly string _output;

            /// <summary>
            /// Initializes a new instance of the StatusTestRunner class.
            /// </summary>
            /// <param name="output">The output.</param>
            public StatusTestRunner(string output)
            {
                _output = output;
            }

            /// <summary>
            /// Performs run async.
            /// </summary>
            /// <param name="fileName">The file name.</param>
            /// <param name="arguments">The arguments.</param>
            /// <param name="timeout">The timeout.</param>
            /// <param name="workingDirectory">The working directory.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public Task<ProcessResult> RunAsync(
                string fileName,
                IReadOnlyList<string> arguments,
                TimeSpan timeout,
                string? workingDirectory,
                CancellationToken cancellationToken)
            {
                return Task.FromResult(new ProcessResult
                {
                    ExitCode = 0,
                    StandardOutput = _output
                });
            }
        }
    }
}
