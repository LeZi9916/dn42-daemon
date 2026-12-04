using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using System.Text;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>Tests standalone BIRD generation from stored project sources.</summary>
public sealed class BirdStandaloneConfigurationTests
{
    /// <summary>Checks that references override the configured order of the defining blocks.</summary>
    [Fact]
    public void PlacesDefinitionsBeforeTheirConsumersAndKeepsTheBytesDeterministic()
    {
        var root = Path.GetTempPath();
        var input = Generate(root,
            ("peer", "protocol bgp peer_a from common { neighbor 192.0.2.2 as PEER_AS; }\n"),
            ("template", "template bgp common { local as 64512; ipv4 { table peer4; import filter inbound; export none; }; }\n"),
            ("filter", "filter inbound { if passes() then accept; reject; }\n"),
            ("table", "ipv4 table peer4;\n"),
            ("function", "function passes() { return PEER_AS > 0; }\n"),
            ("define", "define PEER_AS = 64513;\n"),
            ("comment", "# include \"/ignored.conf\";\ndefine NOTE = \"peer_a inbound\";\n"));

        var result = BirdIncludePolicy.PrepareStandalone(input, "cn1", root, []);
        var ids = result.MergedBlocks.Select(static block => block.Id).ToList();

        Assert.True(ids.IndexOf("define") < ids.IndexOf("function"));
        Assert.True(ids.IndexOf("function") < ids.IndexOf("filter"));
        Assert.True(ids.IndexOf("filter") < ids.IndexOf("template"));
        Assert.True(ids.IndexOf("table") < ids.IndexOf("template"));
        Assert.True(ids.IndexOf("template") < ids.IndexOf("peer"));
        Assert.Equal("comment", ids[^1]);

        var lines = result.BirdConf.Split('\n');
        Assert.Equal(("define", 1), result.FindBlockLocation(Array.IndexOf(lines, "define PEER_AS = 64513;") + 1));
        Assert.Equal(("peer", 1), result.FindBlockLocation(Array.FindIndex(lines,
            static line => line.StartsWith("protocol bgp peer_a", StringComparison.Ordinal)) + 1));
        Assert.Null(result.FindBlockLocation(1));
        Assert.Null(result.FindBlockLocation(lines.Length + 1));

        Assert.Equal("bird.conf", Assert.Single(result.Files.Keys));
        Assert.Contains("# include \"/ignored.conf\";", result.BirdConf, StringComparison.Ordinal);
        Assert.DoesNotContain("/blocks/", result.BirdConf, StringComparison.Ordinal);
        Assert.Equal(ContentHash.Sha256Hex(result.Files["bird.conf"]), result.BirdConfHash);
        Assert.Equal(result.BirdConfHash, BirdIncludePolicy.PrepareStandalone(input, "cn1", root, []).BirdConfHash);
    }

    /// <summary>Checks include expansion produces LF configuration bytes and preserves source line numbers.</summary>
    /// <param name="blockNewline">The newline used in the managed configuration blocks.</param>
    /// <param name="assetNewline">The newline used in the included asset.</param>
    [Theory]
    [InlineData("\n", "\n")]
    [InlineData("\r\n", "\r\n")]
    [InlineData("\r", "\r")]
    [InlineData("\r\n", "\r")]
    public void ExpandsNestedBlockAtTheIncludePositionWithLf(string blockNewline, string assetNewline)
    {
        var root = Path.GetTempPath();
        var generated = Generate(root,
            ("routes", "# routes\nroute 192.0.2.0/24 blackhole;".ReplaceLineEndings(blockNewline)),
            ("static", "protocol static local_routes {\n  ipv4;\n  include \"../../assets/external.conf\";\n  include \"routes.conf\";\n}\n"
                .ReplaceLineEndings(blockNewline)));
        var asset = Encoding.UTF8.GetBytes("# external" + assetNewline);
        generated.Files.Add("assets/external.conf", asset);
        var result = BirdIncludePolicy.PrepareStandalone(generated, "cn1", root, []);

        Assert.Equal(new[] { "assets/external.conf", "bird.conf" }, result.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(asset, result.Files["assets/external.conf"]);
        Assert.DoesNotContain((byte)'\r', result.Files["bird.conf"]);
        Assert.DoesNotContain("include", result.BirdConf, StringComparison.Ordinal);
        Assert.Equal(1, result.BirdConf.Split("route 192.0.2.0/24", StringSplitOptions.None).Length - 1);
        Assert.True(result.BirdConf.IndexOf("protocol static", StringComparison.Ordinal) <
                    result.BirdConf.IndexOf("route 192.0.2.0/24", StringComparison.Ordinal));

        var lines = result.BirdConf.Split('\n');
        Assert.Equal(("static", 2), result.FindBlockLocation(Array.IndexOf(lines, "  ipv4;") + 1));
        Assert.Equal(("routes", 2), result.FindBlockLocation(Array.IndexOf(lines, "route 192.0.2.0/24 blackhole;") + 1));
        Assert.Equal(("static", 5), result.FindBlockLocation(Array.IndexOf(lines, "}") + 1));
        var externalLine = Array.IndexOf(lines, "# external") + 1;
        Assert.True(externalLine > 0);
        Assert.Null(result.FindBlockLocation(externalLine));
    }

    /// <summary>Checks both include recursion and cyclic inter-block symbol dependencies.</summary>
    [Fact]
    public void RejectsCyclicOrMissingInputs()
    {
        var root = Path.GetTempPath();
        Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.PrepareStandalone(
            Generate(root, ("a", "include \"b.conf\";\n"), ("b", "include \"a.conf\";\n")), "cn1", root, []));
        Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.PrepareStandalone(
            Generate(root, ("a", "include \"missing.conf\";\n")), "cn1", root, []));
        Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.PrepareStandalone(
            Generate(root, ("a", "include \"missing.conf\"\n")), "cn1", root, []));
        var exception = Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.PrepareStandalone(
            Generate(root, ("a", "define VALUE_A = VALUE_B;\n"), ("b", "define VALUE_B = VALUE_A;\n")), "cn1", root, []));
        Assert.Contains("Cyclic BIRD block dependencies", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Builds verified source inputs for the standalone compiler.</summary>
    /// <param name="root">The target BIRD root used for include resolution.</param>
    /// <param name="sources">Ordered block identifiers and contents.</param>
    /// <returns>The intermediate files with source paths.</returns>
    private static BirdGeneratedConfig Generate(string root, params (string Id, string Text)[] sources)
    {
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var blocks = new List<BirdBlockDescriptor>();
        foreach (var (id, text) in sources)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            var hash = ContentHash.Sha256Hex(bytes);
            blobs[hash] = bytes;
            blocks.Add(new BirdBlockDescriptor
            {
                Id = id,
                Order = blocks.Count,
                Sha256 = hash,
                Size = bytes.Length
            });
        }

        return BirdConfigGenerator.Generate("cn1", root, "bird.conf", blocks, [], [], blobs);
    }
}
