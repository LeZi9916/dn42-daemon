using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for bird preview builder.
    /// </summary>
    public sealed class BirdPreviewBuilderTests
    {
        /// <summary>
        /// Defines the BirdRoot value used by tests.
        /// </summary>
        private const string BirdRoot = "/etc/bird";

        /// <summary>
        /// Build matches apply manifest builder for snapshot without variables.
        /// </summary>
        [Fact]
        public void BuildMatchesApplyManifestBuilderForSnapshotWithoutVariables()
        {
            var snapshot = CreateSnapshot();

            var preview = BuildPreview(snapshot, "n1");
            var manifestResult = ApplyManifestBuilder.Build(snapshot, "n1", remoteState: null, requestId: "parity");
            var generated = BirdConfigGenerator.Generate(
                "n1",
                BirdRoot,
                "bird.conf",
                manifestResult.Manifest.Bird.Blocks,
                manifestResult.Manifest.Bird.DisabledGlobalBlockIds,
                manifestResult.Manifest.Bird.Assets,
                manifestResult.Manifest.Blobs);

            Assert.True(preview.Success, preview.ErrorMessage);
            Assert.Equal(generated.BirdConf, preview.BirdConf);
            Assert.Equal(generated.BirdConfHash, preview.BirdConfHash);
            Assert.Equal(
                BirdPreviewBuilder.ComputeEffectiveHash(
                    generated.MergedBlocks.Select(static block => block.Sha256),
                    generated.BirdConfHash),
                preview.EffectiveHash);
            Assert.Equal(generated.MergedBlocks.Count, preview.BlockCount);
            Assert.Equal(generated.Files.Count, preview.FileCount);
            Assert.Equal(0, preview.DraftCount);

            var renderedDefines = preview.Blocks.Single(static block => block.Id == "global.filters");
            Assert.Equal(
                manifestResult.Manifest.Bird.Blocks.Single(static block => block.Id == "global.filters").Sha256,
                renderedDefines.Sha256);
            Assert.All(preview.Blocks, static block => Assert.Equal(64, block.Sha256.Length));
        }

        /// <summary>
        /// Global block variables render per node.
        /// </summary>
        [Fact]
        public void GlobalBlockVariablesRenderPerNode()
        {
            var token = VariableToken("PEER_IP");
            var snapshot = CreateVariableSnapshot(token);

            var first = BuildPreview(snapshot, "n1");
            var second = BuildPreview(snapshot, "n2");

            Assert.True(first.Success, first.ErrorMessage);
            Assert.True(second.Success, second.ErrorMessage);
            var firstDefines = first.Blocks.Single(static block => block.Id == "global.defines");
            var secondDefines = second.Blocks.Single(static block => block.Id == "global.defines");
            Assert.True(firstDefines.HasVariables);
            Assert.True(secondDefines.HasVariables);
            Assert.Contains(token, firstDefines.Content, StringComparison.Ordinal);
            Assert.Contains("172.20.0.1", firstDefines.RenderedContent, StringComparison.Ordinal);
            Assert.DoesNotContain(token, firstDefines.RenderedContent, StringComparison.Ordinal);
            Assert.Contains("172.20.0.2", secondDefines.RenderedContent, StringComparison.Ordinal);
            Assert.NotEqual(first.EffectiveHash, second.EffectiveHash);
            Assert.NotEqual(firstDefines.Sha256, secondDefines.Sha256);
            Assert.Equal(first.BirdConf, second.BirdConf);
        }

        /// <summary>
        /// Draft overlay changes hash but leaves snapshot unchanged.
        /// </summary>
        [Fact]
        public void DraftOverlayChangesHashButLeavesSnapshotUnchanged()
        {
            var snapshot = CreateSingleGlobalBlockSnapshot("define OWNAS = 4242420001;\n");
            var sourceBlock = snapshot.GlobalBlocks.Blocks[0];

            var baseline = BuildPreview(snapshot, "n1");
            Assert.True(baseline.Success, baseline.ErrorMessage);

            var draft = new BirdPreviewBlock
            {
                Id = "global.defines",
                Scope = BirdBlockScope.Global,
                Kind = BirdBlockKind.Defines,
                Order = 10,
                Enabled = true,
                Content = "define OWNAS = 4242420002;\n",
                IsDraft = true,
                SourceLabel = "草稿"
            };
            var withDraft = BirdPreviewBuilder.Build(new BirdPreviewRequest
            {
                Snapshot = snapshot,
                NodeName = "n1",
                BirdRoot = BirdRoot,
                DraftBlocks = [draft]
            });

            Assert.True(withDraft.Success, withDraft.ErrorMessage);
            Assert.Equal(1, withDraft.DraftCount);
            Assert.Equal(baseline.BirdConf, withDraft.BirdConf);
            Assert.NotEqual(baseline.EffectiveHash, withDraft.EffectiveHash);
            Assert.Contains("4242420002", withDraft.Blocks.Single(static block => block.Id == "global.defines").RenderedContent, StringComparison.Ordinal);

            var overlaid = withDraft.Blocks.Single(static block => block.Id == "global.defines");
            Assert.True(overlaid.IsDraft);
            Assert.Equal("草稿", overlaid.SourceLabel);
            Assert.Contains("4242420002", overlaid.RenderedContent, StringComparison.Ordinal);

            // The snapshot (and the previously built preview) must keep the source content.
            Assert.Equal("define OWNAS = 4242420001;\n", sourceBlock.Content);
            Assert.Same(sourceBlock, snapshot.GlobalBlocks.Blocks[0]);
            Assert.Contains("4242420001", baseline.Blocks.Single(static block => block.Id == "global.defines").RenderedContent, StringComparison.Ordinal);
            Assert.Equal(
                "define OWNAS = 4242420001;\n",
                baseline.Blocks.Single(static block => block.Id == "global.defines").Content);
        }

        /// <summary>
        /// Unresolved variable returns friendly failure.
        /// </summary>
        [Fact]
        public void UnresolvedVariableReturnsFriendlyFailure()
        {
            var token = VariableToken("UNDEFINED_OWNIP");
            var snapshot = CreateSingleGlobalBlockSnapshot($"define OWN_IP = {token};\n");

            var preview = BuildPreview(snapshot, "n1");

            Assert.False(preview.Success);
            Assert.False(string.IsNullOrWhiteSpace(preview.ErrorMessage));
            Assert.Contains("变量", preview.ErrorMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("No enabled Bird blocks", preview.ErrorMessage, StringComparison.Ordinal);
            Assert.Empty(preview.BirdConf);
        }

        /// <summary>
        /// New node without blocks returns empty state instead of merger error.
        /// </summary>
        [Fact]
        public void NewNodeWithoutBlocksReturnsEmptyStateInsteadOfMergerError()
        {
            var snapshot = new ProjectSnapshot
            {
                Project = new ProjectDefinition
                {
                    Name = "demo",
                    Nodes = ["fresh"]
                },
                GlobalBlocks = new BirdBlockSet(),
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal),
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
            };

            var preview = BirdPreviewBuilder.Build(new BirdPreviewRequest
            {
                Snapshot = snapshot,
                NodeName = "fresh",
                Node = new NodeConfiguration { Name = "fresh" },
                BirdRoot = BirdRoot
            });

            Assert.False(preview.Success);
            Assert.Contains("还没有任何 Bird 配置块", preview.ErrorMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("No enabled Bird blocks", preview.ErrorMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("Exception", preview.ErrorMessage, StringComparison.Ordinal);
            Assert.Empty(preview.Blocks);
        }

        /// <summary>
        /// Disabled only node returns friendly failure.
        /// </summary>
        [Fact]
        public void DisabledOnlyNodeReturnsFriendlyFailure()
        {
            var snapshot = CreateSingleGlobalBlockSnapshot("define OWNAS = 4242420001;\n", enabled: false);

            var preview = BuildPreview(snapshot, "n1");

            Assert.False(preview.Success);
            Assert.Contains("没有启用的 Bird 配置块", preview.ErrorMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("No enabled Bird blocks", preview.ErrorMessage, StringComparison.Ordinal);
        }

        /// <summary>
        /// Builds preview.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="nodeName">The node name.</param>
        /// <returns>The computed result.</returns>
        private static BirdPreviewResult BuildPreview(ProjectSnapshot snapshot, string nodeName)
        {
            return BirdPreviewBuilder.Build(new BirdPreviewRequest
            {
                Snapshot = snapshot,
                NodeName = nodeName,
                BirdRoot = BirdRoot
            });
        }

        /// <summary>Placeholder syntax understood by <see cref="BirdVariableRenderer"/>.</summary>
        /// <param name="variableName">The variable name.</param>
        /// <returns>The resulting string.</returns>
        private static string VariableToken(string variableName)
        {
            return "{{" + variableName + "}}";
        }

        /// <summary>
        /// Creates single global block snapshot.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="enabled">The enabled.</param>
        /// <returns>The computed result.</returns>
        private static ProjectSnapshot CreateSingleGlobalBlockSnapshot(string content, bool enabled = true)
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
                            Enabled = enabled,
                            Content = content
                        }
                    ]
                },
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["n1"] = new BirdBlockSet()
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["n1"] = new NodeConfiguration { Name = "n1" }
                }
            };
        }

        /// <summary>
        /// Creates variable snapshot.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <returns>The computed result.</returns>
        private static ProjectSnapshot CreateVariableSnapshot(string token)
        {
            return new ProjectSnapshot
            {
                Project = new ProjectDefinition
                {
                    Name = "demo",
                    Nodes = ["n1", "n2"]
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
                            Content = $"define OWN_IP = {token};\n"
                        }
                    ]
                },
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["n1"] = new BirdBlockSet(),
                    ["n2"] = new BirdBlockSet()
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["n1"] = new NodeConfiguration
                    {
                        Name = "n1",
                        Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["PEER_IP"] = "172.20.0.1"
                        }
                    },
                    ["n2"] = new NodeConfiguration
                    {
                        Name = "n2",
                        Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["PEER_IP"] = "172.20.0.2"
                        }
                    }
                }
            };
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
                    ["n1"] = new NodeConfiguration { Name = "n1" }
                },
                Assets =
                [
                    new BirdAssetDefinition
                    {
                        Id = "asset1",
                        Path = "assets/filters/assets1.conf",
                        Content = "define ASSET_VALUE = 7;\n"
                    }
                ]
            };
        }
    }
}
