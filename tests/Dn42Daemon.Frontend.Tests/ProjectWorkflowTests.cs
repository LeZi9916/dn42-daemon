using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for project workflow.
/// </summary>
public sealed class ProjectWorkflowTests
{
    /// <summary>
    /// Import and load populates fleet and merged blocks.
    /// </summary>
    [Fact]
    public void ImportAndLoadPopulatesFleetAndMergedBlocks()
    {
        using var session = new FrontendTestSession();

        Assert.True(session.Service.IsLoaded);
        Assert.False(session.Service.IsDirty);
        var snapshot = session.Service.Snapshot;
        Assert.NotNull(snapshot);
        Assert.Equal(12, snapshot.Project.Nodes.Count);
        Assert.NotEmpty(snapshot.GlobalBlocks.Blocks);

        Assert.Equal(snapshot.Project.Nodes.Count, session.Fleet.Nodes.Count);
        Assert.NotNull(session.Fleet.SelectedNode);
        Assert.Contains(session.Fleet.Nodes, static node => node.Name == "cn1");

        session.Blocks.SelectedNodeName = "cn1";
        Assert.Equal("cn1", session.Blocks.SelectedNodeName);
        Assert.True(session.Blocks.HasNode);
        Assert.NotEmpty(session.Blocks.Blocks);
        Assert.Contains(session.Blocks.Blocks, static block => block.IsGlobal);
        Assert.Contains(session.Blocks.Blocks, static block => block.IsNode);
        Assert.NotNull(session.Blocks.SelectedBlock);
        Assert.True(session.Editor.HasBlock);

        var orders = session.Blocks.Blocks.Select(static block => block.Order).ToList();
        Assert.Equal(orders.OrderBy(static order => order), orders);
    }

    /// <summary>
    /// Moving block changes order and marks project dirty.
    /// </summary>
    [Fact]
    public void MovingBlockChangesOrderAndMarksProjectDirty()
    {
        using var session = new FrontendTestSession();
        session.Blocks.SelectedNodeName = "cn1";

        var target = session.Blocks.Blocks.Last(static block => block.IsNode);
        session.Blocks.SelectedBlock = target;
        var beforeIndex = session.Blocks.Blocks.IndexOf(target);
        var beforeOrder = target.Order;

        Assert.True(session.Blocks.MoveBlockUpCommand.CanExecute(null));
        session.Blocks.MoveBlockUpCommand.Execute(null);

        Assert.True(target.Order < beforeOrder);
        Assert.True(session.Blocks.Blocks.IndexOf(target) < beforeIndex);
        Assert.True(session.Service.IsDirty);

        var stored = session.Service.Snapshot!.NodeBlocks["cn1"].Blocks
            .Single(block => string.Equals(block.Id, target.Id, StringComparison.Ordinal));
        Assert.Equal(target.Order, stored.Order);
    }

    /// <summary>
    /// Editing block content updates snapshot and preview.
    /// </summary>
    [Fact]
    public void EditingBlockContentUpdatesSnapshotAndPreview()
    {
        using var session = new FrontendTestSession();
        session.Blocks.SelectedNodeName = "cn1";

        var target = session.Blocks.Blocks.First(static block => block.IsNode && block.Id == "node.id");
        session.Blocks.SelectedBlock = target;
        session.Editor.Title = "cn1 身份（编辑后）";
        session.Editor.Content += "\n# frontend-edit\n";

        Assert.True(session.Service.IsDirty);
        var stored = session.Service.Snapshot!.NodeBlocks["cn1"].Blocks
            .Single(block => string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        Assert.Equal("cn1 身份（编辑后）", stored.Title);
        Assert.Contains("frontend-edit", stored.Content, StringComparison.Ordinal);

        session.Blocks.GeneratePreviewCommand.Execute(null);

        Assert.Contains(
            "include \"/etc/bird/blocks/nodes/cn1/node.id.conf\";",
            session.Blocks.PreviewText,
            StringComparison.Ordinal);
        Assert.True(ContentHash.IsValidSha256Hex(session.Blocks.PreviewHash));
        Assert.Equal(64, session.Blocks.PreviewHash.Length);
        Assert.Contains("已生成 cn1/bird.conf", session.Blocks.PreviewStatus, StringComparison.Ordinal);
    }

    /// <summary>Promotes a block with a locally reused ID without changing the other node's block.</summary>
    /// <returns>The task that verifies the saved IDs and manifests.</returns>
    [Fact]
    public async Task PromotingBlockKeepsTheOtherNodesBlockWhenIdsMatch()
    {
        using var session = new FrontendTestSession();
        var blocks = session.Blocks;
        blocks.SelectedNodeName = "cn1";
        var source = blocks.AddBlock(BirdBlockKind.Raw, "First", "# first block")!;
        blocks.SelectedNodeName = "cn2";
        var unaffected = blocks.AddBlock(BirdBlockKind.Raw, "Second", "# second block")!;
        Assert.Equal(source.Id, unaffected.Id);
        blocks.SelectedNodeName = "cn1";
        blocks.SelectedBlock = Assert.Single(blocks.VisibleBlocks, row => row.Id == source.Id);
        session.Editor.SelectedScope = session.Editor.Scopes.Single(option => option.Value == BirdBlockScope.Global);

        await session.Editor.SaveToProjectCommand.ExecuteAsync(null);

        var saved = ProjectStore.Load(session.Service.ProjectRoot!);
        var global = Assert.Single(saved.GlobalBlocks.Blocks, static block => block.Title == "First");
        Assert.NotEqual(source.Id, global.Id);
        Assert.Equal("# first block", global.Content);
        Assert.DoesNotContain(saved.NodeBlocks["cn1"].Blocks, block => block.Id == source.Id);
        Assert.Equal("# second block", Assert.Single(saved.NodeBlocks["cn2"].Blocks, block => block.Id == source.Id).Content);
        foreach (var node in new[] { "cn1", "cn2" })
        {
            Assert.Contains(ApplyManifestBuilder.Build(saved, node, null).Manifest.Bird.Blocks,
                block => block.Id == global.Id && block.Scope == BirdBlockScope.Global);
        }
    }

    /// <summary>Ensures a moved ID is reserved in every node when creating new blocks.</summary>
    /// <returns>The task that verifies the changed scope and a subsequent addition.</returns>
    [Fact]
    public async Task AddingNodeBlockAvoidsIdOfPromotedGlobalBlock()
    {
        using var session = new FrontendTestSession();
        var blocks = session.Blocks;
        blocks.SelectedNodeName = "cn1";
        var source = blocks.AddBlock(BirdBlockKind.Raw, "Shared", "# shared")!;
        session.Editor.SelectedScope = session.Editor.Scopes.Single(option => option.Value == BirdBlockScope.Global);
        await session.Editor.SaveToProjectCommand.ExecuteAsync(null);

        Assert.Equal(source.Id, blocks.SelectedBlock?.Id);
        Assert.Equal(BirdBlockScope.Global, blocks.SelectedBlock?.Scope);
        var nodeBlock = blocks.AddBlock(BirdBlockKind.Raw, "Node-only", "# node")!;
        Assert.NotEqual(source.Id, nodeBlock.Id);
        var manifest = ApplyManifestBuilder.Build(session.Service.Snapshot!, "cn1", null).Manifest;
        Assert.Contains(manifest.Bird.Blocks, block => block.Id == source.Id && block.Scope == BirdBlockScope.Global);
        Assert.Contains(manifest.Bird.Blocks, block => block.Id == nodeBlock.Id && block.Scope == BirdBlockScope.Node);
    }

    /// <summary>Preserves the node identity block and discards an ordinary scope choice when editing is cancelled.</summary>
    /// <returns>The task that verifies the editor without writing the scope choice.</returns>
    [Fact]
    public async Task ScopeChoiceRequiresAnOrdinaryBlockAndSavingTheEditor()
    {
        using var session = new FrontendTestSession();
        var blocks = session.Blocks;
        blocks.SelectedNodeName = "cn1";
        blocks.SelectedBlock = Assert.Single(blocks.VisibleBlocks, static row => row.Id == "node.id");
        var global = session.Editor.Scopes.Single(option => option.Value == BirdBlockScope.Global);
        Assert.False(session.Editor.CanChangeScope);
        session.Editor.SelectedScope = global;
        await session.Editor.SaveToProjectCommand.ExecuteAsync(null);
        Assert.Contains(session.Service.Snapshot!.NodeBlocks["cn1"].Blocks, static block => block.Id == "node.id");
        Assert.Contains("无法更改作用域", session.Editor.StatusMessage, StringComparison.Ordinal);

        var source = blocks.AddBlock(BirdBlockKind.Raw, "Draft scope", "# draft")!;
        session.Service.Save();
        Assert.True(session.Editor.CanChangeScope);
        session.BlockEditorService.OnShow = editor => editor.SelectedScope = global;

        await blocks.EditBlockCommand.ExecuteAsync(null);

        Assert.Equal(BirdBlockScope.Node, session.Editor.SelectedScope?.Value);
        Assert.Contains(session.Service.Snapshot.NodeBlocks["cn1"].Blocks, block => block.Id == source.Id);
        Assert.DoesNotContain(session.Service.Snapshot.GlobalBlocks.Blocks, block => block.Id == source.Id);
        Assert.False(session.Service.IsDirty);
    }

    /// <summary>
    /// Adding block uses template and selects new block.
    /// </summary>
    [Fact]
    public void AddingBlockUsesTemplateAndSelectsNewBlock()
    {
        using var session = new FrontendTestSession();
        session.Blocks.SelectedNodeName = "cn1";
        var before = session.Service.Snapshot!.NodeBlocks["cn1"].Blocks.Count;

        session.Blocks.SelectedTemplate = session.Blocks.Templates
            .First(static template => template.Kind == BirdBlockKind.Protocol);
        Assert.True(session.Blocks.AddBlockCommand.CanExecute(null));
        session.Blocks.AddBlockCommand.Execute(null);

        Assert.Equal(before + 1, session.Service.Snapshot!.NodeBlocks["cn1"].Blocks.Count);
        Assert.NotNull(session.Blocks.SelectedBlock);
        Assert.Equal(BirdBlockKind.Protocol, session.Blocks.SelectedBlock!.Kind);
        Assert.True(session.Service.IsDirty);
        Assert.Contains(
            session.Service.Snapshot!.NodeBlocks["cn1"].Blocks,
            block => string.Equals(block.Id, session.Blocks.SelectedBlock.Id, StringComparison.Ordinal));
    }

    /// <summary>
    /// Save and reload persists block edits.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task SaveAndReloadPersistsBlockEdits()
    {
        using var session = new FrontendTestSession();
        session.Blocks.SelectedNodeName = "cn1";

        var target = session.Blocks.Blocks.First(static block => block.IsNode && block.Id == "node.id");
        session.Blocks.SelectedBlock = target;
        session.Editor.Title = "cn1 持久化身份";
        session.Editor.SelectedKind = BlockKindOption.Find(BirdBlockKind.Functions);
        session.Editor.Enabled = false;
        session.Editor.Content = "# persisted\n" + session.Editor.Content;

        await session.Editor.SaveToProjectCommand.ExecuteAsync(null);

        Assert.False(session.Service.IsDirty);
        Assert.Equal("已保存到项目。", session.Editor.StatusMessage);

        var reloaded = new ProjectService();
        reloaded.Load(session.ProjectRoot);
        var stored = reloaded.Snapshot!.NodeBlocks["cn1"].Blocks
            .Single(block => string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        Assert.Equal("cn1 持久化身份", stored.Title);
        Assert.Equal(BirdBlockKind.Functions, stored.Kind);
        Assert.False(stored.Enabled);
        Assert.StartsWith("# persisted", stored.Content, StringComparison.Ordinal);
        Assert.False(reloaded.IsDirty);
    }
}
