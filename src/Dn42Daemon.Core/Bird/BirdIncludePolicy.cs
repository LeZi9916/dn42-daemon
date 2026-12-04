using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Validation;
using System.Text;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird;

/// <summary>Restricts BIRD include directives to the candidate and explicitly registered node inputs.</summary>
public static partial class BirdIncludePolicy
{
    /// <summary>Limits the count of individually registered node files.</summary>
    public const int MaximumNodeFiles = 64;

    /// <summary>Reserves a subtree for root-managed node include snapshots.</summary>
    public const string SnapshotPrefix = "assets/.dn42-includes/";

    /// <summary>Limits bytes read from the node for one candidate.</summary>
    private const int MaximumCapturedBytes = 8 * 1024 * 1024;

    /// <summary>Decodes BIRD source without replacing invalid byte sequences.</summary>
    private static readonly Encoding s_utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Checks that a registered node path is one exact absolute filename.</summary>
    /// <param name="path">Path declared in the root-managed daemon configuration.</param>
    /// <returns>Whether the path denotes a supported absolute file.</returns>
    public static bool IsSupportedNodePath(string? path)
    {
        return path is not null && Path.IsPathFullyQualified(path) && HasSupportedSyntax(path) &&
               !Path.EndsInDirectorySeparator(path) &&
               string.Equals(path, Path.GetFullPath(path), StringComparison.Ordinal);
    }

    /// <summary>Captures and fixes all BIRD include targets for validation, production and future rollback.</summary>
    /// <param name="generated">Candidate built from uploaded and retained project files.</param>
    /// <param name="birdRoot">Destination directory for production BIRD configuration.</param>
    /// <param name="allowedNodeIncludes">Exact paths to trusted host files approved by the node administrator.</param>
    /// <param name="recordedFiles">Existing generation files for replay, or null to capture fresh node files.</param>
    /// <returns>A candidate whose include paths refer only to its own files and whose root hash commits to node snapshots.</returns>
    /// <exception cref="BirdConfigurationException">An include is not registered, unavailable, too large or unsafe.</exception>
    /// <exception cref="ArgumentNullException">The candidate or allowlist is null.</exception>
    /// <exception cref="IOException">A node file could not be read.</exception>
    public static BirdGeneratedConfig Prepare(
        BirdGeneratedConfig generated,
        string birdRoot,
        IReadOnlyList<string> allowedNodeIncludes,
        IReadOnlyDictionary<string, byte[]>? recordedFiles = null)
    {
        ArgumentNullException.ThrowIfNull(generated);
        ArgumentNullException.ThrowIfNull(allowedNodeIncludes);

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(birdRoot));
        if (!HasSupportedSyntax(root.Replace(Path.DirectorySeparatorChar, '/')) || allowedNodeIncludes.Count > MaximumNodeFiles ||
            allowedNodeIncludes.Any(static path => !IsSupportedNodePath(path)))
        {
            throw new BirdConfigurationException("The BIRD root or the registered node include allowlist is invalid.");
        }

        var allowed = allowedNodeIncludes.ToHashSet(StringComparer.Ordinal);
        var files = new Dictionary<string, byte[]>(generated.Files, StringComparer.Ordinal);
        foreach (var key in files.Keys)
        {
            if (!PathRules.TryNormalizeRelativePath(key, out var normalized) ||
                key != normalized || key.StartsWith(SnapshotPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new BirdConfigurationException($"Invalid or reserved BIRD file path '{key}'.");
            }
        }

        var main = BirdConfigPaths.GetBirdConfRelativePath(generated.ConfigFile);
        var mainPath = BirdConfigPaths.ToAbsolutePath(root, main);
        var blocks = Path.Combine(root, BirdConfigPaths.BlocksDirectory) + Path.DirectorySeparatorChar;
        var assets = Path.Combine(root, BirdConfigPaths.AssetsDirectory) + Path.DirectorySeparatorChar;
        if (allowed.Any(path => path == mainPath ||
                                path.StartsWith(blocks, StringComparison.Ordinal) ||
                                path.StartsWith(assets, StringComparison.Ordinal)))
        {
            throw new BirdConfigurationException(
                "Registered node files must be outside the main BIRD configuration and managed blocks/assets directories.");
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var captured = new HashSet<string>(StringComparer.Ordinal);
        var remaining = MaximumCapturedBytes;
        Rewrite(main, mainPath, 0);
        var birdConf = Decode(files[main], main);
        if (captured.Count > 0)
        {
            var fileDigests = captured.Order(StringComparer.Ordinal)
                .Select(key => key + " " + ContentHash.Sha256Hex(files[key]));
            birdConf += "\n# Managed node includes " + ContentHash.Sha256Hex(string.Join('\n', fileDigests)) + "\n";
            files[main] = s_utf8.GetBytes(birdConf);
        }

        return new BirdGeneratedConfig
        {
            ConfigFile = main,
            BirdConf = birdConf,
            BirdConfHash = ContentHash.Sha256Hex(birdConf),
            Files = files,
            MergedBlocks = generated.MergedBlocks,
            Warnings = generated.Warnings
        };

        void Rewrite(string key, string originalPath, int depth)
        {
            if (depth > 8 || !visiting.Add(key))
            {
                throw new BirdConfigurationException($"BIRD include recursion is too deep or cyclic in '{key}'.");
            }

            if (visited.Add(key))
            {
                if (!files.TryGetValue(key, out var file))
                {
                    throw new BirdConfigurationException($"BIRD candidate file '{key}' is missing.");
                }

                var text = Decode(file, key);
                var rewritten = Tokens().Replace(text, match =>
                {
                    var path = match.Groups["path"];
                    if (!path.Success)
                    {
                        return match.Value;
                    }

                    var literal = path.Value;
                    if (!HasSupportedSyntax(literal))
                    {
                        throw new BirdConfigurationException($"BIRD include in '{key}' must name an exact file.");
                    }

                    var absolute = Path.GetFullPath(literal, Path.GetDirectoryName(originalPath)!);
                    var relative = Path.GetRelativePath(root, absolute).Replace(Path.DirectorySeparatorChar, '/');
                    if (files.ContainsKey(relative) && !relative.StartsWith(SnapshotPrefix, StringComparison.Ordinal))
                    {
                        Rewrite(relative, absolute, depth + 1);
                    }
                    else if (recordedFiles is not null && relative.StartsWith(SnapshotPrefix, StringComparison.Ordinal) &&
                             recordedFiles.TryGetValue(relative, out var archived) && ValidSnapshotPath(relative))
                    {
                        AddCapture(relative, absolute, archived);
                        Rewrite(relative, absolute, depth + 1);
                    }
                    else
                    {
                        if (!allowed.Contains(absolute))
                        {
                            throw new BirdConfigurationException($"BIRD include '{literal}' in '{key}' is not in the candidate or registered on this node.");
                        }

                        relative = SnapshotPrefix + ContentHash.Sha256Hex(absolute) + ".conf";
                        if (!files.ContainsKey(relative))
                        {
                            if (recordedFiles is not null)
                            {
                                if (!recordedFiles.TryGetValue(relative, out archived))
                                {
                                    throw new BirdConfigurationException($"The retained generation does not contain a snapshot for node include '{literal}'.");
                                }

                                AddCapture(relative, absolute, archived);
                            }
                            else
                            {
                                using var stream = ProtectedBirdFiles.OpenRegularFile(absolute);
                                if (stream.Length > remaining)
                                {
                                    throw new BirdConfigurationException("The registered BIRD includes exceed the candidate size limit.");
                                }

                                var bytes = new byte[(int)stream.Length];
                                stream.ReadExactly(bytes);
                                AddCapture(relative, absolute, bytes);
                            }
                        }

                        Rewrite(relative, absolute, depth + 1);
                    }

                    var offset = path.Index - match.Index;
                    return string.Concat(
                        match.Value.AsSpan(0, offset),
                        BirdConfigPaths.ToAbsolutePath(root, relative).Replace(Path.DirectorySeparatorChar, '/'),
                        match.Value.AsSpan(offset + path.Length));
                });
                if (!string.Equals(text, rewritten, StringComparison.Ordinal))
                {
                    files[key] = s_utf8.GetBytes(rewritten);
                }
            }

            visiting.Remove(key);
        }

        void AddCapture(string key, string sourcePath, byte[] content)
        {
            if (!captured.Add(key))
            {
                return;
            }

            if (captured.Count > MaximumNodeFiles || content.Length > remaining)
            {
                throw new BirdConfigurationException($"BIRD include snapshot for '{sourcePath}' exceeds the capture budget.");
            }

            remaining -= content.Length;
            files.Add(key, content);
        }
    }

    /// <summary>Checks whether a persisted path is in the fixed include snapshot namespace.</summary>
    /// <param name="relative">Path relative to the BIRD root.</param>
    /// <returns>Whether it consists of the reserved prefix, a SHA-256 value and the expected suffix.</returns>
    private static bool ValidSnapshotPath(string relative)
    {
        return relative.Length == SnapshotPrefix.Length + 69 &&
               relative.EndsWith(".conf", StringComparison.Ordinal) &&
               ContentHash.IsValidSha256Hex(relative[SnapshotPrefix.Length..^5]);
    }

    /// <summary>Rejects glob syntax, escaping and control characters in an include pathname.</summary>
    /// <param name="value">Literal path before normalization.</param>
    /// <returns>Whether BIRD will interpret it as an ordinary path.</returns>
    private static bool HasSupportedSyntax(string value)
    {
        return value.Length > 0 && value.IndexOfAny(['*', '?', '[', ']', '{', '}', '~', '\\', '"', '\0', '\r', '\n']) < 0;
    }

    /// <summary>Reads configuration as UTF-8 while preserving all unchanged bytes.</summary>
    /// <param name="bytes">Configuration contents.</param>
    /// <param name="path">Relevant file path for the diagnostic.</param>
    /// <returns>Decoded configuration text.</returns>
    /// <exception cref="BirdConfigurationException">The input is not valid UTF-8 text.</exception>
    private static string Decode(byte[] bytes, string path)
    {
        try
        {
            return s_utf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException exception)
        {
            throw new BirdConfigurationException($"BIRD configuration '{path}' must be UTF-8.", exception);
        }
    }

    /// <summary>Matches include directives after any supported source line ending and skips comments and quoted data.</summary>
    /// <returns>A regex for scanning a configuration fragment.</returns>
    [GeneratedRegex("""(?:^|(?<=\r))[ \t]*include[ \t]*"(?<path>[^"\r\n]*)"[ \t]*;|/\*(?s:.*?)\*/|#[^\r\n]*|"(?:\\.|[^"\\])*"|'(?:\\.|[^'\\])*'""",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();
}
