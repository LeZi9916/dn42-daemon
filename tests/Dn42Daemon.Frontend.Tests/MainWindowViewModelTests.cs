using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for main window view model.
/// </summary>
public sealed class MainWindowViewModelTests
{
    /// <summary>
    /// Opening a different project closes an existing connection even if the node name is the same.
    /// </summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task SwitchProjectDisconnectsSameNamedNode()
    {
        using var session = new FrontendTestSession();
        using var other = new TemporaryProject();
        var main = session.CreateMainViewModel();
        var otherProject = new ProjectService();
        otherProject.Import(TestPaths.RefsRoot, other.Root);
        session.Dialogs.FolderResult = other.Root;
        Assert.True(session.Connection.IsNodeConnected("cn1"));

        await main.OpenProjectCommand.ExecuteAsync(null);

        Assert.Equal(other.Root, session.Service.ProjectRoot);
        Assert.Contains(main.Fleet.Nodes, node => node.Name == "cn1");
        Assert.False(session.Connection.IsNodeConnected("cn1"));
    }

    /// <summary>Shows the authenticated node in the SSH security status.</summary>
    [Fact]
    public void SecurityStatusDescribesTheVerifiedSshNode()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();

        Assert.Equal("SSH · 已验证 cn1", main.SessionSecurityText);
    }

    /// <summary>
    /// Auto load tracks dirty state and saves.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task AutoLoadTracksDirtyStateAndSaves()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();

        Assert.True(main.IsProjectLoaded);
        Assert.Equal("dn42", main.ProjectName);
        Assert.IsType<FleetViewModel>(main.CurrentPage);
        Assert.False(main.SaveProjectCommand.CanExecute(null));

        main.ShowBlocksCommand.Execute(null);
        Assert.IsType<BirdBlocksViewModel>(main.CurrentPage);
        Assert.True(main.IsBlocksSelected);
        Assert.False(main.IsFleetSelected);

        main.Blocks.SelectedNodeName = "cn1";
        var target = main.Blocks.Blocks.First(static block => block.IsNode && block.Id == "node.id");
        main.Blocks.SelectedBlock = target;
        main.Blocks.BlockEditor.Content += "\n# main-window-edit\n";

        Assert.True(session.Service.IsDirty);
        Assert.True(main.IsProjectDirty);
        Assert.True(main.SaveProjectCommand.CanExecute(null));

        await main.SaveProjectCommand.ExecuteAsync(null);

        Assert.False(session.Service.IsDirty);
        Assert.False(main.IsProjectDirty);
        Assert.False(main.SaveProjectCommand.CanExecute(null));

        var reloaded = new ProjectService();
        reloaded.Load(session.ProjectRoot);
        var stored = reloaded.Snapshot!.NodeBlocks["cn1"].Blocks
            .Single(block => string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        Assert.Contains("main-window-edit", stored.Content, StringComparison.Ordinal);
    }

    /// <summary>
    /// Selecting node in blocks updates fleet selection.
    /// </summary>
    [Fact]
    public void SelectingNodeInBlocksUpdatesFleetSelection()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();

        main.Blocks.SelectedNodeName = "jp1";

        Assert.NotNull(main.Fleet.SelectedNode);
        Assert.Equal("jp1", main.Fleet.SelectedNode!.Name);
        Assert.Equal("jp1", main.Push.SelectedNodeName);
    }

    /// <summary>
    /// Selecting fleet node synchronizes editor and push pages.
    /// </summary>
    [Fact]
    public void SelectingFleetNodeSynchronizesEditorAndPushPages()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var target = main.Fleet.Nodes.Last();

        main.Fleet.SelectedNode = target;

        Assert.Equal(target.Name, main.Blocks.SelectedNodeName);
        Assert.Equal(target.Name, main.Variables.SelectedNodeName);
        Assert.Equal(target.Name, main.Push.SelectedNodeName);

        main.Variables.SelectedNodeName = main.Fleet.Nodes.First().Name;
        Assert.Equal(main.Variables.SelectedNodeName, main.Fleet.SelectedNode!.Name);
        Assert.Equal(main.Variables.SelectedNodeName, main.Blocks.SelectedNodeName);
    }

    /// <summary>
    /// Disconnect disables connected navigation.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DisconnectDisablesConnectedNavigation()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();

        Assert.True(main.IsConnected);
        Assert.True(main.ShowPushCommand.CanExecute(null));
        Assert.True(main.ShowStatusCommand.CanExecute(null));

        await session.Connection.DisconnectAsync();

        Assert.False(main.IsConnected);
        Assert.False(main.ShowPushCommand.CanExecute(null));
        Assert.False(main.ShowStatusCommand.CanExecute(null));
        Assert.Contains("未连接", main.ConnectionSummary, StringComparison.Ordinal);
    }
}
