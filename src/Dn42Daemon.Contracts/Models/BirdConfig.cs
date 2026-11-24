using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    [JsonConverter(typeof(JsonStringEnumConverter<BirdBlockKind>))]
    public enum BirdBlockKind
    {
        Defines,
        Tables,
        Functions,
        Filters,
        Template,
        Protocol,
        Peer,
        Raw
    }

    [JsonConverter(typeof(JsonStringEnumConverter<BirdBlockScope>))]
    public enum BirdBlockScope
    {
        Global,
        Node
    }

    public sealed class BirdBlockDefinition
    {
        public required string Id { get; init; }

        public required string Title { get; init; }

        public BirdBlockKind Kind { get; init; } = BirdBlockKind.Raw;

        public int Order { get; init; }

        public bool Enabled { get; init; } = true;

        public string? ReplacesGlobalBlockId { get; init; }

        [JsonIgnore]
        public string Content { get; init; } = string.Empty;
    }

    public sealed class BirdBlockSet
    {
        public int SchemaVersion { get; init; } = 1;

        public List<BirdBlockDefinition> Blocks { get; init; } = [];

        public List<string> DisabledGlobalBlockIds { get; init; } = [];
    }

    public sealed class BirdBlockDescriptor
    {
        public required string Id { get; init; }

        public BirdBlockScope Scope { get; init; }

        public BirdBlockKind Kind { get; init; }

        public int Order { get; init; }

        public bool Enabled { get; init; } = true;

        public string? ReplacesGlobalBlockId { get; init; }

        public required string Sha256 { get; init; }

        public long Size { get; init; }
    }

    public sealed class BirdAssetDefinition
    {
        public required string Id { get; init; }

        public required string Path { get; init; }

        [JsonIgnore]
        public string Content { get; init; } = string.Empty;
    }

    public sealed class BirdAssetDescriptor
    {
        public required string Id { get; init; }

        public required string Path { get; init; }

        public required string Sha256 { get; init; }

        public long Size { get; init; }
    }

    public sealed class BirdProjectDocument
    {
        public int SchemaVersion { get; init; } = 1;

        public List<BirdBlockDefinition> Blocks { get; init; } = [];

        public List<BirdAssetDefinition> Assets { get; init; } = [];

        public List<string> DisabledGlobalBlockIds { get; init; } = [];
    }

    public sealed class BirdDesiredState
    {
        public List<BirdBlockDescriptor> Blocks { get; init; } = [];

        public List<string> DisabledGlobalBlockIds { get; init; } = [];

        public List<BirdAssetDescriptor> Assets { get; init; } = [];
    }
}
