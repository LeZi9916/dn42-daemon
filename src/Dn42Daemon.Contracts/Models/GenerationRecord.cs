namespace Dn42Daemon.Contracts.Models
{
    /// <summary>
    /// Metadata and descriptors stored for one generation.
    /// </summary>
    public sealed class GenerationRecord
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the monotonically increasing generation number.
        /// </summary>
        public long Generation { get; init; }

        /// <summary>
        /// Gets or initializes the unique identifier of the generation.
        /// </summary>
        public required string GenerationId { get; init; }

        /// <summary>
        /// Gets or initializes the time when the generation was created.
        /// </summary>
        public DateTimeOffset CreatedAt { get; init; }

        /// <summary>
        /// Gets or initializes the actor that created the generation.
        /// </summary>
        public required string Actor { get; init; }

        /// <summary>
        /// Gets or initializes the SHA-256 hash of the generated BIRD configuration.
        /// </summary>
        public required string BirdConfHash { get; init; }

        /// <summary>
        /// Gets or initializes the BIRD blocks.
        /// </summary>
        public List<BirdBlockDescriptor> Blocks { get; init; } = [];

        /// <summary>
        /// Gets or initializes the BIRD assets.
        /// </summary>
        public List<BirdAssetDescriptor> Assets { get; init; } = [];

        /// <summary>
        /// Gets or initializes the identifiers of global blocks that are disabled.
        /// </summary>
        public List<string> DisabledGlobalBlockIds { get; init; } = [];

        /// <summary>
        /// Gets or initializes the desired network resources.
        /// </summary>
        public DesiredResources Resources { get; init; } = new();
    }
}
