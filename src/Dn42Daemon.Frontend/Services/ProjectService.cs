using Dn42Daemon.Contracts;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using System.Globalization;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Service that provides project operations.
    /// </summary>
    public sealed class ProjectService : IProjectService
    {
        /// <summary>
        /// Defines the identity Block Id constant.
        /// </summary>
        private const string IdentityBlockId = "node.id";

        /// <summary>
        /// Backing field that stores the deleted Node Names.
        /// </summary>
        private readonly HashSet<string> _deletedNodeNames = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets or sets the snapshot.
        /// </summary>
        public ProjectSnapshot? Snapshot { get; private set; }

        /// <summary>
        /// Gets or sets the project Root.
        /// </summary>
        public string? ProjectRoot { get; private set; }

        /// <summary>
        /// Gets a value indicating whether loaded is active.
        /// </summary>
        public bool IsLoaded => Snapshot is not null && ProjectRoot is not null;

        /// <summary>
        /// Gets a value indicating whether dirty is active.
        /// </summary>
        public bool IsDirty { get; private set; }

        /// <summary>
        /// Gets or sets the import Warnings.
        /// </summary>
        public IReadOnlyList<string> ImportWarnings { get; private set; } = [];

        /// <summary>
        /// Gets or sets the status Message.
        /// </summary>
        public string StatusMessage { get; private set; } = "尚未加载项目。";

        /// <summary>
        /// Raised when dirty Changed occurs.
        /// </summary>
        public event EventHandler? DirtyChanged;

        /// <summary>
        /// Raised when nodes Changed occurs.
        /// </summary>
        public event EventHandler? NodesChanged;

        /// <summary>
        /// Loads the the value.
        /// </summary>
        /// <param name="projectRoot">The project Root.</param>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        public void Load(string projectRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);
            var root = Path.GetFullPath(projectRoot);
            var snapshot = ProjectStore.Load(root);

            Snapshot = snapshot;
            ProjectRoot = root;
            ImportWarnings = [];
            _deletedNodeNames.Clear();
            IsDirty = false;
            StatusMessage = $"已加载项目 {snapshot.Project.Name}：{snapshot.Nodes.Count} 个节点，{snapshot.GlobalBlocks.Blocks.Count} 个全局块。";
        }

        /// <summary>
        /// Performs import.
        /// </summary>
        /// <param name="refsRoot">The refs Root.</param>
        /// <param name="projectRoot">The project Root.</param>
        /// <returns>The collection of i Read Only List&lt;string&gt;.</returns>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public IReadOnlyList<string> Import(string refsRoot, string projectRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(refsRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(projectRoot);

            var root = Path.GetFullPath(projectRoot);
            var refsFullPath = Path.GetFullPath(refsRoot);
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            var refsPrefix = refsFullPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (string.Equals(root, refsFullPath, comparison) || root.StartsWith(refsPrefix, comparison))
            {
                throw new InvalidOperationException("项目目录不能位于 refs 目录内，请选择其他目录。");
            }

            var imported = ProjectStore.Import(refsRoot, root);
            var snapshot = ProjectStore.Load(root);

            Snapshot = snapshot;
            ProjectRoot = root;
            ImportWarnings = [.. imported.Warnings];
            _deletedNodeNames.Clear();
            IsDirty = false;
            StatusMessage = $"已从 refs 导入 {snapshot.Nodes.Count} 个节点（{ImportWarnings.Count} 条警告）。";
            return ImportWarnings;
        }

        /// <summary>
        /// Adds the node.
        /// </summary>
        /// <param name="node">The node to process.</param>
        /// <param name="blocks">The optional blocks.</param>
        /// <returns>The node Configuration.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public NodeConfiguration AddNode(NodeConfiguration node, BirdBlockSet? blocks = null)
        {
            ArgumentNullException.ThrowIfNull(node);
            var snapshot = Snapshot ?? throw new InvalidOperationException("尚未加载项目，无法添加节点。");

            var name = node.Name;
            if (!PathRules.IsValidNodeName(name))
            {
                throw new ArgumentException(
                    "节点名称无效：需以小写字母或数字开头，仅含小写字母、数字、点、下划线或连字符，最长 32 个字符。",
                    nameof(node));
            }

            if (snapshot.Nodes.ContainsKey(name) ||
                snapshot.NodeBlocks.ContainsKey(name) ||
                snapshot.Project.Nodes.Contains(name, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"节点“{name}”已存在。");
            }

            var configuration = NormalizeConfiguration(node, existing: null);
            var blockSet = blocks is null
                ? CreateIdentityBlockSet(name, configuration.Identity)
                : NormalizeBlockSet(blocks);

            snapshot.Project.Nodes.Add(name);
            snapshot.Nodes[name] = configuration;
            snapshot.NodeBlocks[name] = blockSet;
            _deletedNodeNames.Remove(name);

            MarkDirty();
            StatusMessage = $"已添加节点 {name}（尚未保存到磁盘）。";
            NodesChanged?.Invoke(this, EventArgs.Empty);
            return configuration;
        }

        /// <summary>
        /// Updates the node.
        /// </summary>
        /// <param name="node">The node to process.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public void UpdateNode(NodeConfiguration node)
        {
            ArgumentNullException.ThrowIfNull(node);
            var snapshot = Snapshot ?? throw new InvalidOperationException("尚未加载项目，无法更新节点。");

            var name = node.Name;
            if (!PathRules.IsValidNodeName(name))
            {
                throw new ArgumentException(
                    "节点名称无效：需以小写字母或数字开头，仅含小写字母、数字、点、下划线或连字符，最长 32 个字符。",
                    nameof(node));
            }

            if (!snapshot.Nodes.TryGetValue(name, out var existing) ||
                !snapshot.Project.Nodes.Contains(name, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"节点“{name}”不存在，无法更新。");
            }

            var configuration = NormalizeConfiguration(node, existing);
            snapshot.Nodes[name] = configuration;

            if (!snapshot.NodeBlocks.TryGetValue(name, out var blockSet))
            {
                blockSet = new BirdBlockSet();
                snapshot.NodeBlocks[name] = blockSet;
            }

            SyncIdentityBlock(name, existing.Identity, configuration.Identity, blockSet);

            MarkDirty();
            StatusMessage = $"已更新节点 {name}（尚未保存到磁盘）。";
            NodesChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Updates the node Variables.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="variables">The variables.</param>
        /// <param name="identity">The optional identity.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public void UpdateNodeVariables(
            string nodeName,
            IReadOnlyDictionary<string, string> variables,
            NodeIdentity? identity = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(nodeName);
            ArgumentNullException.ThrowIfNull(variables);

            var snapshot = Snapshot ?? throw new InvalidOperationException("尚未加载项目，无法更新节点变量。");
            if (!snapshot.Nodes.TryGetValue(nodeName, out var existing))
            {
                throw new InvalidOperationException($"节点“{nodeName}”不存在，无法更新变量。");
            }

            var normalized = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in variables)
            {
                if (string.IsNullOrWhiteSpace(pair.Key))
                {
                    throw new ArgumentException("变量名不能为空。", nameof(variables));
                }

                if (BirdVariableRenderer.BuiltInVariableNames.Contains(pair.Key, StringComparer.Ordinal))
                {
                    throw new ArgumentException($"变量“{pair.Key}”与内置变量重名。", nameof(variables));
                }

                normalized[pair.Key] = pair.Value ?? string.Empty;
            }

            if (normalized.Count > 64)
            {
                throw new ArgumentException("自定义变量不能超过 64 项。", nameof(variables));
            }

            var validation = BirdVariableRenderer.Render(string.Empty, normalized);
            if (!validation.Success)
            {
                throw new ArgumentException(
                    string.Join(Environment.NewLine, validation.Issues.Select(static issue => issue.Message)),
                    nameof(variables));
            }

            var updated = new NodeConfiguration
            {
                SchemaVersion = SchemaVersions.Node,
                Name = existing.Name,
                Identity = identity is null
                    ? ToFormIdentity(existing.Identity, normalized)
                    : ToFormIdentity(identity, normalized),
                Connection = existing.Connection,
                Variables = normalized,
                Interfaces = new List<InterfaceDesired>(existing.Interfaces ?? []),
                Tunnels = new List<TunnelDesired>(existing.Tunnels ?? [])
            };

            UpdateNode(updated);
        }

        /// <summary>
        /// Updates the node Resources.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="interfaces">The interfaces.</param>
        /// <param name="tunnels">The tunnels.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public void UpdateNodeResources(
            string nodeName,
            IReadOnlyList<InterfaceDesired> interfaces,
            IReadOnlyList<TunnelDesired> tunnels)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(nodeName);
            ArgumentNullException.ThrowIfNull(interfaces);
            ArgumentNullException.ThrowIfNull(tunnels);

            var snapshot = Snapshot ?? throw new InvalidOperationException("尚未加载项目，无法更新网络资源。");
            var name = nodeName.Trim();
            if (!snapshot.Nodes.TryGetValue(name, out var existing) ||
                !snapshot.Project.Nodes.Contains(name, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"节点“{name}”不存在，无法更新网络资源。");
            }

            var problems = new List<string>();
            problems.AddRange(NetworkResourceValidator.ValidateInterfaces(interfaces));
            problems.AddRange(NetworkResourceValidator.ValidateTunnels(tunnels, interfaces));
            if (problems.Count > 0)
            {
                throw new ArgumentException(string.Join(Environment.NewLine, problems), nameof(interfaces));
            }

            var updated = new NodeConfiguration
            {
                SchemaVersion = existing.SchemaVersion,
                Name = existing.Name,
                Identity = existing.Identity,
                Connection = existing.Connection,
                Variables = new Dictionary<string, string>(existing.Variables ?? [], StringComparer.Ordinal),
                Interfaces = [.. interfaces],
                Tunnels = [.. tunnels]
            };

            snapshot.Nodes[name] = updated;
            MarkDirty();
            StatusMessage =
                $"已更新节点 {name} 的网络资源（接口 {updated.Interfaces.Count} · 隧道 {updated.Tunnels.Count}，尚未保存到磁盘）。";
            NodesChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Performs delete Node.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public void DeleteNode(string nodeName)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(nodeName);
            var snapshot = Snapshot ?? throw new InvalidOperationException("尚未加载项目，无法删除节点。");

            if (!snapshot.Nodes.ContainsKey(nodeName) ||
                !snapshot.Project.Nodes.Contains(nodeName, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"节点“{nodeName}”不存在，无法删除。");
            }

            if (snapshot.Project.Nodes.Count <= 1)
            {
                throw new InvalidOperationException("项目至少需要保留一个节点，不能删除最后一个节点。");
            }

            snapshot.Project.Nodes.RemoveAll(name => string.Equals(name, nodeName, StringComparison.Ordinal));
            snapshot.Nodes.Remove(nodeName);
            snapshot.NodeBlocks.Remove(nodeName);
            _deletedNodeNames.Add(nodeName);

            MarkDirty();
            StatusMessage = $"已删除节点 {nodeName}（保存项目后删除磁盘文件）。";
            NodesChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Saves the the value.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
        public void Save()
        {
            if (Snapshot is null || ProjectRoot is null)
            {
                throw new InvalidOperationException("尚未加载项目，无法保存。");
            }

            ProjectStore.Save(ProjectRoot, Snapshot, _deletedNodeNames);
            _deletedNodeNames.Clear();
            IsDirty = false;
            StatusMessage = $"项目已保存：{ProjectRoot}";
        }

        /// <summary>
        /// Performs mark Dirty.
        /// </summary>
        public void MarkDirty()
        {
            if (Snapshot is null || IsDirty)
            {
                return;
            }

            IsDirty = true;
            DirtyChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Performs normalize Configuration.
        /// </summary>
        /// <param name="node">The node to process.</param>
        /// <param name="existing">The optional existing.</param>
        /// <returns>The node Configuration.</returns>
        private static NodeConfiguration NormalizeConfiguration(NodeConfiguration node, NodeConfiguration? existing)
        {
            var identity = node.Identity ?? new NodeIdentity();
            var variables = node.Variables is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(node.Variables, StringComparer.Ordinal);
            return new NodeConfiguration
            {
                SchemaVersion = SchemaVersions.Node,
                Name = node.Name,
                Identity = ToFormIdentity(identity),
                Connection = node.Connection,
                Variables = variables,
                // The node editor never edits interfaces or tunnels; updates keep the existing lists.
                Interfaces = existing is null
                    ? new List<InterfaceDesired>(node.Interfaces ?? new List<InterfaceDesired>())
                    : new List<InterfaceDesired>(existing.Interfaces ?? new List<InterfaceDesired>()),
                Tunnels = existing is null
                    ? new List<TunnelDesired>(node.Tunnels ?? new List<TunnelDesired>())
                    : new List<TunnelDesired>(existing.Tunnels ?? new List<TunnelDesired>())
            };
        }

        /// <summary>
        /// Performs to Form Identity.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="extraDefines">The optional extra Defines.</param>
        /// <returns>The node Identity.</returns>
        private static NodeIdentity ToFormIdentity(
            NodeIdentity identity,
            IReadOnlyDictionary<string, string>? extraDefines = null)
        {
            var inet = identity.Inet;
            return new NodeIdentity
            {
                Source = IdentitySource.Form,
                OwnIpv4 = identity.OwnIpv4,
                OwnIpv6 = identity.OwnIpv6,
                InternalAsn = identity.InternalAsn,
                Inet = new InetIdentity
                {
                    Member = inet?.Member ?? false,
                    OwnIpv4 = inet?.OwnIpv4 ?? string.Empty,
                    OwnIpv6 = inet?.OwnIpv6 ?? string.Empty
                },
                NodeId = identity.NodeId,
                Region = identity.Region,
                Country = identity.Country,
                MinBandwidth = identity.MinBandwidth,
                RouteOriginLargeCommunity = identity.RouteOriginLargeCommunity,
                RouteRegionLargeCommunity = identity.RouteRegionLargeCommunity,
                NodeOwnIpLargeCommunity = identity.NodeOwnIpLargeCommunity,
                ExtraDefines = extraDefines is not null
                    ? new Dictionary<string, string>(extraDefines, StringComparer.Ordinal)
                    : identity.ExtraDefines is null
                        ? new Dictionary<string, string>(StringComparer.Ordinal)
                        : new Dictionary<string, string>(identity.ExtraDefines, StringComparer.Ordinal),
                RouterId = identity.RouterId
            };
        }

        /// <summary>
        /// Creates a identity Block Set.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="identity">The identity.</param>
        /// <returns>The resulting bird Block Set.</returns>
        private static BirdBlockSet CreateIdentityBlockSet(string nodeName, NodeIdentity identity)
        {
            return new BirdBlockSet
            {
                SchemaVersion = SchemaVersions.BirdBlocks,
                Blocks =
                [
                    new BirdBlockDefinition
                    {
                        Id = IdentityBlockId,
                        Title = nodeName + " identity",
                        Kind = BirdBlockKind.Defines,
                        Order = 0,
                        Enabled = true,
                        Content = IdConfWriter.Create(identity, nodeName)
                    }
                ]
            };
        }

        /// <summary>
        /// Performs normalize Block Set.
        /// </summary>
        /// <param name="blocks">The blocks.</param>
        /// <returns>The bird Block Set.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        private static BirdBlockSet NormalizeBlockSet(BirdBlockSet blocks)
        {
            var sourceBlocks = blocks.Blocks ?? new List<BirdBlockDefinition>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var normalized = new List<BirdBlockDefinition>(sourceBlocks.Count);
            foreach (var block in sourceBlocks)
            {
                ArgumentNullException.ThrowIfNull(block);
                if (!PathRules.IsValidBlockId(block.Id))
                {
                    throw new ArgumentException($"配置块 ID 无效：'{block.Id}'。", nameof(blocks));
                }

                if (!ids.Add(block.Id))
                {
                    throw new ArgumentException($"配置块 ID 重复：'{block.Id}'。", nameof(blocks));
                }

                normalized.Add(block);
            }

            return new BirdBlockSet
            {
                SchemaVersion = SchemaVersions.BirdBlocks,
                Blocks = normalized,
                DisabledGlobalBlockIds = blocks.DisabledGlobalBlockIds is null
                    ? new List<string>()
                    : new List<string>(blocks.DisabledGlobalBlockIds)
            };
        }

        /// <summary>
        /// Performs sync Identity Block.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="previous">The previous.</param>
        /// <param name="current">The current.</param>
        /// <param name="blockSet">The block Set.</param>
        private static void SyncIdentityBlock(
            string nodeName,
            NodeIdentity previous,
            NodeIdentity current,
            BirdBlockSet blockSet)
        {
            if (IdentityEquals(previous, current))
            {
                return;
            }

            var index = blockSet.Blocks.FindIndex(
                static block => string.Equals(block.Id, IdentityBlockId, StringComparison.Ordinal));
            if (index < 0)
            {
                blockSet.Blocks.Add(new BirdBlockDefinition
                {
                    Id = CreateUniqueBlockId(blockSet.Blocks, IdentityBlockId),
                    Title = nodeName + " identity",
                    Kind = BirdBlockKind.Defines,
                    Order = 0,
                    Enabled = true,
                    Content = IdConfWriter.Create(current, nodeName)
                });
                return;
            }

            var currentExtra = current.ExtraDefines ?? new Dictionary<string, string>(StringComparer.Ordinal);
            IReadOnlyCollection<string> removedExtra = previous.ExtraDefines is null
                ? Array.Empty<string>()
                : previous.ExtraDefines.Keys
                    .Where(name => !currentExtra.ContainsKey(name))
                    .ToArray();

            var block = blockSet.Blocks[index];
            blockSet.Blocks[index] = new BirdBlockDefinition
            {
                Id = block.Id,
                Title = block.Title,
                Kind = block.Kind,
                Order = block.Order,
                Enabled = block.Enabled,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                Content = IdConfWriter.Update(block.Content, current, nodeName, removedExtra)
            };
        }

        /// <summary>
        /// Creates a unique Block Id.
        /// </summary>
        /// <param name="blocks">The blocks.</param>
        /// <param name="preferred">The preferred.</param>
        /// <returns>The resulting string.</returns>
        private static string CreateUniqueBlockId(IReadOnlyList<BirdBlockDefinition> blocks, string preferred)
        {
            var ids = new HashSet<string>(blocks.Select(static block => block.Id), StringComparer.Ordinal);
            if (ids.Add(preferred))
            {
                return preferred;
            }

            for (var suffix = 2; ; suffix++)
            {
                var candidate = preferred + "." + suffix.ToString(CultureInfo.InvariantCulture);
                if (ids.Add(candidate))
                {
                    return candidate;
                }
            }
        }

        /// <summary>
        /// Performs identity Equals.
        /// </summary>
        /// <param name="left">The optional left.</param>
        /// <param name="right">The optional right.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private static bool IdentityEquals(NodeIdentity? left, NodeIdentity? right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left is null || right is null)
            {
                return false;
            }

            return string.Equals(left.OwnIpv4, right.OwnIpv4, StringComparison.Ordinal) &&
                   string.Equals(left.OwnIpv6, right.OwnIpv6, StringComparison.Ordinal) &&
                   left.InternalAsn == right.InternalAsn &&
                   InetEquals(left.Inet, right.Inet) &&
                   left.NodeId == right.NodeId &&
                   left.Region == right.Region &&
                   left.Country == right.Country &&
                   left.MinBandwidth == right.MinBandwidth &&
                   string.Equals(left.RouteOriginLargeCommunity, right.RouteOriginLargeCommunity, StringComparison.Ordinal) &&
                   string.Equals(left.RouteRegionLargeCommunity, right.RouteRegionLargeCommunity, StringComparison.Ordinal) &&
                   string.Equals(left.NodeOwnIpLargeCommunity, right.NodeOwnIpLargeCommunity, StringComparison.Ordinal) &&
                   string.Equals(left.RouterId, right.RouterId, StringComparison.Ordinal) &&
                   ExtraDefinesEqual(left.ExtraDefines, right.ExtraDefines);
        }

        /// <summary>
        /// Performs inet Equals.
        /// </summary>
        /// <param name="left">The optional left.</param>
        /// <param name="right">The optional right.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private static bool InetEquals(InetIdentity? left, InetIdentity? right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left is null || right is null)
            {
                return false;
            }

            return left.Member == right.Member &&
                   string.Equals(left.OwnIpv4, right.OwnIpv4, StringComparison.Ordinal) &&
                   string.Equals(left.OwnIpv6, right.OwnIpv6, StringComparison.Ordinal);
        }

        /// <summary>
        /// Performs extra Defines Equal.
        /// </summary>
        /// <param name="left">The optional left.</param>
        /// <param name="right">The optional right.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private static bool ExtraDefinesEqual(
            Dictionary<string, string>? left,
            Dictionary<string, string>? right)
        {
            var leftDefines = left ?? new Dictionary<string, string>(StringComparer.Ordinal);
            var rightDefines = right ?? new Dictionary<string, string>(StringComparer.Ordinal);
            if (leftDefines.Count != rightDefines.Count)
            {
                return false;
            }

            foreach (var pair in leftDefines)
            {
                if (!rightDefines.TryGetValue(pair.Key, out var value) ||
                    !string.Equals(pair.Value, value, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
