using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Daemon.Configuration;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    public sealed class DaemonConfigLoaderTests
    {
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
    }
}
