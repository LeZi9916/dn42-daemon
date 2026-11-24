namespace Dn42Daemon.Contracts.Models
{
    public sealed class ProjectDefinition
    {
        public int SchemaVersion { get; init; } = 1;

        public required string Name { get; init; }

        public List<string> Nodes { get; init; } = [];

        public string SharedBirdDirectory { get; init; } = "shared/bird";

        public string NodesDirectory { get; init; } = "nodes";
    }
}
