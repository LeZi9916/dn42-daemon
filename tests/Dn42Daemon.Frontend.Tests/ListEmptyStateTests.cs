using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies that empty lists retain space and communicate their state.</summary>
public sealed class ListEmptyStateTests
{
    /// <summary>Checks that empty data lists reserve a visible area across the main workspaces.</summary>
    /// <param name="workspace">The workspace to open.</param>
    /// <param name="tab">The selected tab index, or minus one for a workspace without tabs.</param>
    /// <param name="messages">The expected messages separated by a vertical bar.</param>
    [AvaloniaTheory]
    [InlineData("fleet", -1, "暂无节点。打开项目或添加节点后在此查看。")]
    [InlineData("network", -1, "暂无期望接口。|暂无期望隧道。|暂无密钥引用。|暂无网络漂移记录。|暂无实况接口。|暂无实况隧道。")]
    [InlineData("audit", -1, "暂无审计条目。|暂无配置代次。|暂无代次文件。")]
    [InlineData("variables", -1, "当前节点没有可显示的变量。")]
    [InlineData("status", 0, "暂无配置漂移记录。")]
    [InlineData("status", 1, "暂无协议状态。")]
    [InlineData("status", 2, "暂无路由查询结果。")]
    [InlineData("status", 5, "暂无操作历史。")]
    [InlineData("push", 0, "暂无计划操作。")]
    [InlineData("push", 1, "暂无校验消息。")]
    public void EmptyListsKeepTheirMessageVisible(string workspace, int tab, string messages)
    {
        using var session = new FrontendTestSession();
        session.Variables.Variables.Clear();
        session.Network.Interfaces.Clear();
        session.Network.Tunnels.Clear();
        session.Network.Secrets.Clear();
        session.Fleet.Nodes.Clear();
        Control view = workspace switch
        {
            "fleet" => new FleetView { DataContext = session.Fleet },
            "network" => new NetworkView { DataContext = session.Network },
            "audit" => new AuditView { DataContext = session.Audit },
            "variables" => new NodeVariablesView { DataContext = session.Variables },
            "status" => new StatusView { DataContext = session.Status },
            "push" => new PushView { DataContext = session.Push },
            _ => throw new ArgumentOutOfRangeException(nameof(workspace))
        };

        var window = new Window { Content = view, Width = 1440, Height = 900 };
        window.Show();
        try
        {
            if (tab >= 0)
            {
                Assert.Single(view.GetVisualDescendants().OfType<TabControl>()).SelectedIndex = tab;
            }

            UpdateLayout(window);
            foreach (var message in messages.Split('|'))
            {
                var placeholder = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == message && text.IsEffectivelyVisible);
                Assert.True(placeholder.Bounds.Height >= 56, message);
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks that loading and clearing actual diagnostics toggles the placeholder.</summary>
    /// <returns>The asynchronous UI test.</returns>
    [AvaloniaFact]
    public async Task DiagnosticPlaceholderTracksCollectionChanges()
    {
        using var session = new FrontendTestSession();
        var view = new SecurityView { DataContext = session.Security };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        window.Show();
        try
        {
            UpdateLayout(window);
            var list = view.FindControl<ListBox>("DiagnosticChecksList");
            Assert.NotNull(list);
            var placeholder = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(),
                static text => text.Classes.Contains("listEmpty"));
            Assert.Equal(0, list.ItemCount);
            Assert.True(placeholder.IsVisible);
            Assert.True(placeholder.Bounds.Height >= 56);

            session.Connection.Diagnostics = new DiagnosticsResponse
            {
                DaemonVersion = "0.2.0",
                Checks = [new DiagnosticCheck { Id = "test", Label = "检查项", Status = DiagnosticStatus.Ok }]
            };
            await session.Security.RunDiagnosticsCommand.ExecuteAsync(null);
            UpdateLayout(window);
            Assert.Equal(1, list.ItemCount);
            Assert.False(placeholder.IsVisible);

            await session.Connection.DisconnectAsync();
            UpdateLayout(window);
            Assert.Equal(0, list.ItemCount);
            Assert.True(placeholder.IsVisible);
            Assert.True(placeholder.Bounds.Height >= 56);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks that missing peers are shown only for WireGuard tunnels.</summary>
    [AvaloniaFact]
    public void LiveTunnelPeerMessageOnlyAppearsForWireGuard()
    {
        using var session = new FrontendTestSession();
        session.Network.LiveTunnels.Add(new LiveTunnelRowViewModel(
            new TunnelLiveState { Name = "wg-empty", Kind = TunnelKind.WireGuard }, isManaged: false));
        session.Network.LiveTunnels.Add(new LiveTunnelRowViewModel(
            new TunnelLiveState { Name = "gre-empty", Kind = TunnelKind.Gre }, isManaged: false));
        var view = new NetworkView { DataContext = session.Network };
        var window = new Window { Content = view, Width = 1440, Height = 900 };
        window.Show();
        try
        {
            UpdateLayout(window);
            var placeholder = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(),
                static text => text.Text == "节点未回报 WireGuard 对端。" && text.IsEffectivelyVisible);
            Assert.True(placeholder.Bounds.Height > 0);
            var row = Assert.IsType<LiveTunnelRowViewModel>(placeholder.DataContext);
            Assert.Equal(TunnelKind.WireGuard, row.State.Kind);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Verifies that the existing Peer and configuration block placeholders remain visible without a project.</summary>
    [AvaloniaFact]
    public void ExistingPeerAndBlockEmptyStatesRetainTheirArea()
    {
        using var session = new FrontendTestSession();
        session.Blocks.Load(null);
        var window = new Window { Width = 1440, Height = 900 };
        window.Show();
        try
        {
            (Control View, string Message)[] cases =
            [
                (new BirdBlocksView { DataContext = session.Blocks }, "没有符合筛选的配置块"),
                (new PeersView { DataContext = session.Peers }, "没有可见的 Peer")
            ];
            foreach (var (view, message) in cases)
            {
                window.Content = view;
                UpdateLayout(window);
                var heading = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(),
                    text => text.Text == message && text.IsEffectivelyVisible);
                var placeholder = Assert.IsType<StackPanel>(heading.Parent);
                Assert.True(placeholder.Bounds.Height >= 56);
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks that empty network detail sections retain their height in the details window.</summary>
    [AvaloniaFact]
    public void NetworkDetailsWithNoReportedValuesShowPlaceholders()
    {
        var window = new NetworkResourceDetailsWindow
        {
            DataContext = new NetworkResourceDetailsViewModel
            {
                ResourceLabel = "隧道",
                Name = "wg-empty",
                NodeName = "cn1",
                KindLabel = "WireGuard",
                StateLabel = "up",
                IsWireGuard = true,
                ProtocolTitle = "协议属性",
                ImportStatus = string.Empty
            }
        };
        window.Show();
        try
        {
            UpdateLayout(window);
            var placeholders = window.GetVisualDescendants().OfType<TextBlock>()
                .Where(static text => text.IsEffectivelyVisible && text.Classes.Contains("listEmpty"))
                .ToList();
            Assert.Equal(4, placeholders.Count);
            Assert.All(placeholders, placeholder => Assert.True(placeholder.Bounds.Height >= 56));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Processes deferred bindings and arranges the window.</summary>
    /// <param name="window">The headless window under test.</param>
    private static void UpdateLayout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
