using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using System.Text;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// One Bird configuration block as it takes part in a preview. The builder never mutates
    /// <see cref="Content"/>: it is the exact source text of the project block or draft, while
    /// <see cref="RenderedContent"/> is the node-specific text after variable rendering.
    /// </summary>
    public sealed class BirdPreviewBlock
    {
        /// <summary>
        /// Gets or sets the id.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or sets the scope.
        /// </summary>
        public BirdBlockScope Scope { get; init; }

        /// <summary>
        /// Gets or sets the kind.
        /// </summary>
        public BirdBlockKind Kind { get; init; }

        /// <summary>
        /// Gets or sets the order.
        /// </summary>
        public int Order { get; init; }

        /// <summary>
        /// Gets or sets a value indicating whether enabled.
        /// </summary>
        public bool Enabled { get; init; } = true;

        /// <summary>
        /// Gets or sets the replaces Global Block Id.
        /// </summary>
        public string? ReplacesGlobalBlockId { get; init; }

        /// <summary>Project or draft source text; never rewritten by the preview builder.</summary>
        public string Content { get; init; } = string.Empty;

        /// <summary>Text after node variable rendering; this is what gets hashed and included.</summary>
        public string RenderedContent { get; init; } = string.Empty;

        /// <summary>
        /// Gets a value indicating whether draft is active.
        /// </summary>
        public bool IsDraft { get; init; }

        /// <summary>Human readable origin: <c>全局</c>, <c>节点</c> or <c>草稿</c>.</summary>
        public string SourceLabel { get; init; } = string.Empty;

        /// <summary>SHA-256 of <see cref="RenderedContent"/> (empty until the block is rendered).</summary>
        public string Sha256 { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the size.
        /// </summary>
        public long Size { get; init; }

        /// <summary>
        /// Gets a value indicating whether variables is available.
        /// </summary>
        public bool HasVariables => !string.Equals(Content, RenderedContent, StringComparison.Ordinal);
    }

    /// <summary>
    /// Input for <see cref="BirdPreviewBuilder.Build"/>. <see cref="Snapshot"/> is read only;
    /// <see cref="Node"/> lets callers preview an unsaved node (for example the NodeEditor form)
    /// and <see cref="DraftBlocks"/> overlays unsaved blocks on top of the project state.
    /// </summary>
    public sealed class BirdPreviewRequest
    {
        /// <summary>
        /// Gets or sets the snapshot.
        /// </summary>
        public required ProjectSnapshot Snapshot { get; init; }

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>Optional in-memory node configuration (variables, connection). Falls back to the snapshot.</summary>
        public NodeConfiguration? Node { get; init; }

        /// <summary>Optional unsaved blocks; matched to project blocks by scope and id.</summary>
        public IReadOnlyList<BirdPreviewBlock>? DraftBlocks { get; init; }

        /// <summary>
        /// Gets or sets the bird Root.
        /// </summary>
        public required string BirdRoot { get; init; }

        /// <summary>
        /// Gets or sets the config File.
        /// </summary>
        public string ConfigFile { get; init; } = BirdPreviewBuilder.DefaultConfigFile;

        /// <summary>
        /// Gets or sets a value indicating whether include Assets.
        /// </summary>
        public bool IncludeAssets { get; init; } = true;
    }

    /// <summary>
    /// Result of a Bird config preview. <see cref="Blocks"/> contains every candidate block
    /// (including disabled and replaced ones) so a UI can list them, while
    /// <see cref="BlockCount"/> and <see cref="EffectiveHash"/> describe the merged output.
    /// </summary>
    public sealed class BirdPreviewResult
    {
        /// <summary>
        /// Gets or sets a value indicating whether success.
        /// </summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets or sets the error Message.
        /// </summary>
        public string ErrorMessage { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the bird Conf.
        /// </summary>
        public string BirdConf { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the bird Conf Hash.
        /// </summary>
        public string BirdConfHash { get; init; } = string.Empty;

        /// <summary>Hash over the sorted effective block hashes plus <see cref="BirdConfHash"/>.</summary>
        public string EffectiveHash { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the blocks.
        /// </summary>
        public IReadOnlyList<BirdPreviewBlock> Blocks { get; init; } = [];

        /// <summary>
        /// Gets or sets the peers.
        /// </summary>
        public IReadOnlyList<BirdPeerDefinition> Peers { get; init; } = [];

        /// <summary>
        /// Gets or sets the warnings.
        /// </summary>
        public IReadOnlyList<string> Warnings { get; init; } = [];

        /// <summary>
        /// Gets or sets the summary.
        /// </summary>
        public string Summary { get; init; } = string.Empty;

        /// <summary>Number of blocks in the merged output (not the candidate count).</summary>
        public int BlockCount { get; init; }

        /// <summary>Number of files the daemon would write (blocks, assets and bird.conf).</summary>
        public int FileCount { get; init; }

        /// <summary>
        /// Gets or sets the draft Count.
        /// </summary>
        public int DraftCount { get; init; }
    }

    /// <summary>
    /// Builds the exact <c>bird.conf</c> a node would receive, without touching the project:
    /// global and node blocks are merged, drafts are overlaid by scope/id, variables are resolved
    /// per node, descriptors and blobs are created from the rendered bytes and the shared
    /// <see cref="BirdConfigGenerator"/> produces the final config. The effective hash mirrors the
    /// applied state (sorted block hashes plus the bird.conf hash) so callers can detect drift.
    /// </summary>
    public static class BirdPreviewBuilder
    {
        /// <summary>
        /// Defines the default Config File constant.
        /// </summary>
        public const string DefaultConfigFile = "bird.conf";

        /// <summary>
        /// Builds a preview. Configuration problems never throw: they come back as a failed
        /// <see cref="BirdPreviewResult"/> with a friendly <see cref="BirdPreviewResult.ErrorMessage"/>.
        /// </summary>
        public static BirdPreviewResult Build(BirdPreviewRequest request)
        {
            if (request is null)
            {
                return Failure("没有可用的预览请求。");
            }

            try
            {
                return BuildCore(request);
            }
            catch (Exception ex)
            {
                // Keep the UI readable: an empty or inconsistent project must never surface a raw
                // merger/argument exception.
                return Failure("预览生成失败：" + ex.Message);
            }
        }

        /// <summary>
        /// Computes the effective state hash over the sorted effective block hashes and the
        /// bird.conf hash. The hash is order independent for the block set but changes whenever a
        /// block changes.
        /// </summary>
        public static string ComputeEffectiveHash(IEnumerable<string> blockHashes, string birdConfHash)
        {
            ArgumentNullException.ThrowIfNull(blockHashes);

            var builder = new StringBuilder();
            foreach (var hash in blockHashes.OrderBy(static hash => hash, StringComparer.Ordinal))
            {
                builder.Append(hash).Append('\n');
            }

            builder.Append(birdConfHash);
            return ContentHash.Sha256Hex(builder.ToString());
        }

        /// <summary>
        /// Builds the core.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <returns>The resulting bird Preview Result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        private static BirdPreviewResult BuildCore(BirdPreviewRequest request)
        {
            ArgumentNullException.ThrowIfNull(request.Snapshot);

            var nodeName = request.NodeName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(nodeName))
            {
                return Failure("尚未指定节点，无法生成 bird.conf 预览。");
            }

            if (!PathRules.IsValidNodeName(nodeName))
            {
                return Failure($"节点名“{nodeName}”不合法：只能使用小写字母、数字和短横线，且不超过 32 个字符。");
            }

            if (string.IsNullOrWhiteSpace(request.BirdRoot))
            {
                return Failure("尚未配置 Bird 根目录，无法生成 include 路径。请先在“设置”页填写 Bird 根目录。");
            }

            var nodeConfiguration = request.Node
                ?? (request.Snapshot.Nodes.TryGetValue(nodeName, out var stored) ? stored : new NodeConfiguration { Name = nodeName });
            var values = BirdVariableRenderer.BuildValues(nodeConfiguration);

            var warnings = new List<string>();
            var nodeBlockSet = request.Snapshot.NodeBlocks.TryGetValue(nodeName, out var existingNodeBlocks)
                ? existingNodeBlocks
                : null;
            if (nodeBlockSet is null && request.Snapshot.GlobalBlocks.Blocks.Count > 0)
            {
                warnings.Add($"节点“{nodeName}”还没有已保存的节点配置块，预览只包含全局块。");
            }

            var blocks = BuildCandidateBlocks(request, nodeBlockSet, warnings);
            if (blocks.Count == 0)
            {
                return Failure(
                    $"节点“{nodeName}”还没有任何 Bird 配置块，暂时无法生成 bird.conf。" +
                    "请先在“Bird 配置块”页添加配置块或从模板导入。");
            }

            var descriptors = new List<BirdBlockDescriptor>(blocks.Count);
            var renderedBlocks = new List<BirdPreviewBlock>(blocks.Count);
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var block in blocks)
            {
                var render = BirdVariableRenderer.Render(block.Content, values);
                if (!render.Success)
                {
                    return Failure($"配置块“{block.Id}”中的变量无法解析：{DescribeVariableIssues(render.Issues)}");
                }

                var renderedContent = render.Text;
                var bytes = Encoding.UTF8.GetBytes(renderedContent);
                var hash = ContentHash.Sha256Hex(bytes);
                blobs[hash] = bytes;

                renderedBlocks.Add(new BirdPreviewBlock
                {
                    Id = block.Id,
                    Scope = block.Scope,
                    Kind = block.Kind,
                    Order = block.Order,
                    Enabled = block.Enabled,
                    ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                    Content = block.Content,
                    RenderedContent = renderedContent,
                    IsDraft = block.IsDraft,
                    SourceLabel = block.SourceLabel,
                    Sha256 = hash,
                    Size = bytes.LongLength
                });
                descriptors.Add(new BirdBlockDescriptor
                {
                    Id = block.Id,
                    Scope = block.Scope,
                    Kind = block.Kind,
                    Order = block.Order,
                    Enabled = block.Enabled,
                    ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                    Sha256 = hash,
                    Size = bytes.LongLength
                });
            }

            var assets = new List<BirdAssetDescriptor>();
            if (request.IncludeAssets)
            {
                foreach (var asset in request.Snapshot.Assets)
                {
                    // Assets are copied verbatim: ApplyManifestBuilder (the apply path) does not
                    // resolve node variables inside asset files, so the preview must not either.
                    var bytes = Encoding.UTF8.GetBytes(asset.Content);
                    var hash = ContentHash.Sha256Hex(bytes);
                    blobs[hash] = bytes;
                    assets.Add(new BirdAssetDescriptor
                    {
                        Id = asset.Id,
                        Path = asset.Path,
                        Sha256 = hash,
                        Size = bytes.LongLength
                    });
                }
            }

            IReadOnlyList<string> disabledGlobalBlockIds = nodeBlockSet?.DisabledGlobalBlockIds ?? [];

            BirdMergeResult merge;
            try
            {
                merge = BirdBlockMerger.Merge(descriptors, disabledGlobalBlockIds);
            }
            catch (BirdConfigurationException ex)
            {
                return Failure(DescribeMergeFailure(nodeName, descriptors, ex));
            }

            var configFile = string.IsNullOrWhiteSpace(request.ConfigFile)
                ? DefaultConfigFile
                : request.ConfigFile.Trim();
            var generated = BirdConfigGenerator.Generate(
                nodeName,
                request.BirdRoot,
                configFile,
                descriptors,
                disabledGlobalBlockIds,
                assets,
                blobs);

            var peers = ParsePeers(renderedBlocks, merge, warnings);

            var effectiveHash = ComputeEffectiveHash(
                merge.Blocks.Select(static block => block.Sha256),
                generated.BirdConfHash);
            var draftCount = renderedBlocks.Count(static block => block.IsDraft);
            var distinctWarnings = warnings.Distinct(StringComparer.Ordinal).ToList();

            return new BirdPreviewResult
            {
                Success = true,
                BirdConf = generated.BirdConf,
                BirdConfHash = generated.BirdConfHash,
                EffectiveHash = effectiveHash,
                Blocks = renderedBlocks,
                Peers = peers,
                Warnings = distinctWarnings,
                Summary = BuildSummary(nodeName, merge.Blocks.Count, generated.Files.Count, draftCount, peers.Count, distinctWarnings.Count),
                BlockCount = merge.Blocks.Count,
                FileCount = generated.Files.Count,
                DraftCount = draftCount
            };
        }

        /// <summary>
        /// Builds the candidate Blocks.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="nodeBlockSet">The optional node Block Set.</param>
        /// <param name="warnings">The warnings.</param>
        /// <returns>The collection of list&lt; Bird Preview Block&gt;.</returns>
        private static List<BirdPreviewBlock> BuildCandidateBlocks(
            BirdPreviewRequest request,
            BirdBlockSet? nodeBlockSet,
            List<string> warnings)
        {
            var drafts = new Dictionary<(BirdBlockScope Scope, string Id), BirdPreviewBlock>();
            foreach (var draft in request.DraftBlocks ?? [])
            {
                if (draft is null || string.IsNullOrWhiteSpace(draft.Id))
                {
                    continue;
                }

                var key = (draft.Scope, draft.Id);
                if (drafts.ContainsKey(key))
                {
                    warnings.Add($"配置块“{draft.Id}”存在多个草稿，预览只使用最后一个。");
                }

                drafts[key] = draft;
            }

            var blocks = new List<BirdPreviewBlock>();
            var usedDrafts = new HashSet<(BirdBlockScope Scope, string Id)>();
            AddScopeBlocks(request.Snapshot.GlobalBlocks.Blocks, BirdBlockScope.Global, drafts, usedDrafts, blocks);
            if (nodeBlockSet is not null)
            {
                AddScopeBlocks(nodeBlockSet.Blocks, BirdBlockScope.Node, drafts, usedDrafts, blocks);
            }

            foreach (var pair in drafts)
            {
                if (usedDrafts.Contains(pair.Key))
                {
                    continue;
                }

                blocks.Add(MaterializeDraft(pair.Value));
            }

            return blocks;
        }

        /// <summary>
        /// Adds the scope Blocks.
        /// </summary>
        /// <param name="definitions">The definitions.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="drafts">The drafts.</param>
        /// <param name="usedDrafts">The used Drafts.</param>
        /// <param name="blocks">The blocks.</param>
        private static void AddScopeBlocks(
            IReadOnlyList<BirdBlockDefinition> definitions,
            BirdBlockScope scope,
            Dictionary<(BirdBlockScope Scope, string Id), BirdPreviewBlock> drafts,
            HashSet<(BirdBlockScope Scope, string Id)> usedDrafts,
            List<BirdPreviewBlock> blocks)
        {
            foreach (var definition in definitions)
            {
                var key = (scope, definition.Id);
                if (drafts.TryGetValue(key, out var draft))
                {
                    usedDrafts.Add(key);
                    blocks.Add(MaterializeDraft(draft));
                    continue;
                }

                blocks.Add(new BirdPreviewBlock
                {
                    Id = definition.Id,
                    Scope = scope,
                    Kind = definition.Kind,
                    Order = definition.Order,
                    Enabled = definition.Enabled,
                    ReplacesGlobalBlockId = definition.ReplacesGlobalBlockId,
                    Content = definition.Content,
                    RenderedContent = definition.Content,
                    IsDraft = false,
                    SourceLabel = scope == BirdBlockScope.Global ? "全局" : "节点"
                });
            }
        }

        /// <summary>
        /// Performs materialize Draft.
        /// </summary>
        /// <param name="draft">The draft.</param>
        /// <returns>The bird Preview Block.</returns>
        private static BirdPreviewBlock MaterializeDraft(BirdPreviewBlock draft)
        {
            return new BirdPreviewBlock
            {
                Id = draft.Id,
                Scope = draft.Scope,
                Kind = draft.Kind,
                Order = draft.Order,
                Enabled = draft.Enabled,
                ReplacesGlobalBlockId = draft.ReplacesGlobalBlockId,
                Content = draft.Content,
                RenderedContent = draft.Content,
                IsDraft = true,
                SourceLabel = string.IsNullOrWhiteSpace(draft.SourceLabel) ? "草稿" : draft.SourceLabel
            };
        }

        /// <summary>
        /// Performs parse Peers.
        /// </summary>
        /// <param name="renderedBlocks">The rendered Blocks.</param>
        /// <param name="merge">The merge.</param>
        /// <param name="warnings">The warnings.</param>
        /// <returns>The collection of list&lt; Bird Peer Definition&gt;.</returns>
        private static List<BirdPeerDefinition> ParsePeers(
            IReadOnlyList<BirdPreviewBlock> renderedBlocks,
            BirdMergeResult merge,
            List<string> warnings)
        {
            var mergedIds = new HashSet<string>(merge.Blocks.Select(static block => block.Id), StringComparer.Ordinal);
            var peerNames = new HashSet<string>(StringComparer.Ordinal);
            var peers = new List<BirdPeerDefinition>();
            foreach (var block in renderedBlocks
                .Where(block => mergedIds.Contains(block.Id))
                .OrderBy(static block => block.Order))
            {
                if (!BirdPeerConfigParser.LooksLikeBgppPeer(block.RenderedContent))
                {
                    continue;
                }

                var parsed = BirdPeerConfigParser.Parse(block.RenderedContent);
                if (!parsed.IsSupported || parsed.Peer is not { } peer)
                {
                    warnings.Add($"配置块“{block.Id}”看起来是 BGP 配置，但无法结构化解析：{string.Join("；", parsed.Warnings)}");
                    continue;
                }

                if (!peerNames.Add(peer.Name))
                {
                    warnings.Add($"Peer 名称重复：“{peer.Name}”。");
                }

                peers.Add(peer);
            }

            return peers;
        }

        /// <summary>
        /// Performs describe Merge Failure.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="descriptors">The descriptors.</param>
        /// <param name="exception">The exception.</param>
        /// <returns>The string.</returns>
        private static string DescribeMergeFailure(
            string nodeName,
            IReadOnlyList<BirdBlockDescriptor> descriptors,
            BirdConfigurationException exception)
        {
            if (!descriptors.Any(static block => block.Enabled) ||
                exception.Message.StartsWith("No enabled Bird blocks", StringComparison.Ordinal))
            {
                return $"节点“{nodeName}”没有启用的 Bird 配置块（所有块都被停用，或被节点块替换），无法生成 bird.conf。" +
                    "请在“Bird 配置块”页启用至少一个块。";
            }

            return $"Bird 配置块无法合并：{exception.Message}";
        }

        /// <summary>
        /// Builds the summary.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="blockCount">The block Count.</param>
        /// <param name="fileCount">The file Count.</param>
        /// <param name="draftCount">The draft Count.</param>
        /// <param name="peerCount">The peer Count.</param>
        /// <param name="warningCount">The warning Count.</param>
        /// <returns>The resulting string.</returns>
        private static string BuildSummary(
            string nodeName,
            int blockCount,
            int fileCount,
            int draftCount,
            int peerCount,
            int warningCount)
        {
            var builder = new StringBuilder();
            builder.Append(nodeName)
                .Append(" · ")
                .Append(blockCount)
                .Append(" 个块 · ")
                .Append(fileCount)
                .Append(" 个文件");
            if (draftCount > 0)
            {
                builder.Append(" · ").Append(draftCount).Append(" 个草稿");
            }

            if (peerCount > 0)
            {
                builder.Append(" · ").Append(peerCount).Append(" 个 Peer");
            }

            if (warningCount > 0)
            {
                builder.Append(" · ").Append(warningCount).Append(" 条警告");
            }

            return builder.ToString();
        }

        /// <summary>
        /// Performs describe Variable Issues.
        /// </summary>
        /// <param name="issues">The issues.</param>
        /// <returns>The string.</returns>
        private static string DescribeVariableIssues(IReadOnlyList<BirdVariableIssue> issues)
        {
            if (issues is null || issues.Count == 0)
            {
                return "存在未定义的变量。";
            }

            var messages = issues
                .Where(static issue => !string.IsNullOrWhiteSpace(issue.Message))
                .Select(static issue => issue.Line > 0
                    ? $"{issue.Message}（第 {issue.Line} 行）"
                    : issue.Message)
                .ToList();
            return messages.Count == 0 ? "存在未定义的变量。" : string.Join("；", messages);
        }

        /// <summary>
        /// Performs failure.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <returns>The bird Preview Result.</returns>
        private static BirdPreviewResult Failure(string message)
        {
            return new BirdPreviewResult
            {
                Success = false,
                ErrorMessage = message
            };
        }
    }
}
