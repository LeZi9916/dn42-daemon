using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for audit log.
    /// </summary>
    public sealed class AuditLogTests
    {
        /// <summary>
        /// Appends hash chain and detects tampering.
        /// </summary>
        [Fact]
        public void AppendsHashChainAndDetectsTampering()
        {
            var root = CreateTempDirectory();
            try
            {
                var audit = new AuditLog(root);
                for (var i = 0; i < 3; i++)
                {
                    audit.Append(Entry($"request-{i}", i));
                }

                var valid = audit.VerifyChain();
                Assert.True(valid.Valid, valid.Error);
                Assert.Equal(3, valid.Count);

                var entries = audit.Read(DateTimeOffset.UtcNow, 10);
                Assert.Equal(3, entries.Count);
                Assert.Equal("request-2", entries[0].RequestId);
                Assert.All(entries, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Hash)));

                var path = Directory.GetFiles(Path.Combine(root, "audit"), "audit-*.jsonl").Single();
                var lines = File.ReadAllLines(path);
                lines[1] = lines[1].Replace("\"succeeded\"", "\"tampered\"", StringComparison.Ordinal);
                File.WriteAllLines(path, lines);

                var invalid = audit.VerifyChain();
                Assert.False(invalid.Valid);
                Assert.NotNull(invalid.Error);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Performs entry.
        /// </summary>
        /// <param name="requestId">The request id.</param>
        /// <param name="generation">The generation.</param>
        /// <returns>The computed result.</returns>
        private static AuditEntry Entry(string requestId, int generation)
        {
            return new AuditEntry
            {
                Timestamp = DateTimeOffset.UtcNow.AddSeconds(generation),
                Actor = "tester",
                AuthMethod = "session",
                RequestId = requestId,
                OperationId = requestId,
                NodeName = "cn1",
                Action = "test",
                BaseGeneration = generation,
                TargetGeneration = generation + 1,
                ChangedFiles = 1,
                ChangedResources = 1,
                Result = "succeeded",
                DurationMilliseconds = 1
            };
        }

        /// <summary>
        /// Creates temp directory.
        /// </summary>
        /// <returns>The resulting string.</returns>
        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-audit-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
