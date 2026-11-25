using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    /// <summary>
    /// Categories of BIRD configuration blocks.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<BirdBlockKind>))]
    public enum BirdBlockKind
    {
        /// <summary>Global define directives.</summary>
        Defines,
        /// <summary>Route table declarations.</summary>
        Tables,
        /// <summary>Function definitions.</summary>
        Functions,
        /// <summary>Filter definitions.</summary>
        Filters,
        /// <summary>Protocol templates.</summary>
        Template,
        /// <summary>Generic protocol blocks.</summary>
        Protocol,
        /// <summary>BGP peer blocks.</summary>
        Peer,
        /// <summary>Raw Bird configuration text.</summary>
        Raw
    }

    /// <summary>
    /// Scope in which a BIRD configuration block applies.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<BirdBlockScope>))]
    public enum BirdBlockScope
    {
        /// <summary>The block applies to every node.</summary>
        Global,
        /// <summary>The block applies to a single node.</summary>
        Node
    }

    /// <summary>
    /// A BIRD configuration block stored in a project.
    /// </summary>
    public sealed class BirdBlockDefinition
    {
        /// <summary>
        /// Gets or initializes the unique identifier of the block.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the human-readable title of the block.
        /// </summary>
        public required string Title { get; init; }

        /// <summary>
        /// Gets or initializes the category of the block.
        /// </summary>
        public BirdBlockKind Kind { get; init; } = BirdBlockKind.Raw;

        /// <summary>
        /// Gets or initializes the ordering key used when merging blocks.
        /// </summary>
        public int Order { get; init; }

        /// <summary>
        /// Gets or initializes whether the block is enabled.
        /// </summary>
        public bool Enabled { get; init; } = true;

        /// <summary>
        /// Gets or initializes the identifier of the global block replaced by this block, if any.
        /// </summary>
        public string? ReplacesGlobalBlockId { get; init; }

        /// <summary>
        /// Gets or initializes the raw BIRD configuration text of the block.
        /// </summary>
        [JsonIgnore]
        public string Content { get; init; } = string.Empty;
    }

    /// <summary>
    /// Set of BIRD configuration blocks with schema metadata.
    /// </summary>
    public sealed class BirdBlockSet
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the BIRD blocks.
        /// </summary>
        public List<BirdBlockDefinition> Blocks { get; init; } = [];

        /// <summary>
        /// Gets or initializes the identifiers of global blocks that are disabled.
        /// </summary>
        public List<string> DisabledGlobalBlockIds { get; init; } = [];
    }

    /// <summary>
    /// Content-addressed descriptor for a BIRD block.
    /// </summary>
    public sealed class BirdBlockDescriptor
    {
        /// <summary>
        /// Gets or initializes the unique identifier.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the optional scope.
        /// </summary>
        public BirdBlockScope Scope { get; init; }

        /// <summary>
        /// Gets or initializes the category or kind of this item.
        /// </summary>
        public BirdBlockKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the ordering key used when combining items.
        /// </summary>
        public int Order { get; init; }

        /// <summary>
        /// Gets or initializes whether the item is enabled.
        /// </summary>
        public bool Enabled { get; init; } = true;

        /// <summary>
        /// Gets or initializes the identifier of the global block replaced by this item, if any.
        /// </summary>
        public string? ReplacesGlobalBlockId { get; init; }

        /// <summary>
        /// Gets or initializes the SHA-256 hash of the block content.
        /// </summary>
        public required string Sha256 { get; init; }

        /// <summary>
        /// Gets or initializes the size of the block content in bytes.
        /// </summary>
        public long Size { get; init; }
    }

    /// <summary>
    /// A BIRD asset file stored in a project.
    /// </summary>
    public sealed class BirdAssetDefinition
    {
        /// <summary>
        /// Gets or initializes the unique identifier of the asset.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the relative path of the asset.
        /// </summary>
        public required string Path { get; init; }

        /// <summary>
        /// Gets or initializes the content of the asset.
        /// </summary>
        [JsonIgnore]
        public string Content { get; init; } = string.Empty;
    }

    /// <summary>
    /// Content-addressed descriptor for a BIRD asset.
    /// </summary>
    public sealed class BirdAssetDescriptor
    {
        /// <summary>
        /// Gets or initializes the unique identifier of the asset.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the relative path of the asset.
        /// </summary>
        public required string Path { get; init; }

        /// <summary>
        /// Gets or initializes the SHA-256 hash of the asset content.
        /// </summary>
        public required string Sha256 { get; init; }

        /// <summary>
        /// Gets or initializes the size of the asset content in bytes.
        /// </summary>
        public long Size { get; init; }
    }

    /// <summary>
    /// Project document containing all BIRD blocks and assets.
    /// </summary>
    public sealed class BirdProjectDocument
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the BIRD blocks.
        /// </summary>
        public List<BirdBlockDefinition> Blocks { get; init; } = [];

        /// <summary>
        /// Gets or initializes the BIRD assets.
        /// </summary>
        public List<BirdAssetDefinition> Assets { get; init; } = [];

        /// <summary>
        /// Gets or initializes the identifiers of global blocks that are disabled.
        /// </summary>
        public List<string> DisabledGlobalBlockIds { get; init; } = [];
    }

    /// <summary>
    /// Desired BIRD configuration state for a node.
    /// </summary>
    public sealed class BirdDesiredState
    {
        /// <summary>
        /// Gets or initializes the BIRD blocks.
        /// </summary>
        public List<BirdBlockDescriptor> Blocks { get; init; } = [];

        /// <summary>
        /// Gets or initializes the identifiers of global blocks that are disabled.
        /// </summary>
        public List<string> DisabledGlobalBlockIds { get; init; } = [];

        /// <summary>
        /// Gets or initializes the BIRD assets.
        /// </summary>
        public List<BirdAssetDescriptor> Assets { get; init; } = [];
    }
}
