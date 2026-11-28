using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Frontend.Services;

/// <summary>Prepares a project node update from a confirmed daemon generation.</summary>
internal static class DeployedConfigurationSync
{
    /// <summary>Encoding used to reject remote configuration that cannot be stored as project text.</summary>
    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Returns the latest write time of the project files that contribute to the node configuration.</summary>
    /// <param name="root">The loaded project directory.</param>
    /// <param name="snapshot">The loaded project snapshot.</param>
    /// <param name="nodeName">The selected project node.</param>
    /// <returns>The latest observed configuration write time in UTC.</returns>
    /// <exception cref="IOException">A path could not be inspected.</exception>
    /// <exception cref="UnauthorizedAccessException">The paths could not be accessed.</exception>
    internal static DateTimeOffset LastLocalWrite(string root, ProjectSnapshot snapshot, string nodeName)
    {
        var paths = new List<string>
        {
            Path.Combine(root, ProjectPaths.ProjectFile),
            Path.Combine(ProjectPaths.GetNodePath(root, nodeName), ProjectPaths.NodeFile),
            Path.Combine(ProjectPaths.GetNodeBirdPath(root, nodeName), ProjectPaths.BirdDocumentFile),
            Path.Combine(ProjectPaths.GetSharedBirdPath(root), ProjectPaths.BirdDocumentFile)
        };
        paths.AddRange(snapshot.NodeBlocks[nodeName].Blocks.Where(static block => block.PeerTemplate is null).Select(block =>
            ProjectPaths.GetBlockContentPath(root, BirdBlockScope.Node, nodeName, block.Id)));
        paths.AddRange(snapshot.GlobalBlocks.Blocks.Select(block =>
            ProjectPaths.GetBlockContentPath(root, BirdBlockScope.Global, null, block.Id)));
        paths.AddRange(snapshot.Assets.Select(asset => ProjectPaths.GetAssetContentPath(root, asset.Id)));
        return paths.Max(File.GetLastWriteTimeUtc);
    }

    /// <summary>Builds the node edit while preserving matching local BIRD templates and titles.</summary>
    /// <param name="snapshot">The loaded project snapshot.</param>
    /// <param name="node">The existing local node configuration.</param>
    /// <param name="generation">The confirmed generation recorded by the daemon.</param>
    /// <param name="connection">The active daemon connection, used to fetch BIRD blobs.</param>
    /// <param name="cancellationToken">Cancels reads when the selected node changes.</param>
    /// <returns>The prepared node blocks, change indicator and any shared configuration warning.</returns>
    /// <exception cref="InvalidDataException">A descriptor or downloaded blob is invalid.</exception>
    /// <exception cref="OperationCanceledException">The active node changed.</exception>
    /// <exception cref="DecoderFallbackException">A downloaded BIRD block is not valid UTF-8.</exception>
    internal static async Task<(BirdBlockSet Blocks, bool Changed, string? SharedWarning)> PrepareAsync(
        ProjectSnapshot snapshot,
        NodeConfiguration node,
        GenerationRecord generation,
        IConnectionService connection,
        CancellationToken cancellationToken)
    {
        var local = snapshot.NodeBlocks[node.Name];
        var variables = BirdVariableRenderer.BuildValues(node);
        var shared = generation.Blocks.Where(static block => block.Scope == BirdBlockScope.Global)
            .ToDictionary(static block => block.Id, StringComparer.Ordinal);
        var sharedAssets = generation.Assets.ToDictionary(static asset => asset.Id, StringComparer.Ordinal);
        var sharedDiffers = shared.Count != snapshot.GlobalBlocks.Blocks.Count ||
            snapshot.GlobalBlocks.Blocks.Any(block => !shared.TryGetValue(block.Id, out var descriptor) ||
                !MatchesBlock(snapshot, node.Name, block, descriptor, variables)) ||
            sharedAssets.Count != snapshot.Assets.Count || snapshot.Assets.Any(asset =>
                !sharedAssets.TryGetValue(asset.Id, out var descriptor) || descriptor.Path != asset.Path ||
                descriptor.Sha256 != ContentHash.Sha256Hex(Encoding.UTF8.GetBytes(asset.Content)));

        var localById = local.Blocks.ToDictionary(static block => block.Id, StringComparer.Ordinal);
        var remoteBlocks = generation.Blocks.Where(static block => block.Scope == BirdBlockScope.Node).ToList();
        var globalIds = snapshot.GlobalBlocks.Blocks.Select(static block => block.Id).ToHashSet(StringComparer.Ordinal);
        var canUseNodeBlocks = generation.DisabledGlobalBlockIds.All(globalIds.Contains) &&
            remoteBlocks.All(block => !globalIds.Contains(block.Id) &&
                (block.ReplacesGlobalBlockId is null || globalIds.Contains(block.ReplacesGlobalBlockId)));
        var remoteResources = generation.Resources;
        var resourcesChanged = !JsonSerializer.SerializeToUtf8Bytes(
            new DesiredResources { Interfaces = node.Interfaces, Tunnels = node.Tunnels }, Dn42JsonContext.Default.DesiredResources)
            .AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(
                new DesiredResources { Interfaces = remoteResources.Interfaces, Tunnels = remoteResources.Tunnels },
                Dn42JsonContext.Default.DesiredResources));

        if (!canUseNodeBlocks)
        {
            return (local, resourcesChanged, "节点 BIRD 块依赖不同的共享配置，请核对共享块及其覆盖项。");
        }

        if (remoteBlocks.Any(static block => !PathRules.IsValidBlockId(block.Id)) ||
            remoteBlocks.Select(static block => block.Id).Distinct(StringComparer.Ordinal).Count() != remoteBlocks.Count)
        {
            throw new InvalidDataException("Invalid deployed BIRD block identifiers.");
        }

        var remoteById = remoteBlocks.ToDictionary(static block => block.Id, StringComparer.Ordinal);
        var linkedConflicts = local.Blocks.Where(block => block.PeerTemplate is not null &&
            (!remoteById.TryGetValue(block.Id, out var remote) || remote.Kind != BirdBlockKind.Peer ||
              RenderedHash(snapshot, node.Name, block, variables) != remote.Sha256))
            .Select(static block => block.Title).ToArray();
        if (linkedConflicts.Length > 0)
        {
            return (local, resourcesChanged, "已保留本地 BIRD 配置。以下关联 Peer 与远端冲突：" +
                string.Join("、", linkedConflicts));
        }

        var changedBlocks = remoteBlocks.Where(block => !localById.TryGetValue(block.Id, out var existing) ||
            !MatchesBlock(snapshot, node.Name, existing, block, variables)).ToList();
        var hashes = changedBlocks.Where(block => !localById.TryGetValue(block.Id, out var existing) ||
            RenderedHash(snapshot, node.Name, existing, variables) != block.Sha256)
            .Select(static block => block.Sha256).Distinct(StringComparer.Ordinal);
        var contents = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var batch in hashes.Chunk(200))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var blobs = await connection.GetFilesAsync(batch, cancellationToken);
            foreach (var hash in batch)
            {
                if (!blobs.TryGetValue(hash, out var bytes) || ContentHash.Sha256Hex(bytes) != hash)
                {
                    throw new InvalidDataException("A deployed BIRD block was missing or failed its hash check.");
                }

                contents.Add(hash, bytes);
            }
        }

        var updates = changedBlocks.ToDictionary(static block => block.Id, block =>
        {
            var existing = localById.GetValueOrDefault(block.Id);
            string content;
            if (existing is not null && RenderedHash(snapshot, node.Name, existing, variables) == block.Sha256)
            {
                content = existing.Content;
            }
            else if (contents.TryGetValue(block.Sha256, out var bytes) && bytes.LongLength == block.Size)
            {
                content = s_utf8.GetString(bytes);
            }
            else
            {
                throw new InvalidDataException("A deployed BIRD block did not match its declared size.");
            }

            return new BirdBlockDefinition
            {
                Id = block.Id,
                Title = existing?.Title ?? block.Id,
                Kind = block.Kind,
                Enabled = block.Enabled,
                Order = block.Order,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                Content = content,
                PeerTemplate = existing?.PeerTemplate
            };
        }, StringComparer.Ordinal);

        var disabled = generation.DisabledGlobalBlockIds;
        var changed = resourcesChanged || updates.Count > 0 || local.Blocks.Count != remoteBlocks.Count ||
            !local.DisabledGlobalBlockIds.ToHashSet(StringComparer.Ordinal).SetEquals(disabled);
        return (new BirdBlockSet
        {
            SchemaVersion = local.SchemaVersion,
            Blocks = remoteBlocks.Select(block => updates.GetValueOrDefault(block.Id) ?? localById[block.Id]).ToList(),
            DisabledGlobalBlockIds = [.. disabled]
        }, changed, sharedDiffers ? "远端共享 BIRD 块或资产与项目不同，请核对共享配置。" : null);
    }

    /// <summary>Checks the deployable metadata and rendered content of a local BIRD block.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The target node.</param>
    /// <param name="block">The local project block.</param>
    /// <param name="descriptor">The daemon's deployed descriptor.</param>
    /// <param name="variables">The selected node's variable values.</param>
    /// <returns>Whether the local block produces the same deployed block.</returns>
    private static bool MatchesBlock(
        ProjectSnapshot snapshot, string nodeName, BirdBlockDefinition block, BirdBlockDescriptor descriptor, IReadOnlyDictionary<string, string> variables)
    {
        return block.Kind == descriptor.Kind && block.Enabled == descriptor.Enabled && block.Order == descriptor.Order &&
               block.ReplacesGlobalBlockId == descriptor.ReplacesGlobalBlockId && RenderedHash(snapshot, nodeName, block, variables) == descriptor.Sha256;
    }

    /// <summary>Computes the content address used by the manifest builder for a local block.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The target node.</param>
    /// <param name="block">The local project block.</param>
    /// <param name="variables">The selected node's variable values.</param>
    /// <returns>The rendered hash, or null when the template cannot be rendered.</returns>
    private static string? RenderedHash(
        ProjectSnapshot snapshot, string nodeName, BirdBlockDefinition block, IReadOnlyDictionary<string, string> variables)
    {
        var rendered = PeerTemplates.RenderBlock(snapshot, nodeName, block, variables);
        return rendered.Success ? ContentHash.Sha256Hex(Encoding.UTF8.GetBytes(rendered.Text)) : null;
    }
}
