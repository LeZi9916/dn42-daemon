using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;

namespace Dn42Daemon.Frontend.Services
{
    public interface IProjectService
    {
        ProjectSnapshot? Snapshot { get; }

        string? ProjectRoot { get; }

        bool IsLoaded { get; }

        bool IsDirty { get; }

        IReadOnlyList<string> ImportWarnings { get; }

        string StatusMessage { get; }

        event EventHandler? DirtyChanged;

        /// <summary>
        /// Raised after a node was added or updated in the in-memory snapshot.
        /// The project is not written to disk until <see cref="Save"/> is called.
        /// </summary>
        event EventHandler? NodesChanged;

        void Load(string projectRoot);

        IReadOnlyList<string> Import(string refsRoot, string projectRoot);

        /// <summary>
        /// Adds a node to the in-memory snapshot. When <paramref name="blocks"/> is null a
        /// <c>node.id</c> Defines block is generated from the node identity.
        /// </summary>
        NodeConfiguration AddNode(NodeConfiguration node, BirdBlockSet? blocks = null);

        /// <summary>
        /// Replaces the node configuration in the in-memory snapshot. Interfaces and tunnels are
        /// preserved and an existing <c>node.id</c> block is refreshed when the identity changed.
        /// </summary>
        void UpdateNode(NodeConfiguration node);

        /// <summary>
        /// Replaces the custom node variables and mirrors them into the identity's extra defines
        /// so the generated <c>node.id</c> block stays in sync. When <paramref name="identity"/> is
        /// supplied it replaces the node identity (the node variables page edits identity variables
        /// such as OWNIP or INTAS); the generated <c>node.id</c> block is refreshed accordingly.
        /// </summary>
        void UpdateNodeVariables(
            string nodeName,
            IReadOnlyDictionary<string, string> variables,
            NodeIdentity? identity = null);

        /// <summary>
        /// Replaces the node's desired interfaces and tunnels. Identity, connection settings and
        /// variables are preserved. Resources are validated before they enter the snapshot; the
        /// project is not written to disk until <see cref="Save"/> is called.
        /// </summary>
        void UpdateNodeResources(
            string nodeName,
            IReadOnlyList<InterfaceDesired> interfaces,
            IReadOnlyList<TunnelDesired> tunnels);

        /// <summary>
        /// Removes a node from the in-memory snapshot. The project must keep at least one node;
        /// the node directory is deleted when the project is saved.
        /// </summary>
        void DeleteNode(string nodeName);

        void Save();

        void MarkDirty();
    }
}
