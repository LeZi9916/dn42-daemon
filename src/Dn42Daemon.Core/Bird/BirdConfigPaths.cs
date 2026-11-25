using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Provides helper methods for bird config paths.
    /// </summary>
    public static class BirdConfigPaths
    {
        /// <summary>
        /// Defines the blocks directory constant.
        /// </summary>
        public const string BlocksDirectory = "blocks";

        /// <summary>
        /// Defines the assets directory constant.
        /// </summary>
        public const string AssetsDirectory = "assets";

        /// <summary>
        /// Gets the block relative path.
        /// </summary>
        /// <param name="scope">The scope.</param>
        /// <param name="nodeName">The node name.</param>
        /// <param name="blockId">The block id.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Gets the asset relative path.
        /// </summary>
        /// <param name="assetPath">The asset path.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static string GetAssetRelativePath(string assetPath)
        {
            if (!PathRules.IsValidAssetPath(assetPath))
            {
                throw new ArgumentException($"Invalid Bird asset path '{assetPath}'.", nameof(assetPath));
            }

            return assetPath;
        }

        /// <summary>
        /// Gets the bird conf relative path.
        /// </summary>
        /// <param name="configFile">The config file.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static string GetBirdConfRelativePath(string configFile)
        {
            if (!PathRules.TryNormalizeRelativePath(configFile, out var normalized) ||
                normalized.Contains('/', StringComparison.Ordinal))
            {
                throw new ArgumentException($"Invalid Bird config file name '{configFile}'.", nameof(configFile));
            }

            return normalized;
        }

        /// <summary>
        /// Performs the to absolute path operation.
        /// </summary>
        /// <param name="birdRoot">The bird root.</param>
        /// <param name="relativePath">The relative path.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Normalizes the node name.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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
