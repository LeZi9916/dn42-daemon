using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Daemon.Configuration;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Contains unit tests for daemon config loader.
    /// </summary>
    public sealed class DaemonConfigLoaderTests
    {
        /// <summary>
        /// Non loopback listen requires allowed cidr.
        /// </summary>
        [Fact]
        public void NonLoopbackListenRequiresAllowedCidr()
        {
            var config = new DaemonConfiguration
            {
                NodeName = "cn1",
                Listen = ["http://0.0.0.0:8787"],
                AllowedCidrs = []
            };

            Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
        }

        /// <summary>
        /// Audit anchor requires endpoint when enabled.
        /// </summary>
        [Fact]
        public void AuditAnchorRequiresEndpointWhenEnabled()
        {
            var config = new DaemonConfiguration
            {
                NodeName = "cn1",
                AuditAnchor = new AuditAnchorOptions { Enabled = true, Endpoint = null }
            };

            Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
        }

        /// <summary>
        /// Valid loopback config loads.
        /// </summary>
        [Fact]
        public void ValidLoopbackConfigLoads()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"), "daemon.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var config = new DaemonConfiguration
            {
                NodeName = "cn1",
                Storage = new StorageOptions { Root = Path.GetDirectoryName(path)! }
            };
            var typeInfo = Dn42JsonContext.Default.GetTypeInfo(typeof(DaemonConfiguration)) as JsonTypeInfo<DaemonConfiguration>
                ?? throw new InvalidOperationException();
            File.WriteAllText(path, JsonSerializer.Serialize(config, typeInfo));

            try
            {
                var loaded = DaemonConfigLoader.Load(path);
                Assert.Equal("cn1", loaded.NodeName);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
            }
        }
        /// <summary>
        /// Minimal hand written config gets section defaults.
        /// </summary>
        [Fact]
        public void MinimalHandWrittenConfigGetsSectionDefaults()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"), "daemon.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Only the required fields plus a loopback listen: every section is omitted.
            File.WriteAllText(
                path,
                """
                {
                  "schemaVersion": 1,
                  "nodeName": "cn1",
                  "listen": ["http://127.0.0.1:8787"]
                }
                """);

            try
            {
                var loaded = DaemonConfigLoader.Load(path);

                Assert.Equal("cn1", loaded.NodeName);
                Assert.NotNull(loaded.Storage);
                Assert.NotNull(loaded.Bird);
                Assert.NotNull(loaded.Network);
                Assert.NotNull(loaded.Security);
                Assert.NotNull(loaded.AuditAnchor);
                Assert.NotNull(loaded.Tools);
                Assert.NotNull(loaded.Logging);
                Assert.False(loaded.AuditAnchor.Enabled);
                Assert.Equal("/etc/bird", loaded.Bird.Root);
                Assert.Equal("ifup", loaded.Tools.IfUpBinary);
                Assert.Equal(2, loaded.AllowedCidrs.Count);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
            }
        }

        /// <summary>
        /// Partial nested section fails validation instead of throwing null reference.
        /// </summary>
        [Fact]
        public void PartialNestedSectionFailsValidationInsteadOfThrowingNullReference()
        {
            // Known limitation: the source generator binds init-only properties like a constructor, so
            // a section that is present but incomplete loses that section's own defaults. The loader
            // must still fail with a clear validation error rather than a NullReferenceException.
            var config = DaemonConfigLoader.Normalize(JsonSerializer.Deserialize(
                """{"schemaVersion":1,"nodeName":"cn1","bird":{}}""",
                Dn42JsonContext.Default.DaemonConfiguration)!);

            var exception = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
            Assert.Contains("bird.configFile", exception.Message, StringComparison.Ordinal);
        }
    }
}
