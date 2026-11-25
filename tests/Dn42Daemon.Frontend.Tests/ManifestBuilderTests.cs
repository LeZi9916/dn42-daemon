using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for manifest builder.
    /// </summary>
    public sealed class ManifestBuilderTests
    {
        /// <summary>
        /// Build merges scopes and resolves node overrides.
        /// </summary>
        [Fact]
        public void BuildMergesScopesAndResolvesNodeOverrides()
        {
            var snapshot = CreateSnapshot();

            var result = ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null, requestId: "req-1");

            Assert.Equal("n1", result.Manifest.NodeName);
            Assert.Equal("req-1", result.Manifest.RequestId);
            Assert.Equal(0, result.Manifest.BaseGeneration);
            Assert.Equal(5, result.BlockCount);
            Assert.Equal(2, result.NodeBlockCount);
            Assert.Equal(1, result.AssetCount);
            Assert.Equal(6, result.DesiredBlobCount);
            Assert.Equal(6, result.UploadedBlobCount);
            Assert.Equal(6, result.Manifest.Blobs.Count);
            Assert.False(result.RemoteStateAvailable);

            var globalDefines = result.Manifest.Bird.Blocks.Single(
                static block => string.Equals(block.Id, "global.defines", StringComparison.Ordinal));
            Assert.Equal(BirdBlockScope.Global, globalDefines.Scope);
            Assert.Equal(BirdBlockKind.Defines, globalDefines.Kind);
            Assert.Equal(10, globalDefines.Order);

            var nodePeer = result.Manifest.Bird.Blocks.Single(
                static block => string.Equals(block.Id, "node.peer", StringComparison.Ordinal));
            Assert.Equal(BirdBlockScope.Node, nodePeer.Scope);
            Assert.Equal("global.tables", nodePeer.ReplacesGlobalBlockId);
            Assert.Equal(15, nodePeer.Order);
            Assert.True(nodePeer.Enabled);

            var disabledNodeBlock = result.Manifest.Bird.Blocks.Single(
                static block => string.Equals(block.Id, "node.disabled", StringComparison.Ordinal));
            Assert.False(disabledNodeBlock.Enabled);

            Assert.Contains("global.defines", result.Manifest.Bird.DisabledGlobalBlockIds);
            Assert.Single(result.Manifest.Bird.Assets);
            Assert.Equal("filters/assets1.conf", result.Manifest.Bird.Assets[0].Path);
            Assert.Single(result.Manifest.Resources.Interfaces);
            Assert.Single(result.Manifest.Resources.Tunnels);
            Assert.All(result.Manifest.Bird.Blocks, static block => Assert.Equal(64, block.Sha256.Length));
            Assert.All(result.Manifest.Blobs.Keys, static hash => Assert.Equal(64, hash.Length));
        }

        /// <summary>
        /// Build includes only missing blobs when remote state is available.
        /// </summary>
        [Fact]
        public void BuildIncludesOnlyMissingBlobsWhenRemoteStateIsAvailable()
        {
            var snapshot = CreateSnapshot();
            var full = ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null, requestId: "full");
            var globalHash = full.Manifest.Bird.Blocks
                .Single(static block => string.Equals(block.Id, "global.defines", StringComparison.Ordinal))
                .Sha256;
            var asset = full.Manifest.Bird.Assets[0];

            var remote = new StateSnapshot
            {
                NodeName = "n1",
                CurrentGeneration = 9,
                CurrentGenerationId = "gen-9",
                Blocks =
                [
                    new BirdBlockDescriptor
                    {
                        Id = "global.defines",
                        Scope = BirdBlockScope.Global,
                        Kind = BirdBlockKind.Defines,
                        Order = 10,
                        Enabled = true,
                        Sha256 = globalHash,
                        Size = 1
                    }
                ],
                Assets =
                [
                    new BirdAssetDescriptor
                    {
                        Id = asset.Id,
                        Path = asset.Path,
                        Sha256 = asset.Sha256,
                        Size = asset.Size
                    }
                ]
            };

            var incremental = ApplyManifestBuilder.Build(snapshot, "n1", remote, requestId: "inc");

            Assert.True(incremental.RemoteStateAvailable);
            Assert.Equal(9, incremental.Manifest.BaseGeneration);
            Assert.Equal(full.DesiredBlobCount, incremental.DesiredBlobCount);
            Assert.Equal(full.UploadedBlobCount - 2, incremental.UploadedBlobCount);
            Assert.Equal(full.UploadedBlobCount - 2, incremental.Manifest.Blobs.Count);
            Assert.False(incremental.Manifest.Blobs.ContainsKey(globalHash));
            Assert.False(incremental.Manifest.Blobs.ContainsKey(asset.Sha256));
            Assert.True(incremental.UploadedBytes < full.UploadedBytes);
        }

        /// <summary>
        /// Build generates request id when not provided.
        /// </summary>
        [Fact]
        public void BuildGeneratesRequestIdWhenNotProvided()
        {
            var snapshot = CreateSnapshot();

            var result = ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null);

            Assert.True(Guid.TryParseExact(result.Manifest.RequestId, "N", out _));
        }

        /// <summary>
        /// Build rejects unknown node and duplicate block ids.
        /// </summary>
        [Fact]
        public void BuildRejectsUnknownNodeAndDuplicateBlockIds()
        {
            var snapshot = CreateSnapshot();

            var missing = Assert.Throws<InvalidOperationException>(
                () => ApplyManifestBuilder.Build(snapshot, "missing", remoteState: null));
            Assert.Contains("不存在节点", missing.Message, StringComparison.Ordinal);

            var duplicate = CreateSnapshot();
            duplicate.NodeBlocks["n1"].Blocks.Add(new BirdBlockDefinition
            {
                Id = "global.defines",
                Title = "重复 ID",
                Kind = BirdBlockKind.Raw,
                Order = 99,
                Enabled = true,
                Content = "duplicate"
            });

            var error = Assert.Throws<InvalidOperationException>(
                () => ApplyManifestBuilder.Build(duplicate, "n1", remoteState: null));
            Assert.Contains("配置块 ID 重复", error.Message, StringComparison.Ordinal);
        }

        /// <summary>
        /// Creates snapshot.
        /// </summary>
        /// <returns>The computed result.</returns>
        private static ProjectSnapshot CreateSnapshot()
        {
            return new ProjectSnapshot
            {
                Project = new ProjectDefinition
                {
                    Name = "demo",
                    Nodes = ["n1"]
                },
                GlobalBlocks = new BirdBlockSet
                {
                    Blocks =
                    [
                        new BirdBlockDefinition
                        {
                            Id = "global.defines",
                            Title = "全局定义",
                            Kind = BirdBlockKind.Defines,
                            Order = 10,
                            Enabled = true,
                            Content = "define OWNAS = 4242420001;\n"
                        },
                        new BirdBlockDefinition
                        {
                            Id = "global.tables",
                            Title = "全局表",
                            Kind = BirdBlockKind.Tables,
                            Order = 20,
                            Enabled = true,
                            Content = "ipv4 table dn42_v4;\n"
                        },
                        new BirdBlockDefinition
                        {
                            Id = "global.filters",
                            Title = "全局过滤器",
                            Kind = BirdBlockKind.Filters,
                            Order = 30,
                            Enabled = true,
                            Content = "filter dn42_import { accept; }\n"
                        }
                    ]
                },
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["n1"] = new BirdBlockSet
                    {
                        Blocks =
                        [
                            new BirdBlockDefinition
                            {
                                Id = "node.peer",
                                Title = "节点 peer",
                                Kind = BirdBlockKind.Peer,
                                Order = 15,
                                Enabled = true,
                                ReplacesGlobalBlockId = "global.tables",
                                Content = "protocol bgp peer_v4 { local as 4242420001; }\n"
                            },
                            new BirdBlockDefinition
                            {
                                Id = "node.disabled",
                                Title = "停用块",
                                Kind = BirdBlockKind.Protocol,
                                Order = 40,
                                Enabled = false,
                                Content = "protocol device { }\n"
                            }
                        ],
                        DisabledGlobalBlockIds = ["global.defines"]
                    }
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["n1"] = new NodeConfiguration
                    {
                        Name = "n1",
                        Interfaces =
                        [
                            new InterfaceDesired
                            {
                                Id = "if-wg0",
                                Name = "wg0",
                                Kind = InterfaceKind.Dummy,
                                DesiredState = DesiredPresence.Up
                            }
                        ],
                        Tunnels =
                        [
                            new TunnelDesired
                            {
                                Id = "tun-gre1",
                                Name = "gre1",
                                Kind = TunnelKind.Gre,
                                DesiredState = DesiredPresence.Up,
                                Gre = new GreSettings { Local = "172.20.0.1", Remote = "172.20.0.2" }
                            }
                        ]
                    }
                },
                Assets =
                [
                    new BirdAssetDefinition
                    {
                        Id = "asset1",
                        Path = "filters/assets1.conf",
                        Content = "define ASSET_VALUE = 7;\n"
                    }
                ]
            };
        }
    }
}
