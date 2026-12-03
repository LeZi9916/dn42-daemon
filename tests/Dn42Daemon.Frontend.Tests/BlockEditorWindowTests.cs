using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Controls;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Globalization;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Tests for the bird block editor window workflow: the blocks page previews the selected
/// block read-only and editing happens in a dedicated window via the editor service.
/// </summary>
public sealed class BlockEditorWindowTests
{
    /// <summary>
    /// Ensures the edit command opens the editor service once with the shared editor view model.
    /// </summary>
    [AvaloniaFact]
    public void EditBlockCommandOpensEditorService()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();

        session.Blocks.SelectedBlock = session.Blocks.Blocks[0];
        Dispatcher.UIThread.RunJobs();

        Assert.True(session.Blocks.EditBlockCommand.CanExecute(null));
        session.Blocks.EditBlockCommand.Execute(null);

        Assert.Equal(1, session.BlockEditorService.ShowCount);
    }

    /// <summary>
    /// Ensures the edit command is unavailable when no block is selected.
    /// </summary>
    [AvaloniaFact]
    public void EditBlockCommandDisabledWithoutSelection()
    {
        using var session = new FrontendTestSession();

        session.Blocks.SelectedBlock = null;
        Dispatcher.UIThread.RunJobs();

        Assert.False(session.Blocks.EditBlockCommand.CanExecute(null));
    }

    /// <summary>
    /// Ensures the blocks page sidebar shows a read-only preview rather than an editable form.
    /// </summary>
    [AvaloniaFact]
    public void BlocksPageSidebarIsReadOnlyPreview()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };

        window.Show();
        try
        {
            main.ShowBlocksCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var blocksView = window.GetVisualDescendants().OfType<BirdBlocksView>().Single();

            // The sidebar uses the highlighted read-only preview.
            var preview = blocksView.GetVisualDescendants()
                .OfType<BirdConfigPreviewText>()
                .FirstOrDefault(box => string.Equals(
                    Avalonia.Automation.AutomationProperties.GetName(box),
                    "配置块内容预览",
                    StringComparison.Ordinal));
            Assert.NotNull(preview);
            BirdSyntaxColorTests.AssertHighlighted(preview);

            // The sidebar no longer hosts an editable BirdConfigEditor.
            Assert.Empty(blocksView.GetVisualDescendants().OfType<BirdConfigEditor>());

            // The edit button is present and bound to the edit command.
            var editButton = blocksView.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(button => string.Equals(
                    Avalonia.Automation.AutomationProperties.GetName(button),
                    "编辑配置块",
                    StringComparison.Ordinal));
            Assert.NotNull(editButton);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Verifies that changing order in the modal editor preserves the block, selection, and content.</summary>
    /// <param name="global">Whether to reorder a global block instead of a node block.</param>
    /// <param name="moveEarlier">Whether to move the block to the start instead of the end.</param>
    /// <returns>The task that verifies saving the reordered block.</returns>
    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EditingOrderKeepsTheSelectedBlockAndItsContent(bool global, bool moveEarlier)
    {
        using var session = new FrontendTestSession();
        var blocks = session.Blocks;
        blocks.SelectedNodeName = "cn1";
        var target = blocks.VisibleBlocks.Skip(1).SkipLast(1).First(row => row.IsGlobal == global);
        var order = moveEarlier ? blocks.VisibleBlocks[0].Order - 1 : blocks.VisibleBlocks[^1].Order + 1;
        var originalContent = target.Content;
        Assert.False(string.IsNullOrWhiteSpace(originalContent));

        var view = new BirdBlocksView { DataContext = blocks };
        var owner = new Window { Content = view, Width = 1120, Height = 860 };
        var editor = new BlockEditorWindow { DataContext = session.Editor };
        owner.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            owner.UpdateLayout();
            var list = Assert.Single(view.GetVisualDescendants().OfType<ListBox>());
            list.SelectedItem = target;
            Assert.Same(target, blocks.SelectedBlock);

            var closed = editor.ShowDialog(owner);
            Dispatcher.UIThread.RunJobs();
            editor.UpdateLayout();
            var orderInput = Assert.Single(editor.GetVisualDescendants().OfType<TextBox>(),
                box => box.Text == target.Order.ToString(CultureInfo.CurrentCulture));
            var editorLostSelection = false;
            session.Editor.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(BlockEditorViewModel.HasBlock) && !session.Editor.HasBlock)
                {
                    editorLostSelection = true;
                }
            };

            Assert.True(orderInput.Focus());
            orderInput.SelectAll();
            editor.KeyTextInput(order.ToString(CultureInfo.CurrentCulture));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(order, target.Order);
            Assert.Same(target, blocks.SelectedBlock);
            Assert.Same(target, list.SelectedItem);
            Assert.Equal(moveEarlier ? 0 : blocks.VisibleBlocks.Count - 1, blocks.VisibleBlocks.IndexOf(target));
            Assert.False(editorLostSelection);
            Assert.True(session.Editor.HasBlock);
            Assert.Equal(originalContent, session.Editor.Content);
            Assert.True(session.Editor.SaveToProjectCommand.CanExecute(null));

            await session.Editor.SaveToProjectCommand.ExecuteAsync(null);
            var reloaded = ProjectStore.Load(session.Service.ProjectRoot!);
            var blockSet = target.IsGlobal ? reloaded.GlobalBlocks : reloaded.NodeBlocks[target.NodeName!];
            var saved = Assert.Single(blockSet.Blocks, block => block.Id == target.Id);
            Assert.Equal(order, saved.Order);
            Assert.Equal(originalContent, saved.Content);

            editor.Close();
            await closed;
        }
        finally
        {
            editor.Close();
            owner.Close();
        }
    }

    /// <summary>Verifies that saving a scope choice moves the block and preserves its contents.</summary>
    /// <param name="sourceGlobal">Whether to move a global block to a node instead of moving a node block to global.</param>
    /// <returns>The task that verifies the editor binding and saved project.</returns>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditingScopeMovesBlockAndPreservesItsContent(bool sourceGlobal)
    {
        using var session = new FrontendTestSession();
        var blocks = session.Blocks;
        blocks.SelectedNodeName = "cn1";
        var snapshot = session.Service.Snapshot!;
        var node = snapshot.NodeBlocks["cn1"];
        var sourceScope = sourceGlobal ? BirdBlockScope.Global : BirdBlockScope.Node;
        var destinationScope = sourceGlobal ? BirdBlockScope.Node : BirdBlockScope.Global;
        var sourceSet = sourceGlobal ? snapshot.GlobalBlocks : node;
        var destinationSet = sourceGlobal ? node : snapshot.GlobalBlocks;

        const string BlockId = "scope.test";
        const string ReplacementId = "scope.replacement";
        const string BlockTitle = "测试作用域";
        const string BlockContent = "# Scope move test";
        var replacementTarget = snapshot.GlobalBlocks.Blocks[0].Id;
        sourceSet.Blocks.Add(new BirdBlockDefinition
        {
            Id = BlockId,
            Title = BlockTitle,
            Content = BlockContent,
            Kind = BirdBlockKind.Raw,
            Order = 123,
            Enabled = false,
            ReplacesGlobalBlockId = sourceGlobal ? null : replacementTarget
        });
        if (sourceGlobal)
        {
            node.DisabledGlobalBlockIds.Add(BlockId);
            snapshot.NodeBlocks["cn2"].Blocks.Add(new BirdBlockDefinition
            {
                Id = ReplacementId,
                Title = "Replacement",
                Content = "# Replacement",
                ReplacesGlobalBlockId = BlockId
            });
        }

        session.Service.Save();
        blocks.Load(snapshot);
        blocks.SelectedScopeFilter = blocks.ScopeFilters.Single(option =>
            option.Value == (sourceGlobal ? BlockScopeFilter.Global : BlockScopeFilter.Node));
        blocks.SelectedBlock = Assert.Single(blocks.VisibleBlocks, row => row.Id == BlockId);

        var editor = new BlockEditorWindow { DataContext = session.Editor };
        editor.Show();
        try
        {
            editor.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var selector = Assert.Single(editor.GetVisualDescendants().OfType<ComboBox>(),
                static combo => AutomationProperties.GetName(combo) == "配置块作用域");
            Assert.True(selector.IsEffectivelyEnabled);
            Assert.Equal(sourceScope, Assert.IsType<BlockScopeOption>(selector.SelectedItem).Value);

            selector.SelectedItem = session.Editor.Scopes.Single(option => option.Value == destinationScope);
            Assert.Equal(destinationScope, session.Editor.SelectedScope?.Value);
            Assert.Contains(sourceSet.Blocks, block => block.Id == BlockId);
            Assert.DoesNotContain(destinationSet.Blocks, block => block.Id == BlockId);
            Assert.False(session.Service.IsDirty);

            await session.Editor.SaveToProjectCommand.ExecuteAsync(null);

            Assert.Equal(destinationScope, blocks.SelectedBlock?.Scope);
            Assert.Equal(BlockId, blocks.SelectedBlock?.Id);
            Assert.Equal(BlockContent, session.Editor.Content);
            Assert.Equal(destinationScope, session.Editor.SelectedScope?.Value);
            Assert.Equal(ScopeFilterOption.Default, blocks.SelectedScopeFilter);
            Assert.False(session.Service.IsDirty);
            Assert.DoesNotContain(sourceSet.Blocks, block => block.Id == BlockId);

            var root = session.Service.ProjectRoot!;
            var saved = ProjectStore.Load(root);
            var savedDestination = sourceGlobal ? saved.NodeBlocks["cn1"] : saved.GlobalBlocks;
            var moved = Assert.Single(savedDestination.Blocks, block => block.Id == BlockId);
            Assert.Equal(BlockTitle, moved.Title);
            Assert.Equal(BlockContent, moved.Content);
            Assert.Equal(BirdBlockKind.Raw, moved.Kind);
            Assert.Equal(123, moved.Order);
            Assert.False(moved.Enabled);
            Assert.Null(moved.ReplacesGlobalBlockId);
            Assert.False(File.Exists(ProjectPaths.GetBlockContentPath(root, sourceScope, sourceGlobal ? null : "cn1", BlockId)));
            if (sourceGlobal)
            {
                Assert.DoesNotContain(BlockId, saved.NodeBlocks["cn1"].DisabledGlobalBlockIds);
                Assert.Null(Assert.Single(saved.NodeBlocks["cn2"].Blocks, block => block.Id == ReplacementId).ReplacesGlobalBlockId);
            }
            else
            {
                Assert.Contains(saved.GlobalBlocks.Blocks, block => block.Id == replacementTarget);
            }
        }
        finally
        {
            editor.Close();
        }
    }

    /// <summary>Verifies the delete button confirms before removing a node or global block from the project draft.</summary>
    /// <param name="global">Whether to test a shared global block instead of a node block.</param>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteButtonRemovesSelectedBlockOnlyAfterConfirmation(bool global)
    {
        using var session = new FrontendTestSession();
        var blocks = session.Blocks;
        var row = blocks.AddBlock(BirdBlockKind.Raw, "待删除的配置块", "# Test block", global)!;
        var nodeName = blocks.SelectedNodeName!;
        var snapshot = session.Service.Snapshot!;
        var nodeSet = snapshot.NodeBlocks[nodeName];
        var blockSet = global ? snapshot.GlobalBlocks : nodeSet;
        if (global)
        {
            Assert.True(blocks.SetGlobalBlockDisabledForNode(row, disabled: true));
        }

        session.Service.Save();
        var view = new BirdBlocksView { DataContext = blocks };
        var window = new Window { Content = view, Width = 1120, Height = 860 };
        window.Show();
        try
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var delete = Assert.Single(view.GetVisualDescendants().OfType<Button>(),
                static button => AutomationProperties.GetName(button) == "删除配置块");
            Assert.True(delete.IsVisible);

            blocks.SelectedBlock = null;
            Dispatcher.UIThread.RunJobs();
            Assert.False(delete.IsEffectivelyEnabled);
            blocks.SelectedBlock = row;
            Dispatcher.UIThread.RunJobs();
            Assert.True(delete.IsEffectivelyEnabled);

            ClickDeleteButton(window, delete);
            Assert.Contains(blockSet.Blocks, block => block.Id == row.Id);
            Assert.False(session.Service.IsDirty);

            session.Dialogs.ConfirmResult = true;
            ClickDeleteButton(window, delete);
            Assert.DoesNotContain(blockSet.Blocks, block => block.Id == row.Id);
            Assert.DoesNotContain(blocks.VisibleBlocks, block => block.Key == row.Key);
            Assert.DoesNotContain(row.Id, nodeSet.DisabledGlobalBlockIds);
            Assert.True(session.Service.IsDirty);
            Assert.True(blocks.IsPreviewStale);

            var saved = ProjectStore.Load(session.Service.ProjectRoot!);
            var savedBlocks = global ? saved.GlobalBlocks : saved.NodeBlocks[nodeName];
            Assert.Contains(savedBlocks.Blocks, block => block.Id == row.Id);

            session.Service.Save();
            var reloaded = ProjectStore.Load(session.Service.ProjectRoot!);
            var reloadedBlocks = global ? reloaded.GlobalBlocks : reloaded.NodeBlocks[nodeName];
            Assert.DoesNotContain(reloadedBlocks.Blocks, block => block.Id == row.Id);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Clicks the rendered delete button using headless pointer input.</summary>
    /// <param name="window">The window containing the delete button.</param>
    /// <param name="button">The delete button to activate.</param>
    private static void ClickDeleteButton(Window window, Button button)
    {
        window.UpdateLayout();
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
        Assert.NotNull(point);
        Assert.True(window.ClientSize.Width > point.Value.X && window.ClientSize.Height > point.Value.Y);
        Assert.True(point.Value.X >= 0 && point.Value.Y >= 0);

        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(point.Value, RawInputModifiers.None);
        window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Ensures the editor window carries editing controls and close command.
    /// </summary>
    [AvaloniaFact]
    public void EditorWindowHostsEditableForm()
    {
        using var session = new FrontendTestSession();
        session.Blocks.SelectedBlock = session.Blocks.Blocks[0];
        Dispatcher.UIThread.RunJobs();

        var view = new BlockEditorView { DataContext = session.Editor };
        var host = new Window { Content = view, Width = 1040, Height = 780 };
        host.Show();
        try
        {
            host.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Single(view.GetVisualDescendants().OfType<BirdConfigEditor>());

            var closeRequested = false;
            session.Editor.CloseRequested += (_, _) => closeRequested = true;
            session.Editor.CloseCommand.Execute(null);
            Assert.True(closeRequested);
        }
        finally
        {
            host.Close();
        }
    }
}
