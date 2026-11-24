namespace Dn42Daemon.Contracts.Models
{
    public sealed class GenerationRecord
    {
        public int SchemaVersion { get; init; } = 1;

        public long Generation { get; init; }

        public required string GenerationId { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public required string Actor { get; init; }

        public required string BirdConfHash { get; init; }

        public List<BirdBlockDescriptor> Blocks { get; init; } = [];

        public List<BirdAssetDescriptor> Assets { get; init; } = [];

        public List<string> DisabledGlobalBlockIds { get; init; } = [];

        public DesiredResources Resources { get; init; } = new();
    }
}
