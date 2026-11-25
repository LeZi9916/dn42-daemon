using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for manifest secret.
    /// </summary>
    public sealed class ManifestSecretTests
    {
        /// <summary>
        /// Defines the SecretId value used by tests.
        /// </summary>
        private const string SecretId = "wg0-key";
        /// <summary>
        /// Defines the SecretValue value used by tests.
        /// </summary>
        private const string SecretValue = "c2VjcmV0LXZhbHVlLWZvci13ZzA=";

        /// <summary>
        /// Wire guard tunnel without any secret value is rejected.
        /// </summary>
        [Fact]
        public void WireGuardTunnelWithoutAnySecretValueIsRejected()
        {
            var snapshot = CreateSnapshot();

            var exception = Assert.Throws<SecretValueMissingException>(
                () => ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null, new StubValueSource(), new ManifestOptions()));

            Assert.Contains(SecretId, exception.SecretIds);
            Assert.Contains("网络资源", exception.Message, StringComparison.Ordinal);
        }

        /// <summary>
        /// Local value produces descriptor and upload.
        /// </summary>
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

        /// <summary>
        /// Remote secret with same hash is not uploaded again.
        /// </summary>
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

        /// <summary>
        /// Remote only secret is kept with warning.
        /// </summary>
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

        /// <summary>
        /// Manifest options are passed through.
        /// </summary>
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

        /// <summary>
        /// Creates snapshot.
        /// </summary>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Provides the stub value source implementation used by tests.
        /// </summary>
        private sealed class StubValueSource : ISecureValueSource
        {
            /// <summary>
            /// Stores the _values value used by tests.
            /// </summary>
            private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

            /// <summary>
            /// Performs with.
            /// </summary>
            /// <param name="id">The id.</param>
            /// <param name="value">The value.</param>
            /// <returns>The computed result.</returns>
            public StubValueSource With(string id, string value)
            {
                _values[id] = value;
                return this;
            }

            /// <summary>
            /// Performs try get.
            /// </summary>
            /// <param name="nodeName">The node name.</param>
            /// <param name="secretId">The secret id.</param>
            /// <param name="value">Receives the value.</param>
            /// <returns>True if the condition is satisfied; otherwise, false.</returns>
            public bool TryGet(string nodeName, string secretId, out string value)
            {
                return _values.TryGetValue(secretId, out value!);
            }
        }
    }
}
