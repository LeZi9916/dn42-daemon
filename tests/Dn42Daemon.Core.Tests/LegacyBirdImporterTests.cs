using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for legacy bird importer.
/// </summary>
public sealed class LegacyBirdImporterTests
{
    /// <summary>Splits same-line protocol declarations while ignoring braces and includes in block comments.</summary>
    [Fact]
    public void TopLevelSplitterPreservesCommentsAndDependentIncludes()
    {
        const string text = """
            /* }
            include "commented.conf";
            */
            ipv6 table
            include "table-name.conf";;
            protocol device {} protocol direct { ipv4; /* } */ }
            include "active.conf";
            """;

        var segments = BirdConfigTextParser.ParseTopLevel(text);
        Assert.Single(segments, segment => segment.Kind == TopLevelSegmentKind.Include);
        Assert.Equal(text, string.Concat(segments.Select(segment => segment.Content)));
        Assert.Equal("active.conf", segments[^1].IncludePath);
        Assert.Equal("table-name.conf", BirdConfigTextParser.FindFirstInclude(text));
        var updated = BirdConfigTextParser.ReplaceFirstInclude(text, "test6");
        Assert.Contains("include \"commented.conf\";", updated, StringComparison.Ordinal);
        Assert.Contains("test6;", updated, StringComparison.Ordinal);
    }

    /// <summary>
    /// Stores the _output value used by tests.
    /// </summary>
    private readonly ITestOutputHelper _output;

    /// <summary>
    /// Initializes a new instance of the LegacyBirdImporterTests class.
    /// </summary>
    /// <param name="output">The output.</param>
    public LegacyBirdImporterTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Import refs produces nodes and generates bird conf.
    /// </summary>
    [Fact]
    public void ImportRefsProducesNodesAndGeneratesBirdConf()
    {
        var imported = new LegacyBirdImporter(TestPaths.RefsRoot).Import();

        _output.WriteLine($"Nodes: {imported.Project.Nodes.Count}");
        _output.WriteLine($"Global blocks: {imported.GlobalBlocks.Blocks.Count}");
        _output.WriteLine($"Warnings: {imported.Warnings.Count}");
        foreach (var warning in imported.Warnings)
        {
            _output.WriteLine("WARN " + warning);
        }

        foreach (var node in imported.Project.Nodes)
        {
            _output.WriteLine($"NODE {node}: blocks={imported.NodeBlocks[node].Blocks.Count} protocols={imported.NodeBlocks[node].Blocks.Count(static b => b.Kind == BirdBlockKind.Protocol)}");
        }
        Assert.Equal(12, imported.Project.Nodes.Count);
        Assert.NotEmpty(imported.GlobalBlocks.Blocks);
        Assert.Single(imported.Assets);

        foreach (var node in imported.Project.Nodes)
        {
            Assert.True(imported.NodeBlocks.ContainsKey(node));
            Assert.True(imported.Nodes.ContainsKey(node));
            Assert.Contains(imported.NodeBlocks[node].Blocks, static block => block.Id == "node.id");
            Assert.Equal(4, imported.NodeBlocks[node].Blocks.Count(static block => block.Kind == BirdBlockKind.Protocol));
        }

        var nodeName = "cn1";
        var blocks = new List<BirdBlockDescriptor>();
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        AddBlocks(imported.GlobalBlocks.Blocks, BirdBlockScope.Global, blocks, blobs);
        AddBlocks(imported.NodeBlocks[nodeName].Blocks, BirdBlockScope.Node, blocks, blobs);

        var assets = imported.Assets
            .Select(static asset => new BirdAssetDescriptor
            {
                Id = asset.Id,
                Path = asset.Path,
                Sha256 = ContentHash.Sha256Hex(asset.Content),
                Size = System.Text.Encoding.UTF8.GetByteCount(asset.Content)
            })
            .ToList();
        foreach (var asset in imported.Assets)
        {
            blobs[ContentHash.Sha256Hex(asset.Content)] = System.Text.Encoding.UTF8.GetBytes(asset.Content);
        }

        var generated = BirdConfigGenerator.Generate(
            nodeName,
            "/etc/bird",
            "bird.conf",
            blocks,
            [],
            assets,
            blobs);

        Assert.Contains("include \"/etc/bird/blocks/nodes/cn1/node.id.conf\";", generated.BirdConf, StringComparison.Ordinal);
        Assert.Contains("include \"/etc/bird/blocks/global/", generated.BirdConf, StringComparison.Ordinal);
        Assert.True(generated.Files.Count > 5);

        var standalone = BirdIncludePolicy.PrepareStandalone(generated, nodeName, "/etc/bird", []);
        Assert.Equal(2, standalone.Files.Count);
        Assert.DoesNotContain("include ", standalone.BirdConf, StringComparison.Ordinal);
        Assert.Contains("router id ", standalone.BirdConf, StringComparison.Ordinal);
        Assert.Equal(generated.MergedBlocks.Count, standalone.MergedBlocks.Count);

        _output.WriteLine($"Global blocks: {imported.GlobalBlocks.Blocks.Count}");
        _output.WriteLine($"Node blocks: {imported.NodeBlocks[nodeName].Blocks.Count}");
        _output.WriteLine($"Assets: {imported.Assets.Count}");
        _output.WriteLine($"Warnings: {imported.Warnings.Count}");
        foreach (var warning in imported.Warnings)
        {
            _output.WriteLine("WARN " + warning);
        }

        _output.WriteLine(generated.BirdConf);
    }

    /// <summary>
    /// Import refs preserves node specific community overrides.
    /// </summary>
    [Fact]
    public void ImportRefsPreservesNodeSpecificCommunityOverrides()
    {
        var imported = new LegacyBirdImporter(TestPaths.RefsRoot).Import();

        Assert.Equal("(4242423377, 1, 4)", imported.Nodes["internal"].Identity.RouteOriginLargeCommunity);
        Assert.Equal("(4242423377, 1, 2)", imported.Nodes["us2"].Identity.RouteOriginLargeCommunity);
    }

    /// <summary>
    /// Performs add blocks.
    /// </summary>
    /// <param name="definitions">The definitions.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="descriptors">The descriptors.</param>
    /// <param name="blobs">The blobs.</param>
    private static void AddBlocks(
        IEnumerable<BirdBlockDefinition> definitions,
        BirdBlockScope scope,
        List<BirdBlockDescriptor> descriptors,
        Dictionary<string, byte[]> blobs)
    {
        foreach (var block in definitions)
        {
            var content = System.Text.Encoding.UTF8.GetBytes(block.Content);
            var hash = ContentHash.Sha256Hex(content);
            blobs[hash] = content;
            descriptors.Add(new BirdBlockDescriptor
            {
                Id = block.Id,
                Scope = scope,
                Kind = block.Kind,
                Order = block.Order,
                Enabled = block.Enabled,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                Sha256 = hash,
                Size = content.LongLength
            });
        }
    }
}
