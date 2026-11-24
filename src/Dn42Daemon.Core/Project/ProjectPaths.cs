using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Project
{
    public static class ProjectPaths
    {
        public const string ProjectFile = "dn42-project.json";

        public const string SharedBirdDirectory = "shared/bird";

        public const string NodesDirectory = "nodes";

        public const string BirdDocumentFile = "blocks.json";

        public const string NodeFile = "node.json";

        public const string BlockContentDirectory = "blocks";

        public const string AssetContentDirectory = "assets";

        public static string GetSharedBirdPath(string projectRoot)
        {
            return Path.Combine(projectRoot, SharedBirdDirectory);
        }

        public static string GetNodePath(string projectRoot, string nodeName)
        {
            if (!PathRules.IsValidNodeName(nodeName))
            {
                throw new ArgumentException($"Invalid node name '{nodeName}'.", nameof(nodeName));
            }

            return Path.Combine(projectRoot, NodesDirectory, nodeName);
        }

        public static string GetNodeBirdPath(string projectRoot, string nodeName)
        {
            return Path.Combine(GetNodePath(projectRoot, nodeName), "bird");
        }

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
