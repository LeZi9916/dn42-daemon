using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using System.Text;

namespace Dn42Daemon.Frontend.Services
{
    public sealed class ManifestBuildResult
    {
        public required ApplyManifest Manifest { get; init; }

        public int BlockCount { get; init; }

        public int NodeBlockCount { get; init; }

        public int AssetCount { get; init; }

        public int DesiredBlobCount { get; init; }

        public int UploadedBlobCount { get; init; }

        public long UploadedBytes { get; init; }

        public bool RemoteStateAvailable { get; init; }
    }

    /// <summary>
    /// Builds the desired <see cref="ApplyManifest"/> for one node from the project snapshot.
    /// Global blocks are sent with <see cref="BirdBlockScope.Global"/> and node blocks with
    /// <see cref="BirdBlockScope.Node"/>. When a remote state is available only content addresses
    /// that are missing remotely are added to <see cref="ApplyManifest.Blobs"/>.
    /// </summary>
    public static class ApplyManifestBuilder
    {
        public static ManifestBuildResult Build(
            ProjectSnapshot snapshot,
            string nodeName,
            StateSnapshot? remoteState,
            string? requestId = null)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ArgumentException.ThrowIfNullOrWhiteSpace(nodeName);

            if (!snapshot.NodeBlocks.TryGetValue(nodeName, out var nodeBlocks))
            {
                throw new InvalidOperationException($"项目中不存在节点“{nodeName}”，请先在“节点集群”页面导入节点。");
            }

            var nodeConfiguration = snapshot.Nodes.TryGetValue(nodeName, out var configuration)
                ? configuration
                : new NodeConfiguration { Name = nodeName };
            var variables = BirdVariableRenderer.BuildValues(nodeConfiguration);

            var blocks = new List<BirdBlockDescriptor>();
            var desiredBlobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var blockIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var block in snapshot.GlobalBlocks.Blocks)
            {
                AddBlock(block, BirdBlockScope.Global, blocks, desiredBlobs, blockIds, variables);
            }

            foreach (var block in nodeBlocks.Blocks)
            {
                AddBlock(block, BirdBlockScope.Node, blocks, desiredBlobs, blockIds, variables);
            }

            var assets = new List<BirdAssetDescriptor>();
            var assetIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var asset in snapshot.Assets)
            {
                if (!assetIds.Add(asset.Id))
                {
                    throw new InvalidOperationException($"资产 ID 重复：“{asset.Id}”，请先修正项目。");
                }

                var bytes = Encoding.UTF8.GetBytes(asset.Content);
                var hash = ContentHash.Sha256Hex(bytes);
                desiredBlobs[hash] = bytes;
                assets.Add(new BirdAssetDescriptor
                {
                    Id = asset.Id,
                    Path = asset.Path,
                    Sha256 = hash,
                    Size = bytes.LongLength
                });
            }

            var knownHashes = new HashSet<string>(StringComparer.Ordinal);
            if (remoteState is not null)
            {
                foreach (var block in remoteState.Blocks)
                {
                    knownHashes.Add(block.Sha256);
                }

                foreach (var asset in remoteState.Assets)
                {
                    knownHashes.Add(asset.Sha256);
                }
            }

            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            long uploadedBytes = 0;
            foreach (var pair in desiredBlobs)
            {
                if (knownHashes.Contains(pair.Key))
                {
                    continue;
                }

                blobs[pair.Key] = pair.Value;
                uploadedBytes += pair.Value.LongLength;
            }

            var manifest = new ApplyManifest
            {
                NodeName = nodeName,
                BaseGeneration = remoteState?.CurrentGeneration ?? 0,
                RequestId = string.IsNullOrWhiteSpace(requestId) ? Guid.NewGuid().ToString("N") : requestId,
                Bird = new BirdDesiredState
                {
                    Blocks = blocks,
                    DisabledGlobalBlockIds = [.. nodeBlocks.DisabledGlobalBlockIds],
                    Assets = assets
                },
                Resources = new DesiredResources
                {
                    Interfaces = [.. nodeConfiguration.Interfaces],
                    Tunnels = [.. nodeConfiguration.Tunnels],
                    Secrets = []
                },
                Blobs = blobs,
                SecretValues = [],
                Options = new ManifestOptions()
            };

            return new ManifestBuildResult
            {
                Manifest = manifest,
                BlockCount = blocks.Count,
                NodeBlockCount = nodeBlocks.Blocks.Count,
                AssetCount = assets.Count,
                DesiredBlobCount = desiredBlobs.Count,
                UploadedBlobCount = blobs.Count,
                UploadedBytes = uploadedBytes,
                RemoteStateAvailable = remoteState is not null
            };
        }

        private static void AddBlock(
            BirdBlockDefinition block,
            BirdBlockScope scope,
            List<BirdBlockDescriptor> descriptors,
            Dictionary<string, byte[]> blobs,
            HashSet<string> blockIds,
            IReadOnlyDictionary<string, string> variables)
        {
            if (!blockIds.Add(block.Id))
            {
                throw new InvalidOperationException($"配置块 ID 重复：“{block.Id}”，请先在“配置块”页面修改。");
            }

            var rendered = BirdVariableRenderer.Render(block.Content, variables);
            if (!rendered.Success)
            {
                var detail = string.Join("；", rendered.Issues.Select(static issue => issue.Message));
                throw new InvalidOperationException(
                    $"配置块“{block.Id}”包含无法解析的节点变量：{detail}");
            }

            var bytes = Encoding.UTF8.GetBytes(rendered.Text);
            var hash = ContentHash.Sha256Hex(bytes);
            blobs[hash] = bytes;
            descriptors.Add(new BirdBlockDescriptor
            {
                Id = block.Id,
                Scope = scope,
                Kind = block.Kind,
                Order = block.Order,
                Enabled = block.Enabled,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                Sha256 = hash,
                Size = bytes.LongLength
            });
        }
    }
}
