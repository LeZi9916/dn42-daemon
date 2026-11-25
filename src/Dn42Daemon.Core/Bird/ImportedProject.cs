using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Imported project.
    /// </summary>
    public sealed class ImportedProject
    {
        /// <summary>
        /// Gets or initializes the project.
        /// </summary>
        public required ProjectDefinition Project { get; init; }

        /// <summary>
        /// Gets or initializes the global blocks.
        /// </summary>
        public required BirdBlockSet GlobalBlocks { get; init; }

        /// <summary>
        /// Gets or initializes the bird block set.
        /// </summary>
        public required Dictionary<string, BirdBlockSet> NodeBlocks { get; init; }

        /// <summary>
        /// Gets or initializes the node configuration.
        /// </summary>
        public required Dictionary<string, NodeConfiguration> Nodes { get; init; }

        /// <summary>
        /// Gets or initializes the assets.
        /// </summary>
        public List<BirdAssetDefinition> Assets { get; init; } = [];

        /// <summary>
        /// Gets or initializes the warnings.
        /// </summary>
        public List<string> Warnings { get; init; } = [];
    }
}
