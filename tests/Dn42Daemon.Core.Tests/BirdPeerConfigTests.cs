using Dn42Daemon.Core.Bird;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for bird peer config.
/// </summary>
public sealed class BirdPeerConfigTests
{
    /// <summary>
    /// Defines the RouteCollectorBlock value used by tests.
    /// </summary>
    private const string RouteCollectorBlock = """
        protocol bgp DN42_ROUTE_COLLECTOR_v4
        {
            local as OWNAS;
            neighbor 172.20.0.179 as 4242422602;

            multihop;
            interpret communities off;

            ipv4 {
                table dn42_route_v4;
                add paths tx;

                import none;
                export filter dn42_route_collector_filter;
            };

            ipv6 {
                table dn42_route_v6;
                add paths tx;

                import none;
                export filter dn42_route_collector_filter;
            };
        }
        """;

    /// <summary>
    /// Parses route collector block and preserves extra options.
    /// </summary>
    [Fact]
    public void ParsesRouteCollectorBlockAndPreservesExtraOptions()
    {
        var result = BirdPeerConfigParser.Parse(RouteCollectorBlock);

        Assert.True(result.IsSupported, string.Join(" | ", result.Warnings));
        var peer = Assert.IsType<BirdPeerDefinition>(result.Peer);
        Assert.Equal("DN42_ROUTE_COLLECTOR_v4", peer.Name);
        Assert.Equal("OWNAS", peer.LocalAs);
        Assert.Equal("172.20.0.179", peer.RemoteAddress);
        Assert.Equal("4242422602", peer.RemoteAs);
        Assert.True(peer.Multihop);
        Assert.True(peer.Ipv4.Enabled);
        Assert.Equal("dn42_route_v4", peer.Ipv4.Table);
        Assert.Equal("none", peer.Ipv4.Import);
        Assert.Equal("filter dn42_route_collector_filter", peer.Ipv4.Export);
        Assert.Contains("add paths tx;", peer.Ipv4.Extra, StringComparison.Ordinal);
        Assert.Contains("interpret communities off;", peer.ExtraConfig, StringComparison.Ordinal);
    }

    /// <summary>
    /// Parses template based peer.
    /// </summary>
    [Fact]
    public void ParsesTemplateBasedPeer()
    {
        const string text = """
            protocol bgp peer_jp1 from dnpeers {
                neighbor 172.20.0.2 as 4242420002;
                description "jp1 uplink";
                ipv4 {
                    import filter dn42_import;
                    export filter dn42_export;
                };
            }
            """;

        var result = BirdPeerConfigParser.Parse(text);

        Assert.True(result.IsSupported, string.Join(" | ", result.Warnings));
        var peer = Assert.IsType<BirdPeerDefinition>(result.Peer);
        Assert.Equal("peer_jp1", peer.Name);
        Assert.Equal("dnpeers", peer.Template);
        Assert.Equal("jp1 uplink", peer.Description);
        Assert.Equal("filter dn42_import", peer.Ipv4.Import);
        Assert.Equal("filter dn42_export", peer.Ipv4.Export);
    }

    /// <summary>Validates scoped IPv6 neighbors and preserves their remote AS syntax when rewritten.</summary>
    /// <param name="neighbor">The BIRD neighbor statement following the address.</param>
    /// <param name="remoteAs">The AS or peer type exposed to the structured editor.</param>
    [Theory]
    [InlineData("external", "external")]
    [InlineData("internal", "internal")]
    [InlineData("as 4242420002", "4242420002")]
    public void ScopedIpv6NeighborRoundTripsWithOrWithoutAnExplicitAs(string neighbor, string remoteAs)
    {
        var text = $$"""
            protocol bgp iBGP_CN_GD from INTERNAL {
                neighbor fe80::3377:1%'eth1' {{neighbor}};

                source address fe80::3377:2;
            }
            """;
        var parsed = BirdPeerConfigParser.Parse(text);
        Assert.True(parsed.IsSupported, string.Join(" | ", parsed.Warnings));
        var peer = Assert.IsType<BirdPeerDefinition>(parsed.Peer);
        Assert.Equal("INTERNAL", peer.Template);
        Assert.Equal("fe80::3377:1%'eth1'", peer.RemoteAddress);
        Assert.Equal(remoteAs, peer.RemoteAs);
        Assert.Equal("fe80::3377:2", peer.SourceAddress);

        var context = new BirdPeerValidationContext
        {
            TemplateNames = new HashSet<string>(StringComparer.Ordinal) { "INTERNAL" }
        };
        Assert.DoesNotContain(BirdPeerConfigValidator.Validate(peer, context), issue => issue.IsError);

        var written = BirdPeerConfigWriter.Write(peer);
        Assert.Contains($"neighbor fe80::3377:1%'eth1' {neighbor};", written, StringComparison.Ordinal);
        Assert.Contains("source address fe80::3377:2;", written, StringComparison.Ordinal);
        var reparsed = BirdPeerConfigParser.Parse(written);
        Assert.True(reparsed.IsSupported, string.Join(" | ", reparsed.Warnings));
        Assert.Equal(remoteAs, reparsed.Peer!.RemoteAs);
        Assert.Equal(peer.RemoteAddress, reparsed.Peer.RemoteAddress);
    }

    /// <summary>Rejects neighbor statements without an AS or peer type or with an invalid type prefix.</summary>
    /// <param name="neighbor">The malformed neighbor expression.</param>
    [Theory]
    [InlineData("192.0.2.2")]
    [InlineData("fe80::1%external")]
    [InlineData("external")]
    [InlineData("192.0.2.2 as external")]
    public void RejectsIncompleteNeighborStatements(string neighbor)
    {
        var result = BirdPeerConfigParser.Parse($"protocol bgp test {{ neighbor {neighbor}; }}");

        Assert.False(result.IsSupported);
        Assert.NotEmpty(result.Warnings);
    }

    /// <summary>Checks the optional scope and returns only the IP portion to address-family comparisons.</summary>
    /// <param name="candidate">The address with an optional interface symbol.</param>
    /// <param name="valid">Whether BIRD can read the scope as a single symbol.</param>
    [Theory]
    [InlineData("fe80::1%eth1", true)]
    [InlineData("fe80::1%'eth1.42'", true)]
    [InlineData("fe80::1%", false)]
    [InlineData("fe80::1%'eth1", false)]
    [InlineData("fe80::1%''", false)]
    [InlineData("fe80::1%'eth 1'", false)]
    [InlineData("fe80::1%'eth1' extra", false)]
    public void ValidatesScopedAddressWithoutDroppingInvalidSuffixes(string candidate, bool valid)
    {
        Assert.Equal(valid, BirdPeerConfigValidator.TryParseAddress(candidate, out var address));
        Assert.Equal(valid ? "fe80::1" : null, address?.ToString());
    }

    /// <summary>Checks that a variable used after as cannot expand to a standalone neighbor keyword.</summary>
    [Fact]
    public void DoesNotAcceptPeerTypeAsAnAsVariableValue()
    {
        var peer = new BirdPeerDefinition
        {
            Name = "peer_variable",
            Template = "INTERNAL",
            RemoteAddress = "192.0.2.2",
            RemoteAs = "{{REMOTE_AS}}"
        };
        var context = new BirdPeerValidationContext
        {
            TemplateNames = new HashSet<string>(StringComparer.Ordinal) { "INTERNAL" },
            Variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["REMOTE_AS"] = "external" }
        };

        var issue = Assert.Single(BirdPeerConfigValidator.Validate(peer, context), issue => issue.IsError);
        Assert.Equal("RemoteAs", issue.Field);
    }

    /// <summary>Verifies that applying an unrelated edit keeps the original options and comments in place.</summary>
    [Fact]
    public void StructuredEditOnlyWritesTheChangedSetting()
    {
        const string input = """
            /* peer */
            protocol bgp edge from base {
                neighbor fe80::1%'eth-2' port 1179 as (65000 + 2) external;
                direct;
                multihop (1 + 1);
                hold time (30 + 60);
                keepalive time KEEP;
                bfd graceful;
                passive off;
                description "Old";
                ipv4 {
                    import table on;
                    import none;
                    export none;
                };
            }
            """;

        var parsed = BirdPeerConfigParser.Parse(input);
        Assert.True(parsed.IsSupported, string.Join(" | ", parsed.Warnings));
        var peer = Assert.IsType<BirdPeerDefinition>(parsed.Peer);
        Assert.Equal("none", peer.Ipv4.Import);
        Assert.Contains("import table on;", peer.Ipv4.Extra, StringComparison.Ordinal);
        Assert.Equal("1179", peer.RemotePort);
        Assert.Equal("external", peer.NeighborType);
        Assert.Equal("(30 + 60)", peer.HoldTimeExpression);
        Assert.Equal(input, BirdPeerConfigWriter.Write(peer));

        var changed = peer with { Description = "New", Ipv4 = peer.Ipv4 with { Import = "all" } };
        var context = new BirdPeerValidationContext { TemplateNames = new HashSet<string> { "base" } };
        Assert.DoesNotContain(BirdPeerConfigValidator.Validate(changed, context), static issue => issue.IsError);
        Assert.Equal(input.Replace("description \"Old\";", "description \"New\";", StringComparison.Ordinal)
                          .Replace("import none;", "import all;", StringComparison.Ordinal),
            BirdPeerConfigWriter.Write(changed));
    }

    /// <summary>Verifies that turning off inherited switches or multihop writes an explicit override.</summary>
    [Fact]
    public void TurningOffOptionsProducesExplicitOverrides()
    {
        const string input = "protocol bgp edge from base { neighbor 192.0.2.2 external; passive; bfd graceful; multihop 2; }";
        var peer = Assert.IsType<BirdPeerDefinition>(BirdPeerConfigParser.Parse(input).Peer);
        var changed = peer with { Passive = false, Bfd = false, Multihop = false };

        Assert.Equal("protocol bgp edge from base { neighbor 192.0.2.2 external; passive off; bfd off; direct; }",
            BirdPeerConfigWriter.Write(changed));
    }

    /// <summary>Verifies that changing split local clauses cannot change the order of source address selection.</summary>
    [Fact]
    public void SplitLocalOptionsCannotMoveAcrossSourceAddress()
    {
        const string input = """
            protocol bgp edge {
                local 192.0.2.1 port 1179;
                source address 192.0.2.3;
                local as 65000;
                neighbor 192.0.2.2;
                neighbor as 65002;
                ipv4;
            }
            """;

        var peer = Assert.IsType<BirdPeerDefinition>(BirdPeerConfigParser.Parse(input).Peer);
        Assert.True(peer.Ipv4.Enabled);
        Assert.Equal("192.0.2.1", peer.LocalAddress);
        Assert.Equal("1179", peer.LocalPort);
        Assert.Equal("65000", peer.LocalAs);
        Assert.Equal("65002", peer.RemoteAs);
        Assert.Equal(input, BirdPeerConfigWriter.Write(peer));
        Assert.Contains(BirdPeerConfigValidator.Validate(peer with { LocalAs = "65001" }, new()), issue => issue.IsError);
    }

    /// <summary>Validates supported BGP declaration variants and keeps the original statement order.</summary>
    /// <param name="input">The BIRD protocol declaration.</param>
    [Theory]
    [InlineData("protocol bgp { local (LOCAL_IP) port 1179 as (65000 + 1); neighbor EDGE_IP as 65002; ipv4; }")]
    [InlineData("protocol bgp 'edge-west' from CHILD { source address LOCAL_IP; }")]
    [InlineData("protocol bgp edge from CHILD { neighbor range 192.0.2.0/24 onlink external; interface range \"eth*\"; neighbors { import none; }; }")]
    [InlineData("protocol bgp edge { local as 65000; neighbor 192.0.2.2 as 65002; vpn4 { import none; }; }")]
    public void AdvancedAndInheritedNeighborsCanBeRetainedAndEdited(string input)
    {
        var parsed = BirdPeerConfigParser.Parse(input);
        Assert.True(parsed.IsSupported, string.Join(" | ", parsed.Warnings));
        var peer = Assert.IsType<BirdPeerDefinition>(parsed.Peer);
        var context = new BirdPeerValidationContext { TemplateNames = new HashSet<string> { "'CHILD'" } };
        var edited = peer with { Description = "updated" };

        Assert.DoesNotContain(BirdPeerConfigValidator.Validate(edited, context), issue => issue.IsError);
        Assert.Equal(input, BirdPeerConfigWriter.Write(peer));
        var written = BirdPeerConfigWriter.Write(edited);
        Assert.Contains("description \"updated\";", written, StringComparison.Ordinal);
        Assert.Equal(peer.RemoteAddress, BirdPeerConfigParser.Parse(written).Peer!.RemoteAddress);
    }

    /// <summary>Finds both parent templates and protocol instances, even within a shared fragment.</summary>
    [Fact]
    public void InheritanceSourcesIncludeDerivedTemplates()
    {
        var names = BirdPeerConfigParser.GetInheritanceNames("""
            /* header */
            template bgp BASE {}
            template bgp 'child' from BASE {}
            protocol bgp parent from 'child' {}
            protocol bgp {}
            """);

        Assert.Equal(["BASE", "'child'", "parent"], names);
        Assert.True(BirdPeerConfigParser.TryGetTemplateName("template bgp CHILD from BASE {}", out var name));
        Assert.Equal("CHILD", name);
        Assert.Equal("fe80::1%eth1", BirdPeerConfigValidator.NormalizeAddress("fe80:0::1%'eth1'"));
        Assert.NotEqual(BirdPeerConfigValidator.NormalizeAddress("fe80::1%eth1"),
            BirdPeerConfigValidator.NormalizeAddress("fe80::1%eth2"));
    }

    /// <summary>
    /// Writer round trips and produces valid bird syntax.
    /// </summary>
    [Fact]
    public void WriterRoundTripsAndProducesValidBirdSyntax()
    {
        var parsed = BirdPeerConfigParser.Parse(RouteCollectorBlock);
        Assert.True(parsed.IsSupported);
        var peer = parsed.Peer!;

        var generated = BirdPeerConfigWriter.Write(peer);
        var reparsed = BirdPeerConfigParser.Parse(generated);
        var syntax = BirdConfigSyntaxChecker.Analyze(generated);

        Assert.True(reparsed.IsSupported, string.Join(" | ", reparsed.Warnings));
        Assert.Equal(peer.Name, reparsed.Peer!.Name);
        Assert.Equal(peer.RemoteAddress, reparsed.Peer.RemoteAddress);
        Assert.Equal(peer.Ipv4.Table, reparsed.Peer.Ipv4.Table);
        Assert.Contains("add paths tx;", reparsed.Peer.Ipv4.Extra, StringComparison.Ordinal);
        Assert.DoesNotContain(syntax.Diagnostics, static diagnostic => diagnostic.Severity == BirdSyntaxSeverity.Error);
    }

    /// <summary>
    /// Writes timers description and channels.
    /// </summary>
    [Fact]
    public void WritesTimersDescriptionAndChannels()
    {
        var peer = new BirdPeerDefinition
        {
            Name = "peer_timers",
            RemoteAddress = "198.51.100.2",
            RemoteAs = "4242420002",
            LocalAs = "4242420001",
            SourceAddress = "192.0.2.1",
            Description = "timer test",
            Passive = true,
            Multihop = true,
            MultihopHops = 2,
            Bfd = true,
            HoldTime = 90,
            KeepaliveTime = 30,
            Ipv4 = new BirdPeerChannel
            {
                Enabled = true,
                Table = "dn42_route_v4",
                Import = "filter import_v4",
                Export = "filter export_v4"
            },
            Ipv6 = new BirdPeerChannel
            {
                Enabled = true,
                Table = "dn42_route_v6",
                Import = "none",
                Export = "none"
            }
        };

        var generated = BirdPeerConfigWriter.Write(peer);
        var reparsed = BirdPeerConfigParser.Parse(generated);
        var syntax = BirdConfigSyntaxChecker.Analyze(generated);

        Assert.True(reparsed.IsSupported, string.Join(" | ", reparsed.Warnings));
        Assert.Equal(90, reparsed.Peer!.HoldTime);
        Assert.Equal(30, reparsed.Peer.KeepaliveTime);
        Assert.True(reparsed.Peer.Passive);
        Assert.True(reparsed.Peer.Multihop);
        Assert.Equal(2, reparsed.Peer.MultihopHops);
        Assert.True(reparsed.Peer.Bfd);
        Assert.True(reparsed.Peer.Ipv4.Enabled);
        Assert.True(reparsed.Peer.Ipv6.Enabled);
        Assert.DoesNotContain(syntax.Diagnostics, static diagnostic => diagnostic.Severity == BirdSyntaxSeverity.Error);
    }

    /// <summary>
    /// Leading top level content is rejected.
    /// </summary>
    [Fact]
    public void LeadingTopLevelContentIsRejected()
    {
        const string text = """
            define OWN = 192.0.2.1;
            protocol bgp peer {
                neighbor 192.0.2.2 as 4242420002;
            }
            """;

        Assert.False(BirdPeerConfigParser.Parse(text).IsSupported);
    }

    /// <summary>
    /// Template block is not treated as peer.
    /// </summary>
    [Fact]
    public void TemplateBlockIsNotTreatedAsPeer()
    {
        const string text = """
            template bgp dnpeers {
                local as 4242420001;
                multihop;
            }
            """;

        var result = BirdPeerConfigParser.Parse(text);

        Assert.False(result.IsSupported);
        Assert.True(BirdPeerConfigParser.TryGetTemplateName(text, out var name));
        Assert.Equal("dnpeers", name);
    }

    /// <summary>
    /// Multiple protocols are rejected.
    /// </summary>
    [Fact]
    public void MultipleProtocolsAreRejected()
    {
        const string text = """
            protocol bgp first {
                neighbor 192.0.2.1 as 1;
            }
            protocol bgp second {
                neighbor 192.0.2.2 as 2;
            }
            """;

        Assert.False(BirdPeerConfigParser.Parse(text).IsSupported);
    }

    /// <summary>
    /// Peer fields can use node variables without losing source tokens.
    /// </summary>
    [Fact]
    public void PeerFieldsCanUseNodeVariablesWithoutLosingSourceTokens()
    {
        var peer = new BirdPeerDefinition
        {
            Name = "peer_variable",
            RemoteAddress = "{{REMOTE_IP}}",
            RemoteAs = "{{REMOTE_AS}}",
            LocalAs = "4242420001",
            Ipv4 = new BirdPeerChannel { Enabled = true, Import = "none", Export = "none" }
        };
        var context = new BirdPeerValidationContext
        {
            Variables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["REMOTE_IP"] = "198.51.100.20",
                ["REMOTE_AS"] = "4242420020"
            }
        };

        var issues = BirdPeerConfigValidator.Validate(peer, context);
        Assert.DoesNotContain(issues, static issue => issue.Severity == BirdPeerValidationSeverity.Error);

        var source = BirdPeerConfigWriter.Write(peer);
        Assert.Contains("{{REMOTE_IP}}", source, StringComparison.Ordinal);
        Assert.Contains("{{REMOTE_AS}}", source, StringComparison.Ordinal);

        var parsed = BirdPeerConfigParser.Parse(source);
        Assert.True(parsed.IsSupported, string.Join(" | ", parsed.Warnings));
        Assert.Equal("{{REMOTE_IP}}", parsed.Peer!.RemoteAddress);
    }

    /// <summary>
    /// Undefined peer variable is a validation error.
    /// </summary>
    [Fact]
    public void UndefinedPeerVariableIsAValidationError()
    {
        var peer = new BirdPeerDefinition
        {
            Name = "peer_variable",
            RemoteAddress = "{{MISSING_IP}}",
            RemoteAs = "4242420002",
            LocalAs = "4242420001",
            Ipv4 = new BirdPeerChannel { Enabled = true }
        };

        var issues = BirdPeerConfigValidator.Validate(peer, new BirdPeerValidationContext());

        Assert.Contains(issues, static issue => issue.Severity == BirdPeerValidationSeverity.Error);
    }

    /// <summary>
    /// Validator rejects invalid peer fields.
    /// </summary>
    [Fact]
    public void ValidatorRejectsInvalidPeerFields()
    {
        var peer = new BirdPeerDefinition
        {
            Name = "peer_bad",
            RemoteAddress = "192.0.2.999",
            RemoteAs = "not-an-asn!",
            Ipv4 = new BirdPeerChannel { Enabled = true }
        };
        var context = new BirdPeerValidationContext();

        var issues = BirdPeerConfigValidator.Validate(peer, context);

        Assert.Contains(issues, static issue => issue.Field == "RemoteAddress" && issue.Severity == BirdPeerValidationSeverity.Error);
        Assert.Contains(issues, static issue => issue.Field == "RemoteAs" && issue.Severity == BirdPeerValidationSeverity.Error);
        Assert.Contains(issues, static issue => issue.Field == "LocalAs" && issue.Severity == BirdPeerValidationSeverity.Error);
    }

    /// <summary>
    /// Validator accepts a valid template peer.
    /// </summary>
    [Fact]
    public void ValidatorAcceptsAValidTemplatePeer()
    {
        var peer = new BirdPeerDefinition
        {
            Name = "peer_cn1_jp1",
            Template = "dnpeers",
            RemoteAddress = "172.20.0.2",
            RemoteAs = "4242420002",
            Ipv4 = new BirdPeerChannel { Enabled = true }
        };
        var context = new BirdPeerValidationContext
        {
            TemplateNames = new HashSet<string>(StringComparer.Ordinal) { "dnpeers" }
        };

        var issues = BirdPeerConfigValidator.Validate(peer, context);

        Assert.DoesNotContain(issues, static issue => issue.Severity == BirdPeerValidationSeverity.Error);
    }

    /// <summary>
    /// All reference bgp blocks can be parsed.
    /// </summary>
    [Fact]
    public void AllReferenceBgpBlocksCanBeParsed()
    {
        var files = Directory.EnumerateFiles(TestPaths.RefsRoot, "*.conf", SearchOption.AllDirectories)
            .ToList();
        var peerCount = 0;

        foreach (var file in files)
        {
            foreach (var segment in BirdConfigTextParser.ParseTopLevel(File.ReadAllText(file)))
            {
                if (segment.Kind != TopLevelSegmentKind.Text ||
                    !segment.Content.TrimStart().StartsWith("protocol bgp", StringComparison.Ordinal))
                {
                    continue;
                }

                var result = BirdPeerConfigParser.Parse(segment.Content);
                Assert.True(
                    result.IsSupported,
                    $"{file}: {string.Join(" | ", result.Warnings)}\n{segment.Content}");
                peerCount++;
            }
        }

        Assert.True(peerCount > 0);
    }
}
