using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies project actions applied to the network resource tables.</summary>
public sealed class NetworkResourceActionsTests
{
    /// <summary>Checks that a mixed live selection is imported once and saved by the normal project flow.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact]
    public async Task BatchImportStagesOnlyEligibleResourcesAndPreservesSettings()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        session.Service.UpdateNodeResources("cn1",
            [new InterfaceDesired { Id = "existing", Name = "existing0", Kind = InterfaceKind.Dummy }], []);
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 0);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Interfaces =
            [
                new NetworkInterfaceState { Name = "existing0", Kind = InterfaceKind.Dummy, Exists = true },
                new NetworkInterfaceState { Name = "missing0", Kind = InterfaceKind.Dummy },
                new NetworkInterfaceState { Name = "lo", Exists = true, LinkType = "loopback" },
                new NetworkInterfaceState { Name = "wg0", Exists = true, LinkKind = "wireguard" },
                new NetworkInterfaceState
                {
                    Name = "eth0", Exists = true, Up = true, LinkType = "ether", Mtu = 1500,
                    Addresses = ["192.0.2.2/24", "fe80::1/64"]
                },
                new NetworkInterfaceState
                {
                    Name = "dummy0", Kind = InterfaceKind.Dummy, Exists = true,
                    Addresses = ["192.0.2.5/32", "fe80::2/64"]
                }
            ],
            Tunnels =
            [
                new TunnelLiveState
                {
                    Name = "wg0", Exists = true, Kind = TunnelKind.WireGuard, Up = true, Mtu = 1420,
                    Addresses = ["2001:db8::1/64", "fe80::3/64"], WireGuardListenPort = 51820, WireGuardFwMark = 0xca6c,
                    Peers =
                    [
                        new WireGuardPeerState
                        {
                            PublicKey = Convert.ToBase64String(new byte[32]),
                            HasPresharedKey = true, PersistentKeepalive = 25,
                            Endpoint = "[2001:db8::2]:51820", AllowedIps = ["fd00::/8"]
                        }
                    ]
                },
                new TunnelLiveState
                {
                    Name = "gre1", Exists = true, Kind = TunnelKind.Gre,
                    LocalEndpoint = "192.0.2.1", RemoteEndpoint = "192.0.2.2",
                    Ttl = 64, GreKey = 42, UnderlayInterface = "eth0"
                },
                new TunnelLiveState
                {
                    Name = "complex0", Exists = true, Kind = TunnelKind.Gre, HasUnsupportedOptions = true
                },
                new TunnelLiveState { Name = "old-wg", Exists = true, Kind = TunnelKind.WireGuard }
            ]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(null));
        session.Network.SelectLiveCommand.Execute(null);
        Assert.Equal(["dummy0", "eth0"], session.Network.LiveInterfaces.Where(row => row.IsSelected).Select(row => row.Name));
        Assert.Equal(["gre1", "wg0"], session.Network.LiveTunnels.Where(row => row.IsSelected).Select(row => row.Name));
        session.Network.ClearLiveSelectionCommand.Execute(null);
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(null));
        session.Network.SelectLiveCommand.Execute(null);
        foreach (var row in session.Network.LiveInterfaces.Cast<LiveResourceRowViewModel>().Concat(session.Network.LiveTunnels))
        {
            row.IsSelected = true;
        }
        var changes = 0;
        session.Service.NodesChanged += (_, _) => changes++;

        session.Network.ImportSelectedCommand.Execute(null);

        Assert.False(session.Network.HasError);
        Assert.True(session.Service.IsDirty);
        Assert.Equal(1, changes);
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(null));
        Assert.False(session.Network.SelectLiveCommand.CanExecute(null));
        var node = session.Service.Snapshot!.Nodes["cn1"];
        var physical = Assert.Single(node.Interfaces, item => item.Name == "eth0");
        Assert.Equal(DesiredPresence.Up, physical.DesiredState);
        Assert.True(physical.AdoptExisting);
        Assert.All(physical.Addresses, address => Assert.False(address.Owned));
        var dummy = Assert.Single(node.Interfaces, item => item.Name == "dummy0");
        Assert.Equal(DesiredPresence.Down, dummy.DesiredState);
        Assert.True(Assert.Single(dummy.Addresses).Owned);
        var wireGuard = Assert.Single(node.Tunnels, item => item.Name == "wg0");
        Assert.True(wireGuard.AdoptExisting);
        Assert.Equal(["2001:db8::1/64"], wireGuard.Addresses);
        Assert.Equal(51820, wireGuard.WireGuard!.ListenPort);
        Assert.Equal(0xca6cu, wireGuard.WireGuard.FwMark);
        var peer = Assert.Single(wireGuard.WireGuard.Peers);
        Assert.Equal(25, peer.PersistentKeepalive);
        Assert.Equal(["fd00::/8"], peer.AllowedIps);
        Assert.NotNull(peer.PresharedKeyRef);
        Assert.Equal(2, session.Network.Secrets.Count);
        Assert.All(session.Network.Secrets, secret => Assert.False(secret.HasLocalValue));
        var gre = Assert.Single(node.Tunnels, item => item.Name == "gre1");
        Assert.True(gre.AdoptExisting);
        Assert.Equal("eth0", gre.UnderlayInterface);
        Assert.Equal("192.0.2.2", gre.Gre!.Remote);
        Assert.Equal(42u, gre.Gre.Key);
        Assert.Contains("补全 WireGuard", session.Network.StatusText, StringComparison.Ordinal);

        session.Service.Save();
        session.Service.Load(session.Service.ProjectRoot!);
        Assert.Equal(3, session.Service.Snapshot!.Nodes["cn1"].Interfaces.Count);
        Assert.Equal(2, session.Service.Snapshot.Nodes["cn1"].Tunnels.Count);
        var saved = Assert.Single(session.Service.Snapshot.Nodes["cn1"].Tunnels, item => item.Name == "wg0");
        Assert.Equal(0xca6cu, saved.WireGuard!.FwMark);
    }

    /// <summary>Checks selection, refresh, and clearing when every selected live row is ineligible for import.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact]
    public async Task IneligibleLiveSelectionsSurviveRefreshAndCanBeClearedPerTable()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 0);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Interfaces = [new NetworkInterfaceState { Name = "missing0", Kind = InterfaceKind.Dummy }],
            Tunnels = [new TunnelLiveState { Name = "complex0", Kind = TunnelKind.Gre, Exists = true, HasUnsupportedOptions = true }]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        var liveInterface = Assert.Single(session.Network.LiveInterfaces);
        var liveTunnel = Assert.Single(session.Network.LiveTunnels);
        Assert.False(liveInterface.CanImport);
        Assert.False(liveTunnel.CanImport);
        liveInterface.IsSelected = true;
        liveTunnel.IsSelected = true;

        Assert.True(session.Network.ClearLiveSelectionCommand.CanExecute(null));
        Assert.True(session.Network.ClearLiveSelectionCommand.CanExecute(LiveResourceKind.Interface));
        Assert.True(session.Network.ClearLiveSelectionCommand.CanExecute(LiveResourceKind.Tunnel));
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(null));
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(LiveResourceKind.Interface));
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(LiveResourceKind.Tunnel));
        session.Network.ImportSelectedCommand.Execute(null);
        Assert.Empty(session.Service.Snapshot!.Nodes["cn1"].Interfaces);
        Assert.Empty(session.Service.Snapshot.Nodes["cn1"].Tunnels);

        await session.Network.RefreshCommand.ExecuteAsync(null);
        Assert.True(Assert.Single(session.Network.LiveInterfaces).IsSelected);
        Assert.True(Assert.Single(session.Network.LiveTunnels).IsSelected);
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(null));
        session.Network.ClearLiveSelectionCommand.Execute(LiveResourceKind.Interface);
        Assert.False(Assert.Single(session.Network.LiveInterfaces).IsSelected);
        Assert.True(Assert.Single(session.Network.LiveTunnels).IsSelected);
        Assert.False(session.Network.ClearLiveSelectionCommand.CanExecute(LiveResourceKind.Interface));
        Assert.True(session.Network.ClearLiveSelectionCommand.CanExecute(LiveResourceKind.Tunnel));
        session.Network.ClearLiveSelectionCommand.Execute(null);
        Assert.False(Assert.Single(session.Network.LiveTunnels).IsSelected);
        Assert.False(session.Network.ClearLiveSelectionCommand.CanExecute(null));
    }

    /// <summary>Checks that the editor retains an imported mark and parses edited values.</summary>
    /// <param name="text">The text entered for the WireGuard firewall mark.</param>
    /// <param name="expectedMark">The resulting mark, if enabled.</param>
    /// <param name="valid">Whether the text is accepted by the editor.</param>
    [Theory]
    [InlineData("0xffffffff", uint.MaxValue, true)]
    [InlineData("51820", 51820u, true)]
    [InlineData("off", null, true)]
    [InlineData("", null, true)]
    [InlineData("4294967296", null, false)]
    public void WireGuardTunnelEditorPreservesAndValidatesFirewallMark(string text, uint? expectedMark, bool valid)
    {
        var existing = new TunnelDesired
        {
            Id = "wg0",
            Name = "wg0",
            Kind = TunnelKind.WireGuard,
            WireGuard = new WireGuardSettings { PrivateKeyRef = "wg0-key", FwMark = 0xca6c }
        };
        var editor = new TunnelEditorViewModel();
        editor.Load(existing, static _ => false, vault: null, nodeName: "cn1");
        Assert.Equal("0xca6c", editor.FwMarkText);
        Assert.Equal(0xca6cu, editor.TryBuild(out _)?.WireGuard?.FwMark);

        editor.FwMarkText = text;
        var result = editor.TryBuild(out var ok);

        Assert.Equal(valid, ok);
        Assert.Equal(expectedMark, result?.WireGuard?.FwMark);
        if (!valid)
        {
            Assert.Contains("FwMark", editor.ProblemText, StringComparison.Ordinal);
        }
    }

    /// <summary>Checks that a legacy managed tunnel can be imported with its existing secret references.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact]
    public async Task ImportingAnAppliedTunnelPreservesItsDeclarationWithLegacyLiveData()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        session.Connection.State = new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGeneration = 1,
            CurrentGenerationId = "generation",
            Resources = new DesiredResources
            {
                Tunnels =
                [
                    new TunnelDesired
                    {
                        Id = "applied-wg", Name = "wg0", Kind = TunnelKind.WireGuard,
                        DesiredState = DesiredPresence.Up, AutoStart = true, Addresses = ["192.0.2.2/32"],
                        WireGuard = new WireGuardSettings { PrivateKeyRef = "node-private", ListenPort = 51820 }
                    }
                ]
            }
        };
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Tunnels = [new TunnelLiveState { Name = "wg0", Kind = TunnelKind.WireGuard, Exists = true }]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        var row = Assert.Single(session.Network.LiveTunnels);
        Assert.True(session.Network.ImportLiveResourceCommand.CanExecute(row));

        session.Network.ImportLiveResourceCommand.Execute(row);

        var imported = Assert.Single(session.Service.Snapshot!.Nodes["cn1"].Tunnels);
        Assert.Equal("applied-wg", imported.Id);
        Assert.Equal("node-private", imported.WireGuard!.PrivateKeyRef);
        Assert.True(imported.AutoStart);
        Assert.False(imported.AdoptExisting);
        Assert.Equal(["192.0.2.2/32"], imported.Addresses);
        Assert.Equal(DesiredPresence.Down, imported.DesiredState);
    }

    /// <summary>Checks state changes and confirmation for mixed project selections.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact]
    public async Task BatchDesiredOperationsAffectOnlyCheckedRows()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        session.Service.UpdateNodeResources("cn1",
            [
                new InterfaceDesired { Id = "keep", Name = "keep0", DesiredState = DesiredPresence.Up },
                new InterfaceDesired { Id = "change", Name = "dummy0", Kind = InterfaceKind.Dummy, DesiredState = DesiredPresence.Up }
            ],
            [
                new TunnelDesired
                {
                    Id = "ipip0", Name = "ipip0", Kind = TunnelKind.IpIp, DesiredState = DesiredPresence.Up,
                    IpIp = new IpIpSettings { Local = "192.0.2.1", Remote = "192.0.2.2", Ttl = 64 }
                }
            ]);
        Assert.False(session.Network.DisableSelectedDesiredCommand.CanExecute(null));
        var selected = Assert.Single(session.Network.Interfaces, item => item.Id == "change");
        selected.IsSelected = true;
        Assert.Single(session.Network.Tunnels).IsSelected = true;

        session.Network.DisableSelectedDesiredCommand.Execute(null);
        var node = session.Service.Snapshot!.Nodes["cn1"];
        Assert.Equal([DesiredPresence.Up, DesiredPresence.Down], node.Interfaces.Select(item => item.DesiredState));
        Assert.Equal(64, Assert.Single(node.Tunnels).IpIp!.Ttl);
        Assert.Equal(DesiredPresence.Down, node.Tunnels[0].DesiredState);

        session.Network.SelectDesiredCommand.Execute(null);
        session.Network.EnableSelectedDesiredCommand.Execute(null);
        node = session.Service.Snapshot.Nodes["cn1"];
        Assert.All(node.Interfaces, item => Assert.Equal(DesiredPresence.Up, item.DesiredState));
        Assert.Equal(DesiredPresence.Up, Assert.Single(node.Tunnels).DesiredState);

        session.Network.SelectDesiredCommand.Execute(null);
        session.Network.ClearDesiredSelectionCommand.Execute(null);
        Assert.False(session.Network.RemoveSelectedDesiredCommand.CanExecute(null));
        Assert.Single(session.Network.Interfaces, item => item.Id == "change").IsSelected = true;
        Assert.Single(session.Network.Tunnels).IsSelected = true;
        session.Dialogs.ConfirmResult = false;
        await session.Network.RemoveSelectedDesiredCommand.ExecuteAsync(null);
        Assert.Same(node, session.Service.Snapshot.Nodes["cn1"]);
        session.Dialogs.ConfirmResult = true;
        await session.Network.RemoveSelectedDesiredCommand.ExecuteAsync(null);
        node = session.Service.Snapshot.Nodes["cn1"];
        Assert.Empty(node.Tunnels);
        Assert.Equal("keep", Assert.Single(node.Interfaces).Id);
    }

    /// <summary>Checks that changing nodes invalidates a stale import row even after returning to that node.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact]
    public async Task SwitchingNodeDiscardsThePreviousLiveSelection()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 0);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Interfaces = [new NetworkInterfaceState { Name = "dummy0", Kind = InterfaceKind.Dummy, Exists = true }]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        var previous = Assert.Single(session.Network.LiveInterfaces);
        previous.IsSelected = true;
        var otherNode = session.Service.Snapshot!.Project.Nodes.First(name => name != "cn1");
        session.Network.SelectedNodeName = otherNode;
        Assert.Empty(session.Network.LiveInterfaces);
        Assert.False(session.Network.RefreshCommand.CanExecute(null));
        Assert.False(session.Network.ImportSelectedCommand.CanExecute(null));
        session.Network.SelectedNodeName = "cn1";
        await session.Network.RefreshCommand.ExecuteAsync(null);
        Assert.False(session.Network.ImportLiveResourceCommand.CanExecute(previous));
        session.Network.ImportLiveResourceCommand.Execute(previous);
        Assert.Empty(session.Service.Snapshot.Nodes["cn1"].Interfaces);

        session.Network.ImportLiveResourceCommand.Execute(Assert.Single(session.Network.LiveInterfaces));
        Assert.Equal("dummy0", Assert.Single(session.Service.Snapshot.Nodes["cn1"].Interfaces).Name);
    }
}
