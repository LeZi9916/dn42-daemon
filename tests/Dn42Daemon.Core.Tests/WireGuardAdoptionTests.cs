using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Tunnels;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for the WireGuard adoption comparison.
/// </summary>
public sealed class WireGuardAdoptionTests
{
    /// <summary>
    /// Stores the s_allowedIps value used by tests.
    /// </summary>
    private static readonly string[] s_allowedIps = ["10.0.0.0/8", "fd00::/8"];

    /// <summary>
    /// A peer declared by host name matches the resolved address the kernel reports.
    /// </summary>
    [Fact]
    public void AdoptionAcceptsHostnameEndpointAgainstResolvedAddress()
    {
        var declared = Peer("wg1.example.com:51820");
        var observed = State("[2001:db8:1::28]:51820");

        Assert.True(WireGuardTunnelProvider.PeersMatchForAdoption([observed], [declared]));
    }

    /// <summary>
    /// A peer that roamed to another address and port still matches its declaration.
    /// </summary>
    [Fact]
    public void AdoptionAcceptsRoamedEndpoint()
    {
        var declared = Peer("198.51.100.7:51820");
        var observed = State("[2001:db8:2::7]:51821");

        Assert.True(WireGuardTunnelProvider.PeersMatchForAdoption([observed], [declared]));
    }

    /// <summary>
    /// A peer without a declared endpoint matches an observed peer that has none.
    /// </summary>
    [Fact]
    public void AdoptionAcceptsMissingEndpoint()
    {
        var declared = Peer(endpoint: null);
        var observed = State(endpoint: null);

        Assert.True(WireGuardTunnelProvider.PeersMatchForAdoption([observed], [declared]));
    }

    /// <summary>
    /// A different peer public key is rejected.
    /// </summary>
    [Fact]
    public void AdoptionRejectsDifferentPeerKey()
    {
        var declared = Peer("198.51.100.7:51820");
        var observed = State("[2001:db8:2::7]:51820", publicKey: TunnelFakeProcessRunner.Key(9));

        Assert.False(WireGuardTunnelProvider.PeersMatchForAdoption([observed], [declared]));
    }

    /// <summary>
    /// A different allowed IP set is rejected.
    /// </summary>
    [Fact]
    public void AdoptionRejectsDifferentAllowedIps()
    {
        var declared = Peer("198.51.100.7:51820");
        var observed = State("[2001:db8:2::7]:51820", allowedIps: ["10.0.0.0/8"]);

        Assert.False(WireGuardTunnelProvider.PeersMatchForAdoption([observed], [declared]));
    }

    /// <summary>
    /// A different keepalive interval is rejected.
    /// </summary>
    [Fact]
    public void AdoptionRejectsDifferentKeepalive()
    {
        var declared = Peer("198.51.100.7:51820", keepalive: 15);
        var observed = State("[2001:db8:2::7]:51820", keepalive: 25);

        Assert.False(WireGuardTunnelProvider.PeersMatchForAdoption([observed], [declared]));
    }

    /// <summary>
    /// A different peer count is rejected.
    /// </summary>
    [Fact]
    public void AdoptionRejectsDifferentPeerCount()
    {
        var declared = Peer("198.51.100.7:51820");
        var observed = State("[2001:db8:2::7]:51820");

        Assert.False(WireGuardTunnelProvider.PeersMatchForAdoption([observed], []));
        Assert.False(WireGuardTunnelProvider.PeersMatchForAdoption([], [declared]));
    }

    /// <summary>
    /// Builds a declared peer with the shared key and allowed IP set.
    /// </summary>
    /// <param name="endpoint">The declared endpoint.</param>
    /// <param name="keepalive">The declared keepalive interval.</param>
    /// <returns>The declared peer.</returns>
    private static WireGuardPeer Peer(string? endpoint, int keepalive = 15)
    {
        return new WireGuardPeer
        {
            PublicKey = TunnelFakeProcessRunner.Key(3),
            Endpoint = endpoint,
            AllowedIps = [.. s_allowedIps],
            PersistentKeepalive = keepalive
        };
    }

    /// <summary>
    /// Builds an observed peer with the shared key and allowed IP set.
    /// </summary>
    /// <param name="endpoint">The observed endpoint.</param>
    /// <param name="publicKey">The observed public key.</param>
    /// <param name="allowedIps">The observed allowed IP ranges.</param>
    /// <param name="keepalive">The observed keepalive interval.</param>
    /// <returns>The observed peer state.</returns>
    private static WireGuardPeerState State(
        string? endpoint,
        string? publicKey = null,
        string[]? allowedIps = null,
        int keepalive = 15)
    {
        return new WireGuardPeerState
        {
            PublicKey = publicKey ?? TunnelFakeProcessRunner.Key(3),
            Endpoint = endpoint,
            AllowedIps = [.. allowedIps ?? s_allowedIps],
            PersistentKeepalive = keepalive
        };
    }
}
