namespace Dn42Daemon.Contracts.Models
{
    /// <summary>
    /// Definition of a project and the nodes it contains.
    /// </summary>
    public sealed class ProjectDefinition
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the project name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the names of the nodes in the project.
        /// </summary>
        public List<string> Nodes { get; init; } = [];

        /// <summary>
        /// Gets or initializes the directory holding shared BIRD configuration.
        /// </summary>
        public string SharedBirdDirectory { get; init; } = "shared/bird";

        /// <summary>
        /// Gets or initializes the directory holding per-node configuration.
        /// </summary>
        public string NodesDirectory { get; init; } = "nodes";
    }
}
