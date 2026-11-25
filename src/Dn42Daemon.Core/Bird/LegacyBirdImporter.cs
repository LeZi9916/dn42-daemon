using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Legacy bird importer.
    /// </summary>
    public sealed partial class LegacyBirdImporter
    {
        /// <summary>
        /// Stores the  refs root.
        /// </summary>
        private readonly string _refsRoot;

        /// <summary>
        /// Initializes a new instance of the LegacyBirdImporter class.
        /// </summary>
        /// <param name="refsRoot">The refs root.</param>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public LegacyBirdImporter(string refsRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(refsRoot);
            _refsRoot = Path.GetFullPath(refsRoot);
        }

        /// <summary>
        /// Imports the legacy bird importer.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="DirectoryNotFoundException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="FileNotFoundException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public ImportedProject Import()
        {
            if (!Directory.Exists(_refsRoot))
            {
                throw new DirectoryNotFoundException($"refs directory not found: {_refsRoot}");
            }

            var birdConfPath = Path.Combine(_refsRoot, "bird.conf");
            if (!File.Exists(birdConfPath))
            {
                throw new FileNotFoundException("bird.conf not found in refs directory.", birdConfPath);
            }

            var warnings = new List<string>();
            var globalBlocks = new List<BirdBlockDefinition>();
            var globalIds = new HashSet<string>(StringComparer.Ordinal);
            var assets = new List<BirdAssetDefinition>();
            var nodeNames = DiscoverNodes(warnings);
            if (nodeNames.Count == 0)
            {
                throw new InvalidOperationException("No valid node directories were found under refs/node.");
            }

            var nodeBlockLists = nodeNames.ToDictionary(
                static name => name,
                static _ => new List<BirdBlockDefinition>(),
                StringComparer.Ordinal);
            var nodeIds = nodeNames.ToDictionary(
                static name => name,
                static _ => new HashSet<string>(StringComparer.Ordinal),
                StringComparer.Ordinal);
            var nodeConfigurations = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal);
            var routeFiles = new HashSet<string>(StringComparer.Ordinal);

            var currentOrder = 10;
            var idOrder = 10;
            var staticOrder = 180;

            var segments = BirdConfigTextParser.ParseTopLevel(File.ReadAllText(birdConfPath));
            foreach (var segment in segments)
            {
                if (segment.Kind == TopLevelSegmentKind.Include)
                {
                    var relativePath = NormalizeIncludePath(segment.IncludePath ?? string.Empty);
                    if (string.Equals(relativePath, "conf.d/local/id.conf", StringComparison.Ordinal))
                    {
                        idOrder = currentOrder;
                        currentOrder += 10;
                        continue;
                    }

                    if (string.Equals(relativePath, "conf.d/static.conf", StringComparison.Ordinal))
                    {
                        staticOrder = currentOrder;
                        var staticCount = ImportStaticBlocks(
                            staticOrder,
                            nodeNames,
                            nodeBlockLists,
                            nodeIds,
                            routeFiles,
                            warnings);
                        currentOrder += Math.Max(staticCount, 1) * 10;
                        continue;
                    }

                    if (relativePath.Contains('*', StringComparison.Ordinal))
                    {
                        var expanded = ExpandGlob(relativePath);
                        if (expanded.Count == 0)
                        {
                            warnings.Add($"Include glob '{relativePath}' matched no files.");
                        }

                        foreach (var file in expanded)
                        {
                            AddGlobalFile(file, currentOrder, globalBlocks, globalIds, assets, warnings);
                            currentOrder += 10;
                        }

                        continue;
                    }

                    AddGlobalFile(relativePath, currentOrder, globalBlocks, globalIds, assets, warnings);
                    currentOrder += 10;
                    continue;
                }

                var text = segment.Content.Trim();
                if (text.Length == 0)
                {
                    continue;
                }

                var kind = DetermineKind(string.Empty, text);
                AddGlobalText(text, currentOrder, kind, globalBlocks, globalIds, warnings);
                currentOrder += 10;
            }

            foreach (var nodeName in nodeNames)
            {
                var nodeDir = Path.Combine(_refsRoot, "node", nodeName);
                var idPath = Path.Combine(nodeDir, "id.conf");
                var idContent = File.Exists(idPath) ? File.ReadAllText(idPath) : string.Empty;
                if (!File.Exists(idPath))
                {
                    warnings.Add($"Node '{nodeName}' has no id.conf.");
                }

                AddNodeBlock(
                    nodeName,
                    new BirdBlockDefinition
                    {
                        Id = MakeUnique("node.id", nodeIds[nodeName]),
                        Title = $"{nodeName} identity",
                        Kind = BirdBlockKind.Defines,
                        Order = idOrder,
                        Enabled = true,
                        Content = idContent
                    },
                    nodeBlockLists,
                    nodeIds);

                var parsed = IdConfParser.Parse(idContent);
                foreach (var warning in parsed.Warnings)
                {
                    warnings.Add($"{nodeName}: {warning}");
                }

                nodeConfigurations[nodeName] = new NodeConfiguration
                {
                    Name = nodeName,
                    Identity = parsed.Identity
                };

                var extraOrder = 500;
                foreach (var extraPath in Directory.EnumerateFiles(nodeDir, "*.conf").OrderBy(static path => path, StringComparer.Ordinal))
                {
                    var fileName = Path.GetFileName(extraPath);
                    if (string.Equals(fileName, "id.conf", StringComparison.Ordinal) ||
                        routeFiles.Contains(fileName))
                    {
                        continue;
                    }

                    var content = File.ReadAllText(extraPath);
                    AddNodeBlock(
                        nodeName,
                        new BirdBlockDefinition
                        {
                            Id = MakeUnique("node.extra." + Slug(fileName), nodeIds[nodeName]),
                            Title = $"{nodeName} {fileName}",
                            Kind = DetermineKind(string.Empty, content),
                            Order = extraOrder,
                            Enabled = true,
                            Content = content
                        },
                        nodeBlockLists,
                        nodeIds);
                    extraOrder += 10;
                }
            }

            var assetPath = Path.Combine(_refsRoot, "conf.d", "suspended_routes_custom.json");
            if (File.Exists(assetPath))
            {
                assets.Add(new BirdAssetDefinition
                {
                    Id = "legacy.suspended_routes_custom",
                    Path = "assets/suspended_routes_custom.json",
                    Content = File.ReadAllText(assetPath)
                });
            }

            return new ImportedProject
            {
                Project = new ProjectDefinition
                {
                    Name = "dn42",
                    Nodes = nodeNames,
                    SharedBirdDirectory = "shared/bird",
                    NodesDirectory = "nodes"
                },
                GlobalBlocks = new BirdBlockSet
                {
                    Blocks = globalBlocks
                },
                NodeBlocks = nodeNames.ToDictionary(
                    static name => name,
                    name => new BirdBlockSet
                    {
                        Blocks = nodeBlockLists[name]
                    },
                    StringComparer.Ordinal),
                Nodes = nodeConfigurations,
                Assets = assets,
                Warnings = warnings
            };
        }

        /// <summary>
        /// Performs the discover nodes operation.
        /// </summary>
        /// <param name="warnings">The warnings.</param>
        /// <returns>The resulting collection.</returns>
        private List<string> DiscoverNodes(List<string> warnings)
        {
            var nodesRoot = Path.Combine(_refsRoot, "node");
            if (!Directory.Exists(nodesRoot))
            {
                return [];
            }

            var nodes = new List<string>();
            foreach (var directory in Directory.EnumerateDirectories(nodesRoot).OrderBy(static path => path, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(directory);
                if (!PathRules.IsValidNodeName(name))
                {
                    warnings.Add($"Ignoring invalid node directory '{name}'.");
                    continue;
                }

                nodes.Add(name);
            }

            return nodes;
        }

        /// <summary>
        /// Imports the static blocks.
        /// </summary>
        /// <param name="order">The order.</param>
        /// <param name="nodeNames">The node names.</param>
        /// <param name="nodeBlockLists">The node block lists.</param>
        /// <param name="nodeIds">The node ids.</param>
        /// <param name="routeFiles">The route files.</param>
        /// <param name="warnings">The warnings.</param>
        /// <returns>The resulting numeric value.</returns>
        private int ImportStaticBlocks(
            int order,
            IReadOnlyList<string> nodeNames,
            Dictionary<string, List<BirdBlockDefinition>> nodeBlockLists,
            Dictionary<string, HashSet<string>> nodeIds,
            HashSet<string> routeFiles,
            List<string> warnings)
        {
            var staticPath = Path.Combine(_refsRoot, "conf.d", "static.conf");
            if (!File.Exists(staticPath))
            {
                warnings.Add("static.conf referenced by bird.conf was not found.");
                return 0;
            }

            var segments = BirdConfigTextParser.ParseTopLevel(File.ReadAllText(staticPath));
            var staticSegments = segments
                .Where(static segment => segment.Kind == TopLevelSegmentKind.Text)
                .Where(static segment => segment.Content.TrimStart().StartsWith("protocol static", StringComparison.Ordinal))
                .ToList();

            if (staticSegments.Count == 0)
            {
                warnings.Add("static.conf contains no protocol static blocks.");
                return 0;
            }

            for (var index = 0; index < staticSegments.Count; index++)
            {
                var segment = staticSegments[index];
                var includePath = BirdConfigTextParser.FindFirstInclude(segment.Content);
                if (includePath is null)
                {
                    warnings.Add("A protocol static block in static.conf has no include path.");
                    continue;
                }

                var routeFile = Path.GetFileName(includePath);
                routeFiles.Add(routeFile);
                foreach (var nodeName in nodeNames)
                {
                    var routePath = Path.Combine(_refsRoot, "node", nodeName, routeFile);
                    var routeContent = File.Exists(routePath) ? File.ReadAllText(routePath) : string.Empty;
                    if (!File.Exists(routePath))
                    {
                        warnings.Add($"Node '{nodeName}' has no {routeFile}; using an empty route block.");
                    }

                    var content = BirdConfigTextParser.ReplaceFirstInclude(segment.Content, routeContent);
                    var blockId = MakeUnique("node.static." + Slug(routeFile), nodeIds[nodeName]);
                    AddNodeBlock(
                        nodeName,
                        new BirdBlockDefinition
                        {
                            Id = blockId,
                            Title = $"{nodeName} {routeFile}",
                            Kind = BirdBlockKind.Protocol,
                            Order = order + (index * 10),
                            Enabled = true,
                            Content = content
                        },
                        nodeBlockLists,
                        nodeIds);
                }
            }

            return staticSegments.Count;
        }

        /// <summary>
        /// Adds the global file.
        /// </summary>
        /// <param name="relativePath">The relative path.</param>
        /// <param name="order">The order.</param>
        /// <param name="globalBlocks">The global blocks.</param>
        /// <param name="globalIds">The global ids.</param>
        /// <param name="assets">The assets.</param>
        /// <param name="warnings">The warnings.</param>
        private void AddGlobalFile(
            string relativePath,
            int order,
            List<BirdBlockDefinition> globalBlocks,
            HashSet<string> globalIds,
            List<BirdAssetDefinition> assets,
            List<string> warnings)
        {
            if (relativePath.StartsWith("conf.d/local/", StringComparison.Ordinal))
            {
                return;
            }

            var fullPath = Path.Combine(_refsRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                warnings.Add($"Included file '{relativePath}' was not found.");
                return;
            }

            if (relativePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                assets.Add(new BirdAssetDefinition
                {
                    Id = MakeUnique("asset." + Slug(relativePath), new HashSet<string>(assets.Select(static asset => asset.Id), StringComparer.Ordinal)),
                    Path = "assets/" + Slug(relativePath) + ".json",
                    Content = File.ReadAllText(fullPath)
                });
                return;
            }

            var content = File.ReadAllText(fullPath);
            var id = MakeUnique("global." + Slug(relativePath), globalIds);
            globalBlocks.Add(new BirdBlockDefinition
            {
                Id = id,
                Title = relativePath,
                Kind = DetermineKind(relativePath, content),
                Order = order,
                Enabled = true,
                Content = content
            });
        }

        /// <summary>
        /// Adds the global text.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="order">The order.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="globalBlocks">The global blocks.</param>
        /// <param name="globalIds">The global ids.</param>
        /// <param name="warnings">The warnings.</param>
        private static void AddGlobalText(
            string text,
            int order,
            BirdBlockKind kind,
            List<BirdBlockDefinition> globalBlocks,
            HashSet<string> globalIds,
            List<string> warnings)
        {
            var firstLine = text.Split('\n', 2)[0].Trim();
            if (firstLine.Length == 0)
            {
                firstLine = "raw";
            }

            var id = MakeUnique("global." + Slug(firstLine), globalIds);
            globalBlocks.Add(new BirdBlockDefinition
            {
                Id = id,
                Title = firstLine,
                Kind = kind,
                Order = order,
                Enabled = true,
                Content = text
            });

            if (kind == BirdBlockKind.Raw)
            {
                warnings.Add($"Imported unrecognized top-level text as raw block '{id}'.");
            }
        }

        /// <summary>
        /// Adds the node block.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <param name="block">The block.</param>
        /// <param name="nodeBlockLists">The node block lists.</param>
        /// <param name="nodeIds">The node ids.</param>
        private static void AddNodeBlock(
            string nodeName,
            BirdBlockDefinition block,
            Dictionary<string, List<BirdBlockDefinition>> nodeBlockLists,
            Dictionary<string, HashSet<string>> nodeIds)
        {
            block = new BirdBlockDefinition
            {
                Id = block.Id,
                Title = block.Title,
                Kind = block.Kind,
                Order = block.Order,
                Enabled = block.Enabled,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                Content = block.Content
            };
            nodeBlockLists[nodeName].Add(block);
            nodeIds[nodeName].Add(block.Id);
        }

        /// <summary>
        /// Performs the determine kind operation.
        /// </summary>
        /// <param name="relativePath">The relative path.</param>
        /// <param name="content">The content.</param>
        /// <returns>The result of the operation.</returns>
        private static BirdBlockKind DetermineKind(string relativePath, string content)
        {
            var path = relativePath.Replace('\\', '/');
            if (path.EndsWith(".table", StringComparison.OrdinalIgnoreCase))
            {
                return BirdBlockKind.Tables;
            }

            if (path.Contains("filter", StringComparison.OrdinalIgnoreCase))
            {
                return BirdBlockKind.Filters;
            }

            if (path.Contains("functions", StringComparison.OrdinalIgnoreCase))
            {
                return BirdBlockKind.Functions;
            }

            if (path.StartsWith("templates/", StringComparison.Ordinal))
            {
                return BirdBlockKind.Template;
            }

            if (path.StartsWith("peers/", StringComparison.Ordinal))
            {
                return BirdBlockKind.Peer;
            }

            var trimmed = content.TrimStart();
            if (trimmed.StartsWith("template ", StringComparison.Ordinal))
            {
                return BirdBlockKind.Template;
            }

            if (trimmed.StartsWith("protocol ", StringComparison.Ordinal))
            {
                return BirdBlockKind.Protocol;
            }

            if (trimmed.Contains("define ", StringComparison.Ordinal))
            {
                return BirdBlockKind.Defines;
            }

            return BirdBlockKind.Raw;
        }

        /// <summary>
        /// Performs the expand glob operation.
        /// </summary>
        /// <param name="relativePath">The relative path.</param>
        /// <returns>The resulting collection.</returns>
        private List<string> ExpandGlob(string relativePath)
        {
            var directory = Path.GetDirectoryName(relativePath);
            var pattern = Path.GetFileName(relativePath);
            var searchDirectory = Path.Combine(_refsRoot, (directory ?? string.Empty).Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(searchDirectory))
            {
                return [];
            }

            return Directory.EnumerateFiles(searchDirectory, pattern)
                .OrderBy(static path => Path.GetFileName(path), StringComparer.Ordinal)
                .Select(path => string.IsNullOrEmpty(directory)
                    ? Path.GetFileName(path)
                    : directory.Replace('\\', '/') + "/" + Path.GetFileName(path))
                .ToList();
        }

        /// <summary>
        /// Normalizes the include path.
        /// </summary>
        /// <param name="includePath">The include path.</param>
        /// <returns>The resulting string.</returns>
        private static string NormalizeIncludePath(string includePath)
        {
            var normalized = includePath.Replace('\\', '/').Trim();
            const string Prefix = "/etc/bird/";
            if (normalized.StartsWith(Prefix, StringComparison.Ordinal))
            {
                normalized = normalized[Prefix.Length..];
            }
            else if (normalized.StartsWith('/'))
            {
                normalized = normalized.TrimStart('/');
            }

            return normalized;
        }

        /// <summary>
        /// Performs the make unique operation.
        /// </summary>
        /// <param name="baseId">The base id.</param>
        /// <param name="ids">The ids.</param>
        /// <returns>The resulting string.</returns>
        private static string MakeUnique(string baseId, HashSet<string> ids)
        {
            var candidate = baseId;
            var suffix = 2;
            while (!ids.Add(candidate))
            {
                candidate = baseId + "." + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }

            return candidate;
        }

        /// <summary>
        /// Performs the slug operation.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string Slug(string value)
        {
            var chars = new List<char>(value.Length);
            foreach (var c in value.ToLowerInvariant())
            {
                if (char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
                {
                    chars.Add(c);
                }
                else
                {
                    chars.Add('.');
                }
            }

            var slug = new string([.. chars]);
            slug = MultipleDotsRegex().Replace(slug, ".");
            slug = slug.Trim('.');
            if (string.IsNullOrEmpty(slug))
            {
                slug = "raw";
            }

            if (!char.IsAsciiLetterOrDigit(slug[0]))
            {
                slug = "b." + slug;
            }

            if (slug.Length > 60)
            {
                slug = slug[..60].TrimEnd('.');
            }

            return slug;
        }

        /// <summary>
        /// Performs the multiple dots regex operation.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        [GeneratedRegex("\\.+", RegexOptions.CultureInvariant)]
        private static partial Regex MultipleDotsRegex();
    }
}
