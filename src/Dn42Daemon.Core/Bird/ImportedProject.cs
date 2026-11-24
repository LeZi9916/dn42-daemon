using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Bird
{
    public sealed class ImportedProject
    {
        public required ProjectDefinition Project { get; init; }

        public required BirdBlockSet GlobalBlocks { get; init; }

        public required Dictionary<string, BirdBlockSet> NodeBlocks { get; init; }

        public required Dictionary<string, NodeConfiguration> Nodes { get; init; }

        public List<BirdAssetDefinition> Assets { get; init; } = [];

        public List<string> Warnings { get; init; } = [];
    }
}
