using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Layout-level checks for the network page.
/// </summary>
public sealed class NetworkViewLayoutTests
{
    /// <summary>
    /// Checks the live-state card presents the current endpoint and keeps its rows bounded.
    /// </summary>
    [AvaloniaFact]
    public void LiveStateCardShowsTheEndpointAndUsesAutoRows()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };

        window.Show();
        try
        {
            main.ShowNetworkCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var networkView = window.GetVisualDescendants().OfType<NetworkView>().Single();
            var grid = networkView.FindControl<Grid>("LiveStateGrid");
            Assert.NotNull(grid);
            Assert.Equal(4, grid!.RowDefinitions.Count);
            Assert.Equal(GridLength.Auto, grid.RowDefinitions[3].Height);
            Assert.Contains(grid.GetVisualDescendants().OfType<TextBlock>(),
                static block => block.Text?.Contains("/v2/network/state", StringComparison.Ordinal) == true);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks colors for desired and live interface states in both desktop themes.</summary>
    /// <param name="dark">Whether to use the dark theme.</param>
    /// <returns>The rendered color verification task.</returns>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterfaceStatusColorFollowsUpAndDownInsteadOfManagement(bool dark)
    {
        using var session = new FrontendTestSession();
        session.Service.UpdateNodeResources("cn1",
            [
                new InterfaceDesired { Id = "state-up", Name = "state-up", Kind = InterfaceKind.Dummy, DesiredState = DesiredPresence.Up },
                new InterfaceDesired { Id = "state-down", Name = "state-down", Kind = InterfaceKind.Dummy, DesiredState = DesiredPresence.Down }
            ], []);
        session.Network.Load(session.Service.Snapshot);
        session.Network.SelectedNodeName = "cn1";
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 5);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Interfaces =
            [
                new NetworkInterfaceState { Name = "unmanaged-up", Kind = InterfaceKind.Physical, Exists = true, Up = true },
                new NetworkInterfaceState { Name = "state-down", Kind = InterfaceKind.Dummy, Exists = true, Up = false },
                new NetworkInterfaceState { Name = "missing", Kind = InterfaceKind.Dummy, Exists = false, Up = false }
            ]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);

        var view = new NetworkView { DataContext = session.Network };
        var window = new Window
        {
            Content = view,
            Width = 1440,
            Height = 900,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var desiredUp = GetStatusChip<InterfaceRowViewModel>(view, "up");
            var desiredDown = GetStatusChip<InterfaceRowViewModel>(view, "down");
            var liveUp = GetStatusChip<LiveInterfaceRowViewModel>(view, "up");
            var liveDown = GetStatusChip<LiveInterfaceRowViewModel>(view, "down");
            var missing = GetStatusChip<LiveInterfaceRowViewModel>(view, "不存在");
            Assert.Contains("success", desiredUp.Classes);
            Assert.Contains("danger", desiredDown.Classes);
            Assert.Contains("success", liveUp.Classes);
            Assert.Contains("danger", liveDown.Classes);
            Assert.DoesNotContain("success", missing.Classes);
            Assert.DoesNotContain("danger", missing.Classes);
            Assert.Equal(StatusColor(desiredUp), StatusColor(liveUp));
            Assert.Equal(StatusColor(desiredDown), StatusColor(liveDown));
            Assert.NotEqual(StatusColor(liveUp), StatusColor(liveDown));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Verifies buttons in both live row templates and their full detail content.</summary>
    /// <returns>The asynchronous layout test.</returns>
    [AvaloniaFact]
    public async Task LiveDetailButtonsOpenDetailsAndCheckboxesSelectResources()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 0);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Interfaces = [new NetworkInterfaceState
            {
                Name = "dummy0", Kind = InterfaceKind.Dummy, Exists = true, OperationalState = "UNKNOWN",
                Addresses = ["192.0.2.5/32"], ManagedAddresses = ["192.0.2.5/32"]
            }],
            Tunnels = [new TunnelLiveState
            {
                Name = "wg0", Kind = TunnelKind.WireGuard, Exists = true, WireGuardListenPort = 51820,
                Peers = [new WireGuardPeerState
                {
                    PublicKey = Convert.ToBase64String(new byte[32]), HasPresharedKey = false,
                    Endpoint = "192.0.2.2:51820", AllowedIps = ["2001:db8::/64"],
                    LatestHandshake = "2026-05-01T08:00:00Z", TransferRx = 1234, TransferTx = 5678
                }]
            }]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        var view = new NetworkView { DataContext = session.Network };
        var window = new Window { Content = view, Width = 1440, Height = 900 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var detailButtons = view.GetVisualDescendants().OfType<Button>().Where(button => Equals(button.Content, "详情")).ToList();
            Assert.Equal(2, detailButtons.Count);
            var interfaceButton = Assert.Single(detailButtons, button => button.DataContext is LiveInterfaceRowViewModel);
            Assert.Same(session.Network.ShowInterfaceDetailsCommand, interfaceButton.Command);
            interfaceButton.Command!.Execute(interfaceButton.CommandParameter);
            var details = Assert.IsType<NetworkResourceDetailsViewModel>(session.ResourceEditor.Details);
            Assert.Contains("dummy0", details.Title, StringComparison.Ordinal);
            Assert.Contains(new NetworkDetailField("运行状态", "UNKNOWN"), details.Overview);
            Assert.Contains(new NetworkDetailField("192.0.2.5/32", "受管"), details.Addresses);

            var tunnelButton = Assert.Single(detailButtons, button => button.DataContext is LiveTunnelRowViewModel);
            Assert.Same(session.Network.ShowTunnelDetailsCommand, tunnelButton.Command);
            tunnelButton.Command!.Execute(tunnelButton.CommandParameter);
            details = Assert.IsType<NetworkResourceDetailsViewModel>(session.ResourceEditor.Details);
            Assert.Contains("wg0", details.Title, StringComparison.Ordinal);
            var peer = Assert.Single(details.Peers);
            Assert.Contains(new NetworkDetailField("AllowedIPs", "2001:db8::/64"), peer.Fields);
            Assert.Contains(new NetworkDetailField("最近握手", "2026-05-01T08:00:00Z"), peer.Fields);
            Assert.Contains(new NetworkDetailField("发送", "5,678 字节"), peer.Fields);

            var checkBox = Assert.Single(view.GetVisualDescendants().OfType<CheckBox>(),
                item => item.DataContext is LiveInterfaceRowViewModel);
            checkBox.IsChecked = true;
            Assert.True(Assert.Single(session.Network.LiveInterfaces).IsSelected);
            var import = Assert.Single(view.GetVisualDescendants().OfType<Button>(),
                button => Equals(button.Content, "批量导入项目"));
            Assert.True(import.IsEnabled);
            Assert.Same(session.Network.ImportSelectedCommand, import.Command);
            import.Command!.Execute(null);
            Assert.Equal("dummy0", Assert.Single(session.Network.Interfaces).Name);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Locates the chip for a specific interface state in the chosen table.</summary>
    /// <typeparam name="TRow">The view model type of the table row.</typeparam>
    /// <param name="view">The layout that contains the interface tables.</param>
    /// <param name="label">The state label.</param>
    /// <returns>The rendered state chip.</returns>
    private static Border GetStatusChip<TRow>(NetworkView view, string label)
    {
        return Assert.Single(view.GetVisualDescendants().OfType<Border>(),
            border => border.DataContext is TRow && border.Classes.Contains("chip") &&
                      border.Child is TextBlock text && text.Text == label);
    }

    /// <summary>Reads the actual rendered label color of an interface chip.</summary>
    /// <param name="chip">The chip containing the state label.</param>
    /// <returns>The resolved foreground color.</returns>
    private static Color StatusColor(Border chip)
    {
        var label = Assert.IsType<TextBlock>(chip.Child);
        return Assert.IsAssignableFrom<ISolidColorBrush>(label.Foreground).Color;
    }
}
