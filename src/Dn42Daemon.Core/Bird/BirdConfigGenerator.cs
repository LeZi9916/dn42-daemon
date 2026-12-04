using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using System.Text;

namespace Dn42Daemon.Core.Bird;

/// <summary>
/// Represents the Bird generated config.
/// </summary>
public sealed class BirdGeneratedConfig
{
    /// <summary>Gets or initializes the filename of the root configuration.</summary>
    public string ConfigFile { get; init; } = "bird.conf";

    /// <summary>
    /// Gets or initializes the bird conf.
    /// </summary>
    public string BirdConf { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the bird conf hash.
    /// </summary>
    public string BirdConfHash { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the byte.
    /// </summary>
    public Dictionary<string, byte[]> Files { get; init; } = [];

    /// <summary>Gets captured node include files retained for historical generation replay.</summary>
    public Dictionary<string, byte[]> IncludeSnapshots { get; init; } = [];

    /// <summary>
    /// Gets or initializes the merged blocks.
    /// </summary>
    public List<BirdBlockDescriptor> MergedBlocks { get; init; } = [];

    /// <summary>
    /// Gets or initializes the warnings.
    /// </summary>
    public List<string> Warnings { get; init; } = [];

    /// <summary>Gets the generated line ranges that originate in managed block content.</summary>
    internal IReadOnlyList<BirdBlockLineRange> BlockLineRanges { get; init; } = [];

    /// <summary>Resolves a line in the flattened configuration to the block it came from.</summary>
    /// <param name="generatedLine">The one-based line number in the generated configuration.</param>
    /// <returns>The block identifier and one-based line in its rendered source, if mapped.</returns>
    public (string BlockId, int Line)? FindBlockLocation(int generatedLine)
    {
        return FindBlockLocation(generatedLine, null) is { } source ? (source.BlockId, source.Line) : null;
    }

    /// <summary>Resolves a generated line and accounts for a source prefix removed during include expansion.</summary>
    /// <param name="generatedLine">The one-based line in the generated configuration.</param>
    /// <param name="byteColumn">The optional one-based UTF-8 byte column reported by BIRD.</param>
    /// <returns>The block ID, block line, and adjusted byte column if the source prefix changed.</returns>
    public (string BlockId, int Line, int? AdjustedByteColumn)? FindBlockLocation(int generatedLine, int? byteColumn)
    {
        foreach (var range in BlockLineRanges)
        {
            if (generatedLine < range.GeneratedStart)
            {
                break;
            }

            var offset = generatedLine - range.GeneratedStart;
            if (offset < range.LineCount)
            {
                var adjustedColumn = offset == 0 && range.FirstColumnByteOffset > 0 &&
                    byteColumn > 0 && byteColumn <= int.MaxValue - range.FirstColumnByteOffset
                    ? byteColumn + range.FirstColumnByteOffset
                    : null;
                return (range.BlockId, range.BlockStart + offset, adjustedColumn);
            }
        }

        return null;
    }
}

/// <summary>Maps consecutive lines of generated configuration to consecutive lines of a managed block.</summary>
/// <param name="GeneratedStart">The one-based first line in the generated text.</param>
/// <param name="LineCount">The number of lines mapped.</param>
/// <param name="BlockId">The identifier of the source block.</param>
/// <param name="BlockStart">The one-based first line in the block source.</param>
/// <param name="FirstColumnByteOffset">The bytes removed from the first source line's prefix during expansion.</param>
internal readonly record struct BirdBlockLineRange(
    int GeneratedStart, int LineCount, string BlockId, int BlockStart, int FirstColumnByteOffset);

/// <summary>
/// Provides helper methods for bird config generator.
/// </summary>
public static class BirdConfigGenerator
{
    /// <summary>
    /// Generates the bird config generator.
    /// </summary>
    /// <param name="nodeName">The node name.</param>
    /// <param name="birdRoot">The bird root.</param>
    /// <param name="configFile">The config file.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="disabledGlobalBlockIds">The disabled global block ids.</param>
    /// <param name="assets">The assets.</param>
    /// <param name="blobs">The blobs.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public static BirdGeneratedConfig Generate(
        string nodeName,
        string birdRoot,
        string configFile,
        IReadOnlyList<BirdBlockDescriptor> blocks,
        IReadOnlyList<string> disabledGlobalBlockIds,
        IReadOnlyList<BirdAssetDescriptor> assets,
        IReadOnlyDictionary<string, byte[]> blobs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(birdRoot);
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(disabledGlobalBlockIds);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(blobs);

        var merge = BirdBlockMerger.Merge(blocks, disabledGlobalBlockIds);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var builder = new StringBuilder();
        builder.Append("# Generated by dn42-daemon. Do not edit.\n");

        foreach (var block in merge.Blocks)
        {
            var content = GetVerifiedBlob(block.Sha256, block.Size, blobs, $"block '{block.Id}'");
            var relativePath = BirdConfigPaths.GetBlockRelativePath(block.Scope, nodeName, block.Id);
            files[relativePath] = content;
            builder.Append('\n');
            builder.Append("# ").Append(block.Order.ToString("D3", System.Globalization.CultureInfo.InvariantCulture))
                .Append(' ').Append(block.Scope == BirdBlockScope.Global ? "global" : "node")
                .Append(' ').Append(block.Id).Append('\n');
            var includePath = CombineRoot(birdRoot, relativePath);
            builder.Append("include \"").Append(includePath).Append("\";\n");
        }

        foreach (var asset in assets)
        {
            var content = GetVerifiedBlob(asset.Sha256, asset.Size, blobs, $"asset '{asset.Id}'");
            var relativePath = BirdConfigPaths.GetAssetRelativePath(asset.Path);
            files[relativePath] = content;
        }

        var birdConf = builder.ToString();
        var birdConfRelativePath = BirdConfigPaths.GetBirdConfRelativePath(configFile);
        files[birdConfRelativePath] = Encoding.UTF8.GetBytes(birdConf);

        return new BirdGeneratedConfig
        {
            ConfigFile = birdConfRelativePath,
            BirdConf = birdConf,
            BirdConfHash = ContentHash.Sha256Hex(birdConf),
            Files = files,
            MergedBlocks = merge.Blocks,
            Warnings = merge.Warnings
        };
    }

    /// <summary>
    /// Gets the verified blob.
    /// </summary>
    /// <param name="sha256">The sha256.</param>
    /// <param name="expectedSize">The expected size.</param>
    /// <param name="blobs">The blobs.</param>
    /// <param name="description">The description.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="BirdConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static byte[] GetVerifiedBlob(
        string sha256,
        long expectedSize,
        IReadOnlyDictionary<string, byte[]> blobs,
        string description)
    {
        if (!blobs.TryGetValue(sha256, out var content))
        {
            throw new BirdConfigurationException($"Missing blob for {description} ({sha256}).");
        }

        if (content.LongLength != expectedSize)
        {
            throw new BirdConfigurationException(
                $"Size mismatch for {description}: expected {expectedSize}, got {content.LongLength}.");
        }

        var actual = ContentHash.Sha256Hex(content);
        if (!string.Equals(actual, sha256, StringComparison.Ordinal))
        {
            throw new BirdConfigurationException(
                $"Hash mismatch for {description}: expected {sha256}, got {actual}.");
        }

        return content;
    }

    /// <summary>
    /// Performs the combine root operation.
    /// </summary>
    /// <param name="birdRoot">The bird root.</param>
    /// <param name="relativePath">The relative path.</param>
    /// <returns>The resulting string.</returns>
    private static string CombineRoot(string birdRoot, string relativePath)
    {
        var root = birdRoot.Replace(Path.DirectorySeparatorChar, '/').TrimEnd('/');
        return $"{root}/{relativePath}";
    }
}
