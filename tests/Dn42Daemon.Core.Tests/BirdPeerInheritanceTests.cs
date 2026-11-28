using Dn42Daemon.Core.Bird;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>Tests effective BGP settings derived from active BIRD declarations.</summary>
public sealed class BirdPeerInheritanceTests
{
    /// <summary>Resolves a chain and honors explicit endpoint, flag, and channel overrides.</summary>
    [Fact]
    public void ResolvesQuotedTemplatesAndProtocolParents()
    {
        var inheritance = new BirdPeerInheritance(
        [
            """
            define EXAMPLE = 1;
            template bgp 'base' {
                local as 65000;
                passive on;
                bfd on;
                multihop 4;
                ipv6 { table uplinks; import all; export none; };
            }
            protocol bgp middle from base {
                neighbor 2001:db8::2 as 65001;
                source address 2001:db8::1;
            }
            """
        ]);
        const string source = """
            protocol bgp leaf from 'middle' {
                neighbor as 65002;
                passive off;
                bfd off;
                direct;
                ipv6 { export all; };
            }
            """;
        var explicitPeer = Assert.IsType<BirdPeerDefinition>(BirdPeerConfigParser.Parse(source).Peer);
        var effective = inheritance.Resolve(explicitPeer);

        Assert.Equal(["'base'", "middle"], inheritance.Names);
        Assert.Equal("65000", effective.LocalAs);
        Assert.Equal("2001:db8::2", effective.RemoteAddress);
        Assert.Equal("65002", effective.RemoteAs);
        Assert.Equal("2001:db8::1", effective.SourceAddress);
        Assert.True(effective.Ipv6.Enabled);
        Assert.Equal("uplinks", effective.Ipv6.Table);
        Assert.Equal("all", effective.Ipv6.Import);
        Assert.Equal("all", effective.Ipv6.Export);
        Assert.False(effective.Passive);
        Assert.False(effective.Bfd);
        Assert.False(effective.Multihop);
        Assert.Equal(source, BirdPeerConfigWriter.Write(explicitPeer));
    }

    /// <summary>Preserves explicit values when a parent is missing, ambiguous, or circular.</summary>
    /// <param name="declarations">The active fragment with the unresolved parent chain.</param>
    [Theory]
    [InlineData("template bgp base from missing { local as 65000; }")]
    [InlineData("template bgp base from next { } template bgp next from base { }")]
    [InlineData("template bgp base { local as 65000; } template bgp 'base' { local as 65001; }")]
    public void UnresolvedInheritanceKeepsExplicitSettings(string declarations)
    {
        var inheritance = new BirdPeerInheritance([declarations]);
        var peer = Assert.IsType<BirdPeerDefinition>(
            BirdPeerConfigParser.Parse("protocol bgp leaf from base { neighbor 192.0.2.2 as 65001; }").Peer);

        Assert.Same(peer, inheritance.Resolve(peer));
    }
}
