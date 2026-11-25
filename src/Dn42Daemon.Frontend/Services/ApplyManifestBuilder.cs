using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using System.Text;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Represents manifest Build Result.
    /// </summary>
    public sealed class ManifestBuildResult
    {
        /// <summary>
        /// Gets or sets the manifest.
        /// </summary>
        public required ApplyManifest Manifest { get; init; }

        /// <summary>
        /// Gets or sets the block Count.
        /// </summary>
        public int BlockCount { get; init; }

        /// <summary>
        /// Gets or sets the node Block Count.
        /// </summary>
        public int NodeBlockCount { get; init; }

        /// <summary>
        /// Gets or sets the asset Count.
        /// </summary>
        public int AssetCount { get; init; }

        /// <summary>
        /// Gets or sets the desired Blob Count.
        /// </summary>
        public int DesiredBlobCount { get; init; }

        /// <summary>
        /// Gets or sets the uploaded Blob Count.
        /// </summary>
        public int UploadedBlobCount { get; init; }

        /// <summary>
        /// Gets or sets the uploaded Bytes.
        /// </summary>
        public long UploadedBytes { get; init; }

        /// <summary>
        /// Gets or sets a value indicating whether remote State Available.
        /// </summary>
        public bool RemoteStateAvailable { get; init; }

        /// <summary>Number of secrets referenced by the node's tunnels (declared in the manifest).</summary>
        public int SecretCount { get; init; }

        /// <summary>Number of secrets whose value is sent with this manifest.</summary>
        public int SecretUploadCount { get; init; }

        /// <summary>Secret ids referenced by tunnels, in ordinal order.</summary>
        public IReadOnlyList<string> ReferencedSecretIds { get; init; } = [];

        /// <summary>
        /// Non-fatal notes for the operator, for example a secret that only exists on the node. The
        /// push page shows them next to the plan.
        /// </summary>
        public IReadOnlyList<string> Warnings { get; init; } = [];
    }

    /// <summary>
    /// Thrown when a tunnel references a secret that neither the local vault nor the node provides.
    /// Pushing such a manifest would fail on the daemon after interfaces were already changed, so the
    /// client refuses to build it.
    /// </summary>
    public sealed class SecretValueMissingException : InvalidOperationException
    {
        /// <summary>
        /// Initializes a new instance of the SecretValueMissingException class.
        /// </summary>
        /// <param name="secretIds">The secret Ids.</param>
        public SecretValueMissingException(IReadOnlyList<string> secretIds)
            : base(
                "以下密钥没有本地值，节点上也不存在：" +
                string.Join("、", secretIds) +
                "。请先在“网络资源”页设置密钥值。")
        {
            SecretIds = secretIds;
        }

        /// <summary>
        /// Gets or sets the secret Ids.
        /// </summary>
        public IReadOnlyList<string> SecretIds { get; }
    }

    /// <summary>
    /// Builds the desired <see cref="ApplyManifest"/> for one node from the project snapshot.
    /// Global blocks are sent with <see cref="BirdBlockScope.Global"/> and node blocks with
    /// <see cref="BirdBlockScope.Node"/>. When a remote state is available only content addresses
    /// that are missing remotely are added to <see cref="ApplyManifest.Blobs"/>.
    /// </summary>
    /// <remarks>
    /// Secrets are derived from the tunnels: every <c>PrivateKeyRef</c>/<c>PresharedKeyRef</c> becomes a
    /// <see cref="SecretDescriptor"/>, and the value is uploaded only when the local SHA-256 differs
    /// from the descriptor the node reported. Values are read from <see cref="ISecureValueSource"/>
    /// and never stored in the project.
    /// </remarks>
    public static class ApplyManifestBuilder
    {
        /// <summary>
        /// Builds the the value.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="remoteState">The optional remote State.</param>
        /// <param name="requestId">The optional request Id.</param>
        /// <returns>The resulting manifest Build Result.</returns>
        public static ManifestBuildResult Build(
            ProjectSnapshot snapshot,
            string nodeName,
            StateSnapshot? remoteState,
            string? requestId = null)
        {
            return Build(snapshot, nodeName, remoteState, secrets: null, options: null, requestId);
        }

        /// <summary>
        /// Builds the the value.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="remoteState">The optional remote State.</param>
        /// <param name="secrets">The optional secrets.</param>
        /// <param name="options">The configuration options.</param>
        /// <param name="requestId">The optional request Id.</param>
        /// <returns>The resulting manifest Build Result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public static ManifestBuildResult Build(
            ProjectSnapshot snapshot,
            string nodeName,
            StateSnapshot? remoteState,
            ISecureValueSource? secrets,
            ManifestOptions? options,
            string? requestId = null)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ArgumentException.ThrowIfNullOrWhiteSpace(nodeName);

            if (!snapshot.NodeBlocks.TryGetValue(nodeName, out var nodeBlocks))
            {
                throw new InvalidOperationException($"项目中不存在节点“{nodeName}”，请先在“节点集群”页导入节点。");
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

            var secretResult = BuildSecrets(nodeConfiguration, nodeName, remoteState, secrets);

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
                    Secrets = secretResult.Descriptors
                },
                Blobs = blobs,
                SecretValues = secretResult.Values,
                Options = options ?? new ManifestOptions()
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
                RemoteStateAvailable = remoteState is not null,
                SecretCount = secretResult.Descriptors.Count,
                SecretUploadCount = secretResult.Values.Count,
                ReferencedSecretIds = secretResult.ReferencedIds,
                Warnings = secretResult.Warnings
            };
        }

        /// <summary>
        /// Builds the secrets.
        /// </summary>
        /// <param name="nodeConfiguration">The node Configuration.</param>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="remoteState">The optional remote State.</param>
        /// <param name="secrets">The optional secrets.</param>
        /// <returns>The resulting secret Build Result.</returns>
        private static SecretBuildResult BuildSecrets(
            NodeConfiguration nodeConfiguration,
            string nodeName,
            StateSnapshot? remoteState,
            ISecureValueSource? secrets)
        {
            var referencedIds = NetworkResourceValidator.CollectSecretReferences(nodeConfiguration);
            if (referencedIds.Count == 0)
            {
                return SecretBuildResult.Empty;
            }

            var remoteSecrets = remoteState?.Resources?.Secrets ?? [];
            var remoteById = new Dictionary<string, SecretDescriptor>(StringComparer.Ordinal);
            foreach (var item in remoteSecrets)
            {
                remoteById[item.Id] = item;
            }

            var descriptors = new List<SecretDescriptor>(referencedIds.Count);
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var warnings = new List<string>();
            var missing = new List<string>();

            foreach (var id in referencedIds)
            {
                var local = string.Empty;
                if (secrets is not null && secrets.TryGet(nodeName, id, out var localValue))
                {
                    local = localValue.Trim();
                }
                if (local.Length > 0)
                {
                    var fingerprint = SecretVault.ComputeFingerprint(local);
                    descriptors.Add(new SecretDescriptor
                    {
                        Id = id,
                        Label = id,
                        Sha256 = fingerprint
                    });

                    if (!remoteById.TryGetValue(id, out var remote) ||
                        !string.Equals(remote.Sha256, fingerprint, StringComparison.Ordinal))
                    {
                        values[id] = local;
                    }

                    continue;
                }

                if (remoteById.TryGetValue(id, out var existing))
                {
                    descriptors.Add(new SecretDescriptor
                    {
                        Id = id,
                        Label = existing.Label,
                        Sha256 = existing.Sha256
                    });
                    warnings.Add($"密钥“{id}”没有本地值，将沿用节点上已有的密钥。");
                    continue;
                }

                missing.Add(id);
            }

            if (missing.Count > 0)
            {
                throw new SecretValueMissingException(missing);
            }

            return new SecretBuildResult
            {
                Descriptors = descriptors,
                Values = values,
                ReferencedIds = referencedIds,
                Warnings = warnings
            };
        }

        /// <summary>
        /// Adds the block.
        /// </summary>
        /// <param name="block">The block.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="descriptors">The descriptors.</param>
        /// <param name="blobs">The blobs.</param>
        /// <param name="blockIds">The block Ids.</param>
        /// <param name="variables">The variables.</param>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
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
                throw new InvalidOperationException($"配置块 ID 重复：“{block.Id}”，请先在“配置块”页修改。");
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

        /// <summary>
        /// Represents secret Build Result.
        /// </summary>
        private sealed class SecretBuildResult
        {
            /// <summary>
            /// Gets or sets the empty.
            /// </summary>
            public static SecretBuildResult Empty { get; } = new()
            {
                Descriptors = [],
                Values = new Dictionary<string, string>(StringComparer.Ordinal),
                ReferencedIds = [],
                Warnings = []
            };

            /// <summary>
            /// Gets or sets the descriptors.
            /// </summary>
            public required List<SecretDescriptor> Descriptors { get; init; }

            /// <summary>
            /// Gets or sets the values.
            /// </summary>
            public required Dictionary<string, string> Values { get; init; }

            /// <summary>
            /// Gets or sets the referenced Ids.
            /// </summary>
            public required IReadOnlyList<string> ReferencedIds { get; init; }

            /// <summary>
            /// Gets or sets the warnings.
            /// </summary>
            public required IReadOnlyList<string> Warnings { get; init; }
        }
    }
}
