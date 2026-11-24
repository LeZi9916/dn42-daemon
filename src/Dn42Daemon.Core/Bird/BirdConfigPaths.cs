using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Bird
{
    public static class BirdConfigPaths
    {
        public const string BlocksDirectory = "blocks";

        public const string AssetsDirectory = "assets";

        public static string GetBlockRelativePath(BirdBlockScope scope, string nodeName, string blockId)
        {
            if (!PathRules.IsValidBlockId(blockId))
            {
                throw new ArgumentException($"Invalid Bird block id '{blockId}'.", nameof(blockId));
            }

            return scope switch
            {
                BirdBlockScope.Global => $"{BlocksDirectory}/global/{blockId}.conf",
                BirdBlockScope.Node => $"{BlocksDirectory}/nodes/{NormalizeNodeName(nodeName)}/{blockId}.conf",
                _ => throw new ArgumentOutOfRangeException(nameof(scope))
            };
        }

        public static string GetAssetRelativePath(string assetPath)
        {
            if (!PathRules.IsValidAssetPath(assetPath))
            {
                throw new ArgumentException($"Invalid Bird asset path '{assetPath}'.", nameof(assetPath));
            }

            return assetPath;
        }

        public static string GetBirdConfRelativePath(string configFile)
        {
            if (!PathRules.TryNormalizeRelativePath(configFile, out var normalized) ||
                normalized.Contains('/', StringComparison.Ordinal))
            {
                throw new ArgumentException($"Invalid Bird config file name '{configFile}'.", nameof(configFile));
            }

            return normalized;
        }

        public static string ToAbsolutePath(string birdRoot, string relativePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(birdRoot);
            ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

            if (!PathRules.TryNormalizeRelativePath(relativePath, out var normalized))
            {
                throw new ArgumentException($"Invalid relative path '{relativePath}'.", nameof(relativePath));
            }

            var root = Path.GetFullPath(birdRoot);
            var combined = Path.GetFullPath(Path.Combine(root, normalized.Replace('/', Path.DirectorySeparatorChar)));
            var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            if (!combined.StartsWith(rootWithSeparator, StringComparison.Ordinal) &&
                !string.Equals(combined, root, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Path '{relativePath}' escapes Bird root.", nameof(relativePath));
            }

            return combined;
        }

        public static string NormalizeNodeName(string nodeName)
        {
            if (!PathRules.IsValidNodeName(nodeName))
            {
                throw new ArgumentException($"Invalid node name '{nodeName}'.", nameof(nodeName));
            }

            return nodeName;
        }
    }
}
