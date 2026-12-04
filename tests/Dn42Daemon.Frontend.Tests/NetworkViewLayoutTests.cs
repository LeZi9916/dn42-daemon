using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Layout-level checks for the network page.
/// </summary>
public sealed class NetworkViewLayoutTests
{
    /// <summary>Verifies the secret reference dropdown filters the local value column.</summary>
    [AvaloniaFact]
    public void SecretReferenceDropdownFiltersByLocalValue()
    {
        using var session = new FrontendTestSession();
        session.SecretVault.SetValue("cn1", "alpha-private", WireGuardKeyGenerator.Generate().PrivateKey);
        session.Service.UpdateNodeResources("cn1", [],
        [
            new TunnelDesired
            {
                Id = "wg-alpha", Name = "wg-alpha", Kind = TunnelKind.WireGuard,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "alpha-private" }
            },
            new TunnelDesired
            {
                Id = "wg-beta", Name = "wg-beta", Kind = TunnelKind.WireGuard,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "beta-private" }
            }
        ]);
        session.Network.SelectedNodeName = "cn1";

        var view = new NetworkView { DataContext = session.Network };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var filter = view.FindControl<ComboBox>("SecretReferenceFilter")!;
            var references = view.FindControl<ListBox>("SecretReferencesList")!;
            var options = filter.Items.OfType<SecretReferenceFilterOption>().ToArray();
            Assert.Equal(["全部", "未设置", "已设置"], options.Select(static option => option.Label));
            Assert.Same(options[0], filter.SelectedItem);
            Assert.Equal(2, references.ItemCount);

            filter.SetCurrentValue(ComboBox.SelectedItemProperty, options[1]);
            var unset = Assert.Single(references.Items.OfType<SecretRowViewModel>());
            Assert.Equal("beta-private", unset.SecretId);
            Assert.Equal("未设置", unset.LocalValueLabel);

            filter.SetCurrentValue(ComboBox.SelectedItemProperty, options[2]);
            var set = Assert.Single(references.Items.OfType<SecretRowViewModel>());
            Assert.Equal("alpha-private", set.SecretId);
            Assert.Equal("已设置", set.LocalValueLabel);

            filter.SetCurrentValue(ComboBox.SelectedItemProperty, options[0]);
            Assert.Equal(2, references.ItemCount);
            Assert.Equal(2, session.Network.Secrets.Count);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Verifies that typed searches by tunnel ID or name preserve checked assignments on the active node.</summary>
    [AvaloniaFact]
    public void WireGuardKeyDialogAppliesPrivateKeyToSelectedTunnelsOnItsNode()
    {
        using var session = new FrontendTestSession();
        session.Service.UpdateNodeResources("cn1", [],
        [
            new TunnelDesired
            {
                Id = "tunnel-alpha", Name = "wg-a", Kind = TunnelKind.WireGuard, DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "alpha-private" }
            },
            new TunnelDesired
            {
                Id = "tunnel-beta", Name = "wg-b", Kind = TunnelKind.WireGuard, DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "beta-private" }
            },
            new TunnelDesired
            {
                Id = "vpn-tunnel-old", Name = "vpn-tunnel-old", Kind = TunnelKind.WireGuard, DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "old-private" }
            }
        ]);
        session.Service.UpdateNodeResources("cn2", [],
        [
            new TunnelDesired
            {
                Id = "tunnel-gamma", Name = "wg-c", Kind = TunnelKind.WireGuard, DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "gamma-private" }
            }
        ]);

        var network = new NetworkView { DataContext = session.Network };
        Assert.NotNull(network.FindControl<Button>("ManageWireGuardKeysButton"));
        var store = new ProjectWireGuardKeys(session.Service.ProjectRoot!);
        var key = WireGuardKeyGenerator.Generate();
        store.Add("shared", key.PrivateKey, privateNodeName: "cn1");
        store.Add("other-node", WireGuardKeyGenerator.Generate().PrivateKey, privateNodeName: "cn2");
        var manager = new WireGuardKeysViewModel(session.Service.Snapshot!, store, session.Dialogs, "cn1");
        var window = new WireGuardKeysWindow { DataContext = manager };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var apply = window.FindControl<Button>("ApplyTargetsButton")!;
            Assert.False(apply.IsEffectivelyEnabled);
            Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(),
                block => block.IsVisible && block.Text == key.PublicKey);
            var keys = window.FindControl<ListBox>("ProjectKeysList")!;
            Assert.Equal("shared", Assert.Single(keys.Items.OfType<WireGuardKeyRow>()).Name);
            var targets = window.FindControl<ItemsControl>("TargetsList")!;
            Assert.Equal(3, targets.ItemCount);

            var search = window.FindControl<TextBox>("TunnelSearchBox")!;
            Assert.True(search.Focus());
            window.KeyTextInput(" TUNNEL-* ");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["cn1 / wg-a", "cn1 / wg-b"],
                targets.Items.OfType<WireGuardKeyTargetRow>().Select(static target => target.Label));

            search.SelectAll();
            window.KeyTextInput(" ALPHA ");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal("cn1 / wg-a", Assert.Single(targets.Items.OfType<WireGuardKeyTargetRow>()).Label);
            Click(window, Assert.Single(targets.GetVisualDescendants().OfType<CheckBox>()));

            search.SetCurrentValue(TextBox.TextProperty, "gamma");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Empty(targets.Items);

            search.SetCurrentValue(TextBox.TextProperty, "wg-b");
            Assert.Equal("cn1 / wg-b", Assert.Single(targets.Items.OfType<WireGuardKeyTargetRow>()).Label);

            search.SetCurrentValue(TextBox.TextProperty, "tunnel-bet?");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal("cn1 / wg-b", Assert.Single(targets.Items.OfType<WireGuardKeyTargetRow>()).Label);
            Click(window, Assert.Single(targets.GetVisualDescendants().OfType<CheckBox>()));

            Assert.True(apply.IsEffectivelyEnabled);
            Click(window, apply);
            var saved = Assert.Single(store.List(), static key => key.Name == "shared");
            Assert.Equal(["alpha-private", "beta-private"], saved.Targets.Select(static target => target.SecretId));
            Assert.False(apply.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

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

    /// <summary>Checks status colors and table alignment in both desktop themes.</summary>
    /// <param name="dark">Whether to use the dark theme.</param>
    /// <param name="width">The window width used to render the tables.</param>
    /// <returns>The rendered layout verification task.</returns>
    [AvaloniaTheory]
    [InlineData(false, 900)]
    [InlineData(true, 1440)]
    public async Task NetworkTablesAlignAndColorStatusByAdministrativeState(bool dark, int width)
    {
        using var session = new FrontendTestSession();
        session.Service.UpdateNodeResources("cn1",
            [
                new InterfaceDesired { Id = "state-up", Name = "state-up", Kind = InterfaceKind.Dummy, DesiredState = DesiredPresence.Up },
                new InterfaceDesired { Id = "state-down", Name = "state-down", Kind = InterfaceKind.Dummy, DesiredState = DesiredPresence.Down }
            ],
            [
                new TunnelDesired
                {
                    Id = "wg-up", Name = "wg-up", Kind = TunnelKind.WireGuard, DesiredState = DesiredPresence.Up,
                    WireGuard = new WireGuardSettings { PrivateKeyRef = "wg-up-key" }
                },
                new TunnelDesired
                {
                    Id = "wg-down", Name = "wg-down", Kind = TunnelKind.WireGuard, DesiredState = DesiredPresence.Down,
                    WireGuard = new WireGuardSettings { PrivateKeyRef = "wg-down-key" }
                }
            ]);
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
            ],
            Tunnels =
            [
                new TunnelLiveState { Name = "wg-unmanaged", Kind = TunnelKind.WireGuard, Exists = true, Up = true, WireGuardListenPort = 51820 },
                new TunnelLiveState { Name = "wg-down", Kind = TunnelKind.WireGuard, Exists = true, WireGuardListenPort = 51820 },
                new TunnelLiveState { Name = "wg-missing", Kind = TunnelKind.WireGuard }
            ]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);

        var view = new NetworkView { DataContext = session.Network };
        var window = new Window
        {
            Content = view,
            Width = width,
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
            Assert.Equal(StatusColor(desiredUp), StatusColor(GetStatusChip<TunnelRowViewModel>(view, "up")));
            Assert.Equal(StatusColor(desiredDown), StatusColor(GetStatusChip<TunnelRowViewModel>(view, "down")));
            Assert.Equal(StatusColor(liveUp), StatusColor(GetStatusChip<LiveTunnelRowViewModel>(view, "up")));
            Assert.Equal(StatusColor(liveDown), StatusColor(GetStatusChip<LiveTunnelRowViewModel>(view, "down")));
            Assert.Equal(StatusColor(missing), StatusColor(GetStatusChip<LiveTunnelRowViewModel>(view, "不存在")));

            AssertColumnsAlign(view, "DesiredInterfacesList");
            AssertColumnsAlign(view, "DesiredTunnelsList");
            AssertColumnsAlign(view, "LiveInterfacesList");
            AssertColumnsAlign(view, "LiveTunnelsList");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Verifies pointer selection, table-specific batch commands, and live resource details.</summary>
    /// <returns>The asynchronous layout test.</returns>
    [AvaloniaFact]
    public async Task LiveDetailButtonsOpenDetailsAndCheckboxesSelectResources()
    {
        using var session = new FrontendTestSession();
        using var main = session.CreateMainViewModel();
        session.Fleet.SelectedNode = session.Fleet.Nodes.Single(static node => node.Name == "cn1");
        session.Network.SelectedNodeName = "cn1";
        session.Service.UpdateNodeResources("cn1",
            [new InterfaceDesired { Id = "dummy-existing", Name = "dummy-existing", Kind = InterfaceKind.Dummy }],
            [
                new TunnelDesired
                {
                    Id = "wg-existing", Name = "wg-existing", Kind = TunnelKind.WireGuard,
                    WireGuard = new WireGuardSettings { PrivateKeyRef = "wg-existing-key" }
                }
            ]);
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
                Name = "wg0", Kind = TunnelKind.WireGuard, Exists = true, WireGuardListenPort = 51820, WireGuardFwMark = 0xca6c,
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
            Assert.Contains(new NetworkDetailField("FwMark", "0xca6c"), details.Protocol);
            var peer = Assert.Single(details.Peers);
            Assert.Contains(new NetworkDetailField("AllowedIPs", "2001:db8::/64"), peer.Fields);
            Assert.Contains(new NetworkDetailField("最近握手", "2026-05-01T08:00:00Z"), peer.Fields);
            Assert.Contains(new NetworkDetailField("发送", "5,678 字节"), peer.Fields);

            var checkBoxes = view.GetVisualDescendants().OfType<CheckBox>()
                .Where(static item => item.DataContext is NetworkResourceRowViewModel).ToArray();
            Assert.Equal(4, checkBoxes.Length);
            foreach (var row in checkBoxes)
            {
                Click(window, row);
                Assert.True(Assert.IsAssignableFrom<NetworkResourceRowViewModel>(row.DataContext).IsSelected);
            }

            Assert.True(session.Network.DisableSelectedDesiredCommand.CanExecute(null));
            var interfaceImport = GetBatchButton(view, LiveResourceKind.Interface, "批量导入项目");
            var tunnelImport = GetBatchButton(view, LiveResourceKind.Tunnel, "批量导入项目");
            Assert.True(interfaceImport.IsEffectivelyEnabled);
            Assert.True(tunnelImport.IsEffectivelyEnabled);
            var clearTunnels = GetBatchButton(view, LiveResourceKind.Tunnel, "取消选择");
            Assert.True(clearTunnels.IsEffectivelyEnabled);
            Click(window, clearTunnels);
            Assert.False(Assert.Single(session.Network.LiveTunnels).IsSelected);
            Assert.True(interfaceImport.IsEffectivelyEnabled);
            Assert.False(tunnelImport.IsEffectivelyEnabled);
            Click(window, GetBatchButton(view, LiveResourceKind.Tunnel, "全选可导入隧道"));
            Assert.True(tunnelImport.IsEffectivelyEnabled);

            Click(window, tunnelImport);
            Assert.Contains(session.Network.Tunnels, static row => row.Name == "wg0");
            Assert.DoesNotContain(session.Network.Interfaces, static row => row.Name == "dummy0");
            Assert.False(session.Network.HasError, session.Network.ErrorText);
            Assert.True(session.Network.IsLiveLoaded);
            Assert.Equal("cn1", session.Network.SelectedNodeName);
            var liveInterface = Assert.Single(session.Network.LiveInterfaces);
            Assert.True(liveInterface.CanImport, liveInterface.ImportIssue);
            Assert.True(liveInterface.IsSelected);
            Assert.True(interfaceImport.Command!.CanExecute(interfaceImport.CommandParameter));
            Assert.True(interfaceImport.IsEffectivelyEnabled);
            Assert.False(tunnelImport.IsEffectivelyEnabled);
            Click(window, interfaceImport);
            Assert.Contains(session.Network.Interfaces, static row => row.Name == "dummy0");
            Assert.False(interfaceImport.IsEffectivelyEnabled);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks that a full WireGuard handshake timestamp and transfer counters fit in separate columns.</summary>
    /// <param name="width">The width of the test window.</param>
    [AvaloniaTheory]
    [InlineData(680)]
    [InlineData(1440)]
    public void LivePeerHandshakeAndTransferFitWithoutOverlapping(int width)
    {
        using var session = new FrontendTestSession();
        var tunnel = new LiveTunnelRowViewModel(new TunnelLiveState
        {
            Name = "wg0",
            Kind = TunnelKind.WireGuard,
            Exists = true,
            Peers =
            [
                new WireGuardPeerState
                {
                    PublicKey = Convert.ToBase64String(new byte[32]),
                    Endpoint = "[2001:db8::1234:5678:abcd:ef01]:51820",
                    LatestHandshake = "2026-05-01T08:00:00.0000000Z",
                    TransferRx = long.MaxValue,
                    TransferTx = long.MaxValue
                }
            ]
        }, isManaged: false);
        session.Network.LiveTunnels.Add(tunnel);
        var peer = Assert.Single(tunnel.Peers);
        var view = new NetworkView { DataContext = session.Network };
        var window = new Window { Content = view, Width = width, Height = 900 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var labels = view.GetVisualDescendants().OfType<TextBlock>()
                .Where(label => ReferenceEquals(label.DataContext, peer)).ToArray();
            var handshake = Assert.Single(labels, label => label.Text == $"握手 {peer.HandshakeLabel}");
            var transfer = Assert.Single(labels, label => label.Text == peer.TransferLabel);
            Assert.InRange(handshake.TextLayout.Width, 1, handshake.Bounds.Width);
            Assert.InRange(transfer.TextLayout.Width, 1, transfer.Bounds.Width);
            Assert.True(handshake.Bounds.Right < transfer.Bounds.Left);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks resource selection throughout each checkbox target in the main window.</summary>
    /// <param name="dark">Whether to render the dark theme.</param>
    /// <param name="width">The width of the main window.</param>
    /// <returns>The asynchronous pointer selection verification.</returns>
    [AvaloniaTheory]
    [InlineData(false, 1280)]
    [InlineData(true, 1440)]
    public async Task ResourceCheckboxTargetsToggleSelection(bool dark, int width)
    {
        using var session = new FrontendTestSession();
        using var main = session.CreateMainViewModel();
        session.Service.UpdateNodeResources("cn1",
            [new InterfaceDesired { Id = "dummy0", Name = "dummy0", Kind = InterfaceKind.Dummy }],
            [
                new TunnelDesired
                {
                    Id = "gre0", Name = "gre0", Kind = TunnelKind.Gre,
                    Gre = new GreSettings { Local = "192.0.2.1", Remote = "192.0.2.2" }
                }
            ]);
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 0);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Interfaces =
            [
                new NetworkInterfaceState { Name = "dummy0", Kind = InterfaceKind.Dummy, Exists = true },
                new NetworkInterfaceState { Name = "dummy1", Kind = InterfaceKind.Dummy, Exists = true }
            ],
            Tunnels =
            [
                new TunnelLiveState { Name = "gre0", Kind = TunnelKind.Gre, Exists = true },
                new TunnelLiveState
                {
                    Name = "gre1", Kind = TunnelKind.Gre, Exists = true,
                    LocalEndpoint = "192.0.2.1", RemoteEndpoint = "192.0.2.2"
                }
            ]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        var window = new MainWindow
        {
            DataContext = main,
            Width = width,
            Height = 900,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light
        };
        window.Show();
        try
        {
            main.ShowNetworkCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var view = Assert.Single(window.GetVisualDescendants().OfType<NetworkView>());
            var checkBoxes = view.GetVisualDescendants().OfType<CheckBox>()
                .Where(static item => item.DataContext is NetworkResourceRowViewModel).ToArray();
            Assert.Equal(6, checkBoxes.Length);
            foreach (var checkBox in checkBoxes)
            {
                var row = Assert.IsAssignableFrom<NetworkResourceRowViewModel>(checkBox.DataContext);
                Assert.True(checkBox.IsEffectivelyEnabled);
                foreach (var point in new[] { new Point(2, 2), new Point(10, 16), new Point(26, 24) })
                {
                    Click(window, checkBox, point);
                    Assert.True(row.IsSelected, $"{row.GetType().Name} did not select at {point}.");
                    Assert.True(checkBox.IsChecked);
                    Click(window, checkBox, point);
                    Assert.False(row.IsSelected, $"{row.GetType().Name} did not clear at {point}.");
                    Assert.False(checkBox.IsChecked);
                }
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks that row and header columns share their actual widths.</summary>
    /// <param name="view">The network view.</param>
    /// <param name="listName">The name of the table's items control.</param>
    private static void AssertColumnsAlign(NetworkView view, string listName)
    {
        var list = Assert.IsType<ItemsControl>(view.FindControl<ItemsControl>(listName));
        var container = Assert.IsType<StackPanel>(list.Parent);
        var header = Assert.IsType<Grid>(container.Children.OfType<Border>().Single().Child);
        var rows = list.GetVisualDescendants().OfType<Border>().Where(static cell => cell.Classes.Contains("tableRow"));
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var cells = row.GetVisualDescendants().OfType<Grid>()
                .First(grid => grid.ColumnDefinitions.Count == header.ColumnDefinitions.Count);
            Assert.Equal(header.ColumnDefinitions.Select(static column => column.ActualWidth),
                cells.ColumnDefinitions.Select(static column => column.ActualWidth));
        }
    }

    /// <summary>Finds a batch button in one live resource table.</summary>
    /// <param name="view">The network view.</param>
    /// <param name="kind">The table that owns the button.</param>
    /// <param name="label">The text displayed by the button.</param>
    /// <returns>The matching batch button.</returns>
    private static Button GetBatchButton(NetworkView view, LiveResourceKind kind, string label)
    {
        return Assert.Single(view.GetVisualDescendants().OfType<Button>(),
            button => Equals(button.CommandParameter, kind) && Equals(button.Content, label));
    }

    /// <summary>Brings a table control into view and clicks it using a simulated mouse.</summary>
    /// <param name="window">The window hosting the network view.</param>
    /// <param name="control">The control to click.</param>
    /// <param name="localPoint">The point within the control, or null to click its center.</param>
    private static void Click(Window window, Control control, Point? localPoint = null)
    {
        var scroller = control.GetVisualAncestors().OfType<ScrollViewer>().LastOrDefault();
        if (scroller is not null)
        {
            var position = control.TranslatePoint(default, scroller);
            Assert.NotNull(position);
            scroller.Offset = new Vector(scroller.Offset.X, scroller.Offset.Y + position.Value.Y - (scroller.Viewport.Height / 2));
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        var point = control.TranslatePoint(localPoint ?? new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window);
        Assert.NotNull(point);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
        window.MouseMove(point.Value, RawInputModifiers.None);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
        window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Locates the chip for a specific resource state in the chosen table.</summary>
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
