using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for main window smoke.
/// </summary>
public sealed class MainWindowSmokeTests
{
    /// <summary>
    /// Performs main window renders shell and navigates.
    /// </summary>
    [AvaloniaFact]
    public void MainWindowRendersShellAndNavigates()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();

        var window = new MainWindow
        {
            DataContext = main
        };

        window.Show();
        try
        {
            Assert.True(window.IsVisible);
            Assert.NotNull(window.Background);
            Assert.Equal("dn42", main.ProjectName);
            Assert.True(main.IsConnected);

            var projectNameText = window.FindControl<TextBlock>("ProjectNameText");
            Assert.NotNull(projectNameText);
            Assert.Equal("dn42", projectNameText!.Text);

            var card = window.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("card"));
            Assert.NotNull(card);
            Assert.NotNull(card!.Background);

            var fleetNav = window.FindControl<Button>("FleetNav");
            var peersNav = window.FindControl<Button>("PeersNav");
            var blocksNav = window.FindControl<Button>("BlocksNav");
            var variablesNav = window.FindControl<Button>("VariablesNav");
            var networkNav = window.FindControl<Button>("NetworkNav");
            var pushNav = window.FindControl<Button>("PushNav");
            var statusNav = window.FindControl<Button>("StatusNav");
            var auditNav = window.FindControl<Button>("AuditNav");
            var securityNav = window.FindControl<Button>("SecurityNav");
            var settingsNav = window.FindControl<Button>("SettingsNav");
            Assert.NotNull(fleetNav);
            Assert.NotNull(peersNav);
            Assert.NotNull(blocksNav);
            Assert.NotNull(variablesNav);
            Assert.NotNull(networkNav);
            Assert.NotNull(pushNav);
            Assert.NotNull(statusNav);
            Assert.NotNull(auditNav);
            Assert.NotNull(securityNav);
            Assert.NotNull(settingsNav);
            Assert.Contains("active", fleetNav!.Classes);
            Assert.DoesNotContain("active", peersNav!.Classes);
            Assert.DoesNotContain("active", blocksNav!.Classes);
            Assert.DoesNotContain("active", variablesNav!.Classes);
            Assert.DoesNotContain("active", networkNav!.Classes);
            Assert.True(pushNav!.IsEnabled);
            Assert.True(statusNav!.IsEnabled);
            Assert.True(auditNav!.IsEnabled);
            Assert.True(securityNav!.IsEnabled);

            var nodeSelector = window.FindControl<ComboBox>("NodeSelector");
            Assert.NotNull(nodeSelector);
            Assert.True(nodeSelector!.IsEnabled);
            Assert.Same(main.Fleet.SelectedNode, nodeSelector.SelectedItem);

            var targetNode = main.Fleet.Nodes.Last();
            nodeSelector.SelectedItem = targetNode;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(targetNode.Name, main.Blocks.SelectedNodeName);
            Assert.Equal(targetNode.Name, main.Push.SelectedNodeName);

            var content = window.FindControl<ContentControl>("MainContent");
            Assert.NotNull(content);
            Assert.IsType<FleetViewModel>(content!.Content);
            window.UpdateLayout();
            AssertViewPresent<FleetView>(content);

            main.ShowPeersCommand.Execute(null);
            Assert.IsType<PeersViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<PeersView>(content);
            Assert.Contains("active", peersNav.Classes);

            main.ShowBlocksCommand.Execute(null);
            Assert.IsType<BirdBlocksViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<BirdBlocksView>(content);
            Assert.Contains("active", blocksNav.Classes);
            Assert.DoesNotContain("active", fleetNav.Classes);

            main.ShowVariablesCommand.Execute(null);
            Assert.IsType<NodeVariablesViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<NodeVariablesView>(content);
            Assert.Contains("active", variablesNav.Classes);

            main.ShowPushCommand.Execute(null);
            Assert.IsType<PushViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<PushView>(content);
            Assert.Contains("active", pushNav.Classes);

            main.ShowStatusCommand.Execute(null);
            Assert.IsType<StatusViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<StatusView>(content);
            Assert.Contains("active", statusNav.Classes);

            main.ShowNetworkCommand.Execute(null);
            Assert.IsType<NetworkViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<NetworkView>(content);
            Assert.Contains("active", networkNav.Classes);

            main.ShowAuditCommand.Execute(null);
            Assert.IsType<AuditViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<AuditView>(content);
            Assert.Contains("active", auditNav.Classes);

            main.ShowSecurityCommand.Execute(null);
            Assert.IsType<SecurityViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<SecurityView>(content);
            Assert.Contains("active", securityNav.Classes);

            main.ShowSettingsCommand.Execute(null);
            Assert.IsType<SettingsViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<SettingsView>(content);
            Assert.Contains("active", settingsNav.Classes);

            main.ShowFleetCommand.Execute(null);
            Assert.IsType<FleetViewModel>(content.Content);
            window.UpdateLayout();
            AssertViewPresent<FleetView>(content);

            // Every visible node-list column has a drag handle for resizing, and the name column
            // keeps its own width so narrow windows scroll instead of crushing it.
            var resizeGrips = content.GetVisualDescendants()
                .OfType<Border>()
                .Count(border => string.Equals(
                    Avalonia.Automation.AutomationProperties.GetName(border),
                    "调整列宽",
                    StringComparison.Ordinal));
            Assert.True(
                resizeGrips >= main.Fleet.VisibleColumns.Count,
                $"expected at least {main.Fleet.VisibleColumns.Count} column resize grips, found {resizeGrips}");
            Assert.True(main.Fleet.NameColumnWidth >= NodeListColumnViewModel.MinNameColumnWidth);
            Assert.True(main.Fleet.TableContentWidth > main.Fleet.NameColumnWidth);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks that every workspace fits the shell at the supported viewport sizes.</summary>
    /// <param name="width">The logical desktop width.</param>
    /// <param name="height">The logical desktop height.</param>
    [AvaloniaTheory]
    [InlineData(1280, 800)]
    [InlineData(1440, 900)]
    [InlineData(1920, 1080)]
    public void EveryWorkspaceFitsItsViewport(int width, int height)
    {
        using var session = new FrontendTestSession();
        using var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = width, Height = height };
        window.Show();
        try
        {
            var content = window.FindControl<TransitioningContentControl>("MainContent")!;
            content.PageTransition = null;
            foreach (var command in new System.Windows.Input.ICommand[]
                     {
                         main.ShowFleetCommand, main.ShowPeersCommand, main.ShowBlocksCommand, main.ShowVariablesCommand,
                         main.ShowNetworkCommand, main.ShowPushCommand, main.ShowStatusCommand, main.ShowAuditCommand,
                         main.ShowSecurityCommand, main.ShowSettingsCommand
                     })
            {
                command.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var workspace = Assert.Single(content.GetVisualDescendants().OfType<Control>(),
                    element => element.Classes.Contains("workspace") && element.IsEffectivelyVisible);
                Assert.Equal(width < 1440 ? 16 : 24, workspace.Margin.Left);
                var heading = Assert.Single(workspace.GetVisualDescendants().OfType<TextBlock>(),
                    element => element.Classes.Contains("pageTitle") && element.IsEffectivelyVisible);
                var workspaceOrigin = workspace.TranslatePoint(new Point(0, 0), content)!.Value;
                var workspaceEnd = workspaceOrigin.X + workspace.Bounds.Width;
                Assert.True(workspaceEnd <= content.Bounds.Width + 1, heading.Text);

                foreach (var toolbar in workspace.GetVisualDescendants().OfType<WrapPanel>()
                             .Where(element => element.Classes.Contains("workspaceActions") && element.IsEffectivelyVisible))
                {
                    var actionEnd = toolbar.TranslatePoint(new Point(toolbar.Bounds.Width, 0), content)!.Value.X;
                    Assert.True(actionEnd <= workspaceEnd + 1, heading.Text);
                    foreach (var button in toolbar.Children.OfType<Button>())
                    {
                        Assert.True(button.Bounds.Height >= 28);
                    }
                }
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Ensures the sidebar footer stays visible at the declared minimum window height.
    /// </summary>
    [AvaloniaFact]
    public void SidebarFitsAtMinimumWindowSize()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 800 };

        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var footer = window.FindControl<StackPanel>("SidebarFooter");
            var statusBar = window.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(border => border.Classes.Contains("statusBar"));
            Assert.NotNull(footer);
            Assert.NotNull(statusBar);

            var footerBottom = footer!.TranslatePoint(new Point(0, footer.Bounds.Height), window)!.Value.Y;
            var statusBarTop = statusBar!.TranslatePoint(new Point(0, 0), window)!.Value.Y;
            Assert.True(
                footerBottom <= statusBarTop + 1,
                $"sidebar footer bottom {footerBottom:F1} exceeds status bar top {statusBarTop:F1}");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Performs assert view present.
    /// </summary>
    /// <param name="content">The content.</param>
    private static void AssertViewPresent<TView>(ContentControl content)
        where TView : Control
    {
        Assert.Contains(content.GetVisualDescendants(), visual => visual is TView);
    }

    /// <summary>
    /// Performs connected pages are disabled without connection.
    /// </summary>
    [AvaloniaFact]
    public void ConnectedPagesAreDisabledWithoutConnection()
    {
        using var session = new FrontendTestSession();
        session.Connection.DisconnectAsync().GetAwaiter().GetResult();
        var main = session.CreateMainViewModel();

        Assert.False(main.IsConnected);
        Assert.False(main.ShowPushCommand.CanExecute(null));
        Assert.False(main.ShowStatusCommand.CanExecute(null));

        var window = new MainWindow
        {
            DataContext = main
        };

        window.Show();
        try
        {
            window.UpdateLayout();
            var pushNav = window.FindControl<Button>("PushNav");
            var statusNav = window.FindControl<Button>("StatusNav");
            Assert.NotNull(pushNav);
            Assert.NotNull(statusNav);
            Assert.False(pushNav!.IsEnabled);
            Assert.False(statusNav!.IsEnabled);
        }
        finally
        {
            window.Close();
        }
    }
}
