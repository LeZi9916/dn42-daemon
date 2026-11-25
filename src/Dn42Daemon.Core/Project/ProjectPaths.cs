using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Project
{
    /// <summary>
    /// Provides helper methods for project paths.
    /// </summary>
    public static class ProjectPaths
    {
        /// <summary>
        /// Defines the project file constant.
        /// </summary>
        public const string ProjectFile = "dn42-project.json";

        /// <summary>
        /// Defines the shared bird directory constant.
        /// </summary>
        public const string SharedBirdDirectory = "shared/bird";

        /// <summary>
        /// Defines the nodes directory constant.
        /// </summary>
        public const string NodesDirectory = "nodes";

        /// <summary>
        /// Defines the bird document file constant.
        /// </summary>
        public const string BirdDocumentFile = "blocks.json";

        /// <summary>
        /// Defines the node file constant.
        /// </summary>
        public const string NodeFile = "node.json";

        /// <summary>
        /// Defines the block content directory constant.
        /// </summary>
        public const string BlockContentDirectory = "blocks";

        /// <summary>
        /// Defines the asset content directory constant.
        /// </summary>
        public const string AssetContentDirectory = "assets";

        /// <summary>
        /// Gets the shared bird path.
        /// </summary>
        /// <param name="projectRoot">The project root.</param>
        /// <returns>The resulting string.</returns>
        public static string GetSharedBirdPath(string projectRoot)
        {
            return Path.Combine(projectRoot, SharedBirdDirectory);
        }

        /// <summary>
        /// Gets the node path.
        /// </summary>
        /// <param name="projectRoot">The project root.</param>
        /// <param name="nodeName">The node name.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static string GetNodePath(string projectRoot, string nodeName)
        {
            if (!PathRules.IsValidNodeName(nodeName))
            {
                throw new ArgumentException($"Invalid node name '{nodeName}'.", nameof(nodeName));
            }

            return Path.Combine(projectRoot, NodesDirectory, nodeName);
        }

        /// <summary>
        /// Gets the node bird path.
        /// </summary>
        /// <param name="projectRoot">The project root.</param>
        /// <param name="nodeName">The node name.</param>
        /// <returns>The resulting string.</returns>
        public static string GetNodeBirdPath(string projectRoot, string nodeName)
        {
            return Path.Combine(GetNodePath(projectRoot, nodeName), "bird");
        }

        /// <summary>
        /// Gets the block content path.
        /// </summary>
        /// <param name="projectRoot">The project root.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="nodeName">The node name.</param>
        /// <param name="blockId">The block id.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static string GetBlockContentPath(
            string projectRoot,
            BirdBlockScope scope,
            string? nodeName,
            string blockId)
        {
            if (!PathRules.IsValidBlockId(blockId))
            {
                throw new ArgumentException($"Invalid block id '{blockId}'.", nameof(blockId));
            }

            var root = scope switch
            {
                BirdBlockScope.Global => GetSharedBirdPath(projectRoot),
                BirdBlockScope.Node when nodeName is not null => GetNodeBirdPath(projectRoot, nodeName),
                _ => throw new ArgumentException("Node blocks require a node name.", nameof(nodeName))
            };

            return Path.Combine(root, BlockContentDirectory, blockId + ".conf");
        }

        /// <summary>
        /// Gets the asset content path.
        /// </summary>
        /// <param name="projectRoot">The project root.</param>
        /// <param name="assetId">The asset id.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static string GetAssetContentPath(string projectRoot, string assetId)
        {
            if (!PathRules.IsValidBlockId(assetId))
            {
                throw new ArgumentException($"Invalid asset id '{assetId}'.", nameof(assetId));
            }

            return Path.Combine(GetSharedBirdPath(projectRoot), AssetContentDirectory, assetId);
        }
    }
}
