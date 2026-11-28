using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies real network details commands and the read-only details window.</summary>
public sealed class NetworkResourceDetailsTests
{
    /// <summary>The interface command opens a selectable snapshot with address ownership.</summary>
    /// <returns>A task representing the test.</returns>
    [AvaloniaFact]
    public async Task InterfaceDetailsShowReportedAndManagedAddresses()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 1);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Interfaces =
            [
                new NetworkInterfaceState
                {
                    Name = "dn42d0",
                    Kind = InterfaceKind.Dummy,
                    LinkKind = "dummy",
                    Exists = true,
                    Up = true,
                    OperationalState = "UNKNOWN",
                    Addresses = ["172.20.0.1/32", "fd42::1/64"],
                    ManagedAddresses = ["172.20.0.1/32", "fd42::2/64"]
                }
            ]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        var row = Assert.Single(session.Network.LiveInterfaces);
        await session.Network.ShowInterfaceDetailsCommand.ExecuteAsync(row);

        var details = Assert.IsType<NetworkResourceDetailsViewModel>(session.ResourceEditor.Details);
        Assert.Equal("cn1", details.NodeName);
        Assert.Equal("dn42d0", details.Name);
        Assert.True(details.IsUp);
        Assert.False(details.HasProtocol);
        Assert.Equal("受管", details.Addresses.Single(item => item.Label == "172.20.0.1/32").Value);
        Assert.Equal("受管 · 未回报", details.Addresses.Single(item => item.Label == "fd42::2/64").Value);

        var window = new NetworkResourceDetailsWindow { DataContext = details, Width = 600, Height = 410 };
        window.Show();
        try
        {
            Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(),
                item => item.IsEffectivelyVisible && item.Text == "fd42::1/64");
            var close = window.FindControl<Button>("CloseButton")!;
            Assert.True(close.Bounds.Height > 0);
            Assert.DoesNotContain(close.GetVisualAncestors(), element => element is ScrollViewer);
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(window.IsVisible);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    /// <summary>The tunnel command opens WireGuard fields and the complete peer data.</summary>
    /// <returns>A task representing the test.</returns>
    [AvaloniaFact]
    public async Task WireGuardDetailsShowTheFullPeerSnapshot()
    {
        using var session = new FrontendTestSession();
        session.Network.SelectedNodeName = "cn1";
        var publicKey = new string('A', 43) + "=";
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 1);
        session.Connection.NetworkState = new NetworkStateResponse
        {
            Tunnels =
            [
                new TunnelLiveState
                {
                    Name = "wg0",
                    Kind = TunnelKind.WireGuard,
                    Exists = true,
                    Up = false,
                    WireGuardListenPort = 51820,
                    Peers =
                    [
                        new WireGuardPeerState
                        {
                            PublicKey = publicKey,
                            Endpoint = "[2001:db8::2]:51820",
                            TransferRx = 1234,
                            TransferTx = 9876,
                            AllowedIps = ["172.20.0.0/16"],
                            HasPresharedKey = true
                        }
                    ]
                }
            ]
        };
        await session.Network.RefreshCommand.ExecuteAsync(null);
        await session.Network.ShowTunnelDetailsCommand.ExecuteAsync(Assert.Single(session.Network.LiveTunnels));

        var details = Assert.IsType<NetworkResourceDetailsViewModel>(session.ResourceEditor.Details);
        Assert.True(details.IsWireGuard);
        Assert.True(details.IsDown);
        Assert.Contains(new NetworkDetailField("监听端口", "51820"), details.Protocol);
        var peer = Assert.Single(details.Peers);
        Assert.Contains(new NetworkDetailField("接收", "1,234 字节"), peer.Fields);
        Assert.Contains(new NetworkDetailField("发送", "9,876 字节"), peer.Fields);
        Assert.Contains(new NetworkDetailField("预共享密钥", "已设置"), peer.Fields);

        var window = new NetworkResourceDetailsWindow { DataContext = details };
        window.Show();
        try
        {
            Assert.Contains(window.GetVisualDescendants().OfType<SelectableTextBlock>(),
                item => item.IsEffectivelyVisible && item.Text == publicKey);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                item => item.IsEffectivelyVisible && item.Text == "节点未回报地址。");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Point-to-point details include endpoints and the GRE-only key when appropriate.</summary>
    /// <param name="kind">The protocol observed on the node.</param>
    /// <param name="hasKey">Whether the protocol displays the GRE key.</param>
    [Theory]
    [InlineData(TunnelKind.Gre, true)]
    [InlineData(TunnelKind.IpIp, false)]
    public void PointToPointDetailsExposeTheCorrectProtocolFields(TunnelKind kind, bool hasKey)
    {
        var row = new LiveTunnelRowViewModel(new TunnelLiveState
        {
            Name = "dn42p0",
            Kind = kind,
            LocalEndpoint = "192.0.2.10",
            RemoteEndpoint = "198.51.100.10",
            GreKey = 42,
            Ttl = 64,
            UnderlayInterface = "eth0"
        }, isManaged: true);
        var details = NetworkResourceDetailsViewModel.FromTunnel("cn1", row);

        Assert.Equal("隧道端点", details.ProtocolTitle);
        Assert.False(details.IsWireGuard);
        Assert.Empty(details.Peers);
        Assert.Contains(new NetworkDetailField("本地端点", "192.0.2.10"), details.Protocol);
        Assert.Contains(new NetworkDetailField("远端端点", "198.51.100.10"), details.Protocol);
        Assert.Contains(new NetworkDetailField("TTL", "64"), details.Protocol);
        Assert.Contains(new NetworkDetailField("底层接口", "eth0"), details.Protocol);
        Assert.Equal(hasKey, details.Protocol.Contains(new NetworkDetailField("GRE Key", "42")));
    }
}
