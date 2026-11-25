using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class ManifestSecretTests
    {
        private const string SecretId = "wg0-key";
        private const string SecretValue = "c2VjcmV0LXZhbHVlLWZvci13ZzA=";

        [Fact]
        public void WireGuardTunnelWithoutAnySecretValueIsRejected()
        {
            var snapshot = CreateSnapshot();

            var exception = Assert.Throws<SecretValueMissingException>(
                () => ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null, new StubValueSource(), new ManifestOptions()));

            Assert.Contains(SecretId, exception.SecretIds);
            Assert.Contains("网络资源", exception.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void LocalValueProducesDescriptorAndUpload()
        {
            var snapshot = CreateSnapshot();
            var vault = new StubValueSource().With(SecretId, SecretValue);

            var result = ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null, vault, new ManifestOptions());

            var descriptor = Assert.Single(result.Manifest.Resources.Secrets);
            Assert.Equal(SecretId, descriptor.Id);
            Assert.Equal(ContentHash.Sha256Hex(SecretValue), descriptor.Sha256);
            Assert.Equal(SecretValue, result.Manifest.SecretValues[SecretId]);
            Assert.Equal(1, result.SecretCount);
            Assert.Equal(1, result.SecretUploadCount);
            Assert.Empty(result.Warnings);
        }

        [Fact]
        public void RemoteSecretWithSameHashIsNotUploadedAgain()
        {
            var snapshot = CreateSnapshot();
            var vault = new StubValueSource().With(SecretId, SecretValue);
            var remote = new StateSnapshot
            {
                NodeName = "n1",
                CurrentGeneration = 3,
                CurrentGenerationId = "gen-3",
                Resources = new DesiredResources
                {
                    Secrets =
                    [
                        new SecretDescriptor
                        {
                            Id = SecretId,
                            Label = SecretId,
                            Sha256 = ContentHash.Sha256Hex(SecretValue)
                        }
                    ]
                }
            };

            var result = ApplyManifestBuilder.Build(snapshot, "n1", remote, vault, new ManifestOptions());

            Assert.Single(result.Manifest.Resources.Secrets);
            Assert.Empty(result.Manifest.SecretValues);
            Assert.Equal(1, result.SecretCount);
            Assert.Equal(0, result.SecretUploadCount);
            Assert.Equal(3, result.Manifest.BaseGeneration);
        }

        [Fact]
        public void RemoteOnlySecretIsKeptWithWarning()
        {
            var snapshot = CreateSnapshot();
            var remoteSecret = new SecretDescriptor
            {
                Id = SecretId,
                Label = SecretId,
                Sha256 = ContentHash.Sha256Hex("stored-on-the-node")
            };
            var remote = new StateSnapshot
            {
                NodeName = "n1",
                CurrentGeneration = 2,
                CurrentGenerationId = "gen-2",
                Resources = new DesiredResources { Secrets = [remoteSecret] }
            };

            var result = ApplyManifestBuilder.Build(snapshot, "n1", remote, new StubValueSource(), new ManifestOptions());

            var descriptor = Assert.Single(result.Manifest.Resources.Secrets);
            Assert.Equal(remoteSecret.Sha256, descriptor.Sha256);
            Assert.Empty(result.Manifest.SecretValues);
            Assert.Contains(result.Warnings, static warning => warning.Contains("沿用节点上已有的密钥", StringComparison.Ordinal));
        }

        [Fact]
        public void ManifestOptionsArePassedThrough()
        {
            var snapshot = CreateSnapshot();
            var vault = new StubValueSource().With(SecretId, SecretValue);
            var options = new ManifestOptions { CommitConfirmSeconds = 90, AllowDangerous = true };

            var result = ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null, vault, options);

            Assert.Equal(90, result.Manifest.Options.CommitConfirmSeconds);
            Assert.True(result.Manifest.Options.AllowDangerous);
        }

        private static ProjectSnapshot CreateSnapshot()
        {
            return new ProjectSnapshot
            {
                Project = new ProjectDefinition { Name = "demo", Nodes = ["n1"] },
                GlobalBlocks = new BirdBlockSet(),
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["n1"] = new BirdBlockSet
                    {
                        Blocks =
                        [
                            new BirdBlockDefinition
                            {
                                Id = "node.id",
                                Title = "节点身份",
                                Kind = BirdBlockKind.Defines,
                                Order = 10,
                                Enabled = true,
                                Content = "define OWNIP = 172.20.0.1;\n"
                            }
                        ]
                    }
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["n1"] = new NodeConfiguration
                    {
                        Name = "n1",
                        Tunnels =
                        [
                            new TunnelDesired
                            {
                                Id = "wg0",
                                Name = "wg0",
                                Kind = TunnelKind.WireGuard,
                                DesiredState = DesiredPresence.Up,
                                Addresses = ["172.20.0.2/32"],
                                WireGuard = new WireGuardSettings
                                {
                                    ListenPort = 51820,
                                    PrivateKeyRef = SecretId,
                                    Peers = []
                                }
                            }
                        ]
                    }
                }
            };
        }

        private sealed class StubValueSource : ISecureValueSource
        {
            private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

            public StubValueSource With(string id, string value)
            {
                _values[id] = value;
                return this;
            }

            public bool TryGet(string nodeName, string secretId, out string value)
            {
                return _values.TryGetValue(secretId, out value!);
            }
        }
    }
}
