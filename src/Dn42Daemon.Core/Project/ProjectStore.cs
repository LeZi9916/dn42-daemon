using Dn42Daemon.Contracts;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.Project;

/// <summary>
/// Provides helper methods for project store.
/// </summary>
public static class ProjectStore
{
    /// <summary>
    /// Loads the project store.
    /// </summary>
    /// <param name="projectRoot">The project root.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="FileNotFoundException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public static ProjectSnapshot Load(string projectRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        var root = Path.GetFullPath(projectRoot);
        var projectPath = Path.Combine(root, ProjectPaths.ProjectFile);
        if (!File.Exists(projectPath))
        {
            throw new FileNotFoundException("Project file not found.", projectPath);
        }

        var project = ReadJson<ProjectDefinition>(projectPath);
        if (project.SchemaVersion != SchemaVersions.Project)
        {
            throw new InvalidDataException($"Unsupported project schema version {project.SchemaVersion}.");
        }

        if (project.Nodes.Count == 0 || project.Nodes.Distinct(StringComparer.Ordinal).Count() != project.Nodes.Count)
        {
            throw new InvalidDataException("Project node list is empty or contains duplicates.");
        }

        var sharedBirdPath = ProjectPaths.GetSharedBirdPath(root);
        var globalDocument = ReadBirdDocument(sharedBirdPath);
        var globalBlocks = LoadBlocks(root, BirdBlockScope.Global, null, globalDocument);
        var assets = LoadAssets(root, globalDocument);
        var nodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal);
        var nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal);

        foreach (var nodeName in project.Nodes)
        {
            if (!PathRules.IsValidNodeName(nodeName))
            {
                throw new InvalidDataException($"Invalid node name '{nodeName}'.");
            }

            var nodePath = ProjectPaths.GetNodePath(root, nodeName);
            var nodeFile = Path.Combine(nodePath, ProjectPaths.NodeFile);
            if (!File.Exists(nodeFile))
            {
                throw new FileNotFoundException($"Node file for '{nodeName}' was not found.", nodeFile);
            }

            var node = ReadJson<NodeConfiguration>(nodeFile);
            if (!string.Equals(node.Name, nodeName, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Node file '{nodeFile}' has name '{node.Name}'.");
            }

            // Version 1 remains readable so projects written before node variables and
            // connection settings were introduced keep loading.
            if (node.SchemaVersion is not (1 or SchemaVersions.Node))
            {
                throw new InvalidDataException(
                    $"Unsupported node schema version {node.SchemaVersion} in '{nodeFile}'.");
            }

            var nodeBirdPath = ProjectPaths.GetNodeBirdPath(root, nodeName);
            var nodeDocument = ReadBirdDocument(nodeBirdPath);
            nodeBlocks[nodeName] = LoadBlocks(root, BirdBlockScope.Node, nodeName, nodeDocument);
            nodes[nodeName] = node;
        }

        var catalog = globalDocument.PeerTemplates;
        foreach (var peer in catalog?.Peers ?? [])
        {
            var block = peer.Block;
            if (!nodeBlocks.TryGetValue(peer.NodeName, out var nodeSet) ||
                !PathRules.IsValidBlockId(block.Id) || block.Kind != BirdBlockKind.Peer ||
                nodeSet.Blocks.Any(existing => existing.Id == block.Id))
            {
                throw new InvalidDataException($"Invalid linked peer '{peer.NodeName}/{block.Id}'.");
            }

            nodeSet.Blocks.Add(new BirdBlockDefinition
            {
                Id = block.Id,
                Title = block.Title,
                Kind = block.Kind,
                Order = block.Order,
                Enabled = block.Enabled,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                PeerTemplate = peer.Binding
            });
        }

        return new ProjectSnapshot
        {
            RootPath = root,
            PeerTemplates = catalog?.Templates ?? [],
            Project = project,
            GlobalBlocks = globalBlocks,
            NodeBlocks = nodeBlocks,
            Nodes = nodes,
            Assets = assets
        };
    }

    /// <summary>
    /// Saves the project store.
    /// </summary>
    /// <param name="projectRoot">The project root.</param>
    /// <param name="snapshot">The snapshot.</param>
    /// <param name="deletedNodeNames">The deleted node names.</param>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public static void Save(
        string projectRoot,
        ProjectSnapshot snapshot,
        IReadOnlyCollection<string>? deletedNodeNames = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
        ArgumentNullException.ThrowIfNull(snapshot);

        var root = Path.GetFullPath(projectRoot);
        Directory.CreateDirectory(root);
        var project = snapshot.Project;
        if (project.Nodes.Count == 0 || project.Nodes.Distinct(StringComparer.Ordinal).Count() != project.Nodes.Count)
        {
            throw new InvalidDataException("Project node list is empty or contains duplicates.");
        }

        var sharedBirdPath = ProjectPaths.GetSharedBirdPath(root);
        Directory.CreateDirectory(sharedBirdPath);
        var linkedPeers = new List<StoredLinkedPeer>();
        foreach (var nodeName in project.Nodes)
        {
            if (snapshot.NodeBlocks.TryGetValue(nodeName, out var nodeSet))
            {
                foreach (var block in nodeSet.Blocks)
                {
                    if (block.PeerTemplate is { } binding)
                    {
                        linkedPeers.Add(new StoredLinkedPeer { NodeName = nodeName, Block = block, Binding = binding });
                    }
                }
            }
        }

        var globalDocument = new BirdProjectDocument
        {
            Blocks = [.. snapshot.GlobalBlocks.Blocks],
            Assets = [.. snapshot.Assets],
            PeerTemplates = snapshot.PeerTemplates.Count == 0 && linkedPeers.Count == 0
                ? null
                : new PeerTemplateCatalog { Templates = [.. snapshot.PeerTemplates], Peers = linkedPeers }
        };
        var birdDocuments = new List<(string Path, BirdProjectDocument Document)>
        {
            (Path.Combine(sharedBirdPath, ProjectPaths.BirdDocumentFile), globalDocument)
        };
        var obsoleteBlockFiles = new List<string>();
        WriteBlocks(root, BirdBlockScope.Global, null, globalDocument.Blocks, obsoleteBlockFiles);

        foreach (var nodeName in project.Nodes)
        {
            if (!snapshot.NodeBlocks.TryGetValue(nodeName, out var nodeBlocks) ||
                !snapshot.Nodes.TryGetValue(nodeName, out var node))
            {
                throw new InvalidDataException($"Missing node data for '{nodeName}'.");
            }

            if (!string.Equals(node.Name, nodeName, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Node '{nodeName}' configuration name mismatch.");
            }

            var nodePath = ProjectPaths.GetNodePath(root, nodeName);
            Directory.CreateDirectory(nodePath);
            WriteJson(Path.Combine(nodePath, ProjectPaths.NodeFile), node);

            var nodeBirdPath = ProjectPaths.GetNodeBirdPath(root, nodeName);
            Directory.CreateDirectory(nodeBirdPath);
            var nodeDocument = new BirdProjectDocument
            {
                Blocks = nodeBlocks.Blocks.Where(static block => block.PeerTemplate is null).ToList(),
                DisabledGlobalBlockIds = [.. nodeBlocks.DisabledGlobalBlockIds]
            };
            WriteBlocks(root, BirdBlockScope.Node, nodeName, nodeDocument.Blocks, obsoleteBlockFiles);
            birdDocuments.Add((Path.Combine(nodeBirdPath, ProjectPaths.BirdDocumentFile), nodeDocument));
        }

        // Publish scope changes only after all block contents exist at their destinations.
        foreach (var (path, document) in birdDocuments)
        {
            WriteJson(path, document);
        }

        SaveAssets(root, snapshot.Assets);

        // Write the project manifest last: if a node payload or block file fails, the
        // previously saved project file keeps pointing at the last complete layout.
        WriteJson(Path.Combine(root, ProjectPaths.ProjectFile), project);

        foreach (var obsoleteBlockFile in obsoleteBlockFiles)
        {
            File.Delete(obsoleteBlockFile);
        }

        if (deletedNodeNames is { Count: > 0 })
        {
            var activeNodes = new HashSet<string>(project.Nodes, StringComparer.Ordinal);
            foreach (var nodeName in deletedNodeNames)
            {
                if (!PathRules.IsValidNodeName(nodeName) || activeNodes.Contains(nodeName))
                {
                    continue;
                }

                var nodePath = ProjectPaths.GetNodePath(root, nodeName);
                if (Directory.Exists(nodePath))
                {
                    Directory.Delete(nodePath, recursive: true);
                }
            }
        }
    }

    /// <summary>
    /// Imports the project store.
    /// </summary>
    /// <param name="refsRoot">The refs root.</param>
    /// <param name="projectRoot">The project root.</param>
    /// <returns>The result of the operation.</returns>
    public static ImportedProject Import(string refsRoot, string projectRoot)
    {
        var imported = new LegacyBirdImporter(refsRoot).Import();
        var snapshot = new ProjectSnapshot
        {
            Project = imported.Project,
            GlobalBlocks = imported.GlobalBlocks,
            NodeBlocks = imported.NodeBlocks,
            Nodes = imported.Nodes,
            Assets = imported.Assets
        };

        Save(projectRoot, snapshot);
        CopyLegacyScripts(refsRoot, projectRoot, imported.Project.Nodes);
        return imported;
    }

    /// <summary>
    /// Reads the bird document.
    /// </summary>
    /// <param name="birdPath">The bird path.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static BirdProjectDocument ReadBirdDocument(string birdPath)
    {
        var documentPath = Path.Combine(birdPath, ProjectPaths.BirdDocumentFile);
        if (!File.Exists(documentPath))
        {
            return new BirdProjectDocument();
        }

        var document = ReadJson<BirdProjectDocument>(documentPath);
        if (document.SchemaVersion != SchemaVersions.BirdBlocks)
        {
            throw new InvalidDataException($"Unsupported Bird block schema version {document.SchemaVersion}.");
        }

        return document;
    }

    /// <summary>
    /// Loads the blocks.
    /// </summary>
    /// <param name="projectRoot">The project root.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="nodeName">The node name.</param>
    /// <param name="document">The document.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="FileNotFoundException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static BirdBlockSet LoadBlocks(
        string projectRoot,
        BirdBlockScope scope,
        string? nodeName,
        BirdProjectDocument document)
    {
        var blocks = new List<BirdBlockDefinition>();
        foreach (var block in document.Blocks)
        {
            if (!PathRules.IsValidBlockId(block.Id))
            {
                throw new InvalidDataException($"Invalid block id '{block.Id}'.");
            }

            var contentPath = ProjectPaths.GetBlockContentPath(projectRoot, scope, nodeName, block.Id);
            if (!File.Exists(contentPath))
            {
                throw new FileNotFoundException($"Block content for '{block.Id}' was not found.", contentPath);
            }

            blocks.Add(new BirdBlockDefinition
            {
                Id = block.Id,
                Title = block.Title,
                Kind = block.Kind,
                Order = block.Order,
                Enabled = block.Enabled,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                Content = File.ReadAllText(contentPath)
            });
        }

        return new BirdBlockSet
        {
            Blocks = blocks,
            DisabledGlobalBlockIds = [.. document.DisabledGlobalBlockIds]
        };
    }

    /// <summary>
    /// Loads the assets.
    /// </summary>
    /// <param name="projectRoot">The project root.</param>
    /// <param name="document">The document.</param>
    /// <returns>The resulting collection.</returns>
    /// <exception cref="FileNotFoundException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static List<BirdAssetDefinition> LoadAssets(string projectRoot, BirdProjectDocument document)
    {
        var assets = new List<BirdAssetDefinition>();
        foreach (var asset in document.Assets)
        {
            var contentPath = ProjectPaths.GetAssetContentPath(projectRoot, asset.Id);
            if (!File.Exists(contentPath))
            {
                throw new FileNotFoundException($"Asset content for '{asset.Id}' was not found.", contentPath);
            }

            assets.Add(new BirdAssetDefinition
            {
                Id = asset.Id,
                Path = asset.Path,
                Content = File.ReadAllText(contentPath)
            });
        }

        return assets;
    }

    /// <summary>Writes block contents and collects obsolete paths for deletion after publishing the project.</summary>
    /// <param name="projectRoot">The project root.</param>
    /// <param name="scope">The block scope.</param>
    /// <param name="nodeName">The owning node for node-scoped blocks.</param>
    /// <param name="blocks">The blocks to write.</param>
    /// <param name="obsoleteBlockFiles">The paths to remove after the project has been written.</param>
    /// <exception cref="InvalidDataException">A block ID is repeated.</exception>
    /// <exception cref="ArgumentException">The scope, node name, or block ID is invalid.</exception>
    /// <exception cref="IOException">A directory or block file could not be accessed.</exception>
    /// <exception cref="UnauthorizedAccessException">The caller cannot access the block directory or file.</exception>
    private static void WriteBlocks(
        string projectRoot,
        BirdBlockScope scope,
        string? nodeName,
        IReadOnlyList<BirdBlockDefinition> blocks,
        List<string> obsoleteBlockFiles)
    {
        var directory = scope == BirdBlockScope.Global
            ? Path.Combine(ProjectPaths.GetSharedBirdPath(projectRoot), ProjectPaths.BlockContentDirectory)
            : Path.Combine(ProjectPaths.GetNodeBirdPath(projectRoot, nodeName!), ProjectPaths.BlockContentDirectory);
        Directory.CreateDirectory(directory);

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var block in blocks)
        {
            if (!ids.Add(block.Id))
            {
                throw new InvalidDataException($"Duplicate block id '{block.Id}'.");
            }

            var path = ProjectPaths.GetBlockContentPath(projectRoot, scope, nodeName, block.Id);
            WriteText(path, block.Content);
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*.conf"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (!ids.Contains(id))
            {
                obsoleteBlockFiles.Add(file);
            }
        }
    }

    /// <summary>
    /// Saves the assets.
    /// </summary>
    /// <param name="projectRoot">The project root.</param>
    /// <param name="assets">The assets.</param>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static void SaveAssets(string projectRoot, IReadOnlyList<BirdAssetDefinition> assets)
    {
        var directory = Path.Combine(ProjectPaths.GetSharedBirdPath(projectRoot), ProjectPaths.AssetContentDirectory);
        Directory.CreateDirectory(directory);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asset in assets)
        {
            if (!ids.Add(asset.Id))
            {
                throw new InvalidDataException($"Duplicate asset id '{asset.Id}'.");
            }

            if (!PathRules.IsValidAssetPath(asset.Path))
            {
                throw new InvalidDataException($"Invalid asset path '{asset.Path}'.");
            }

            WriteText(ProjectPaths.GetAssetContentPath(projectRoot, asset.Id), asset.Content);
        }

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (!ids.Contains(Path.GetFileName(file)))
            {
                File.Delete(file);
            }
        }
    }

    /// <summary>
    /// Copies the legacy scripts.
    /// </summary>
    /// <param name="refsRoot">The refs root.</param>
    /// <param name="projectRoot">The project root.</param>
    /// <param name="nodes">The nodes.</param>
    private static void CopyLegacyScripts(string refsRoot, string projectRoot, IEnumerable<string> nodes)
    {
        foreach (var node in nodes)
        {
            var source = Path.Combine(refsRoot, "node", node, "update_conf_core.sh");
            if (!File.Exists(source))
            {
                continue;
            }

            var targetDirectory = Path.Combine(projectRoot, "legacy", node);
            Directory.CreateDirectory(targetDirectory);
            File.Copy(source, Path.Combine(targetDirectory, "update_conf_core.sh"), overwrite: true);
        }
    }

    /// <summary>
    /// Reads the json.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static T ReadJson<T>(string path)
    {
        var typeInfo = GetTypeInfo<T>();
        var text = File.ReadAllText(path);
        return JsonSerializer.Deserialize(text, typeInfo)
               ?? throw new InvalidDataException($"Unable to deserialize '{path}'.");
    }

    /// <summary>
    /// Writes the json.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="value">The value.</param>
    private static void WriteJson<T>(string path, T value)
    {
        var typeInfo = GetTypeInfo<T>();
        var json = JsonSerializer.Serialize(value, typeInfo);
        WriteText(path, json);
    }

    /// <summary>
    /// Gets the type info.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static JsonTypeInfo<T> GetTypeInfo<T>()
    {
        return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
               ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
    }

    /// <summary>
    /// Writes the text.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="content">The content.</param>
    private static void WriteText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, content, new System.Text.UTF8Encoding(false));
        File.Move(temporaryPath, path, overwrite: true);
    }
}
