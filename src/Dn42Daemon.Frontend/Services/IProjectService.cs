using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Defines the contract for project Service operations.
/// </summary>
public interface IProjectService
{
    /// <summary>
    /// Gets or sets the snapshot.
    /// </summary>
    ProjectSnapshot? Snapshot { get; }

    /// <summary>
    /// Gets or sets the project Root.
    /// </summary>
    string? ProjectRoot { get; }

    /// <summary>
    /// Gets a value indicating whether loaded is active.
    /// </summary>
    bool IsLoaded { get; }

    /// <summary>
    /// Gets a value indicating whether dirty is active.
    /// </summary>
    bool IsDirty { get; }

    /// <summary>
    /// Gets or sets the import Warnings.
    /// </summary>
    IReadOnlyList<string> ImportWarnings { get; }

    /// <summary>
    /// Gets or sets the status Message.
    /// </summary>
    string StatusMessage { get; }

    /// <summary>
    /// Raised when dirty Changed occurs.
    /// </summary>
    event EventHandler? DirtyChanged;

    /// <summary>
    /// Raised after a node was added or updated in the in-memory snapshot.
    /// The project is not written to disk until <see cref="Save"/> is called.
    /// </summary>
    event EventHandler? NodesChanged;

    /// <summary>
    /// Loads the the value.
    /// </summary>
    /// <param name="projectRoot">The project Root.</param>
    void Load(string projectRoot);

    /// <summary>
    /// Performs import.
    /// </summary>
    /// <param name="refsRoot">The refs Root.</param>
    /// <param name="projectRoot">The project Root.</param>
    /// <returns>The collection of i Read Only List&lt;string&gt;.</returns>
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
    /// <param name="node">The proposed node configuration.</param>
    /// <param name="beforeApply">Optional durable step run after preparation and before applying an editor draft.</param>
    void UpdateNode(NodeConfiguration node, Action? beforeApply = null);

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

    /// <summary>Replaces the node-scoped configuration with a verified deployment in memory.</summary>
    /// <param name="nodeName">The project node that was synchronized.</param>
    /// <param name="resources">The daemon's applied interfaces and tunnels.</param>
    /// <param name="blocks">The synchronized node-specific BIRD blocks and overrides.</param>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentException">The resources are invalid.</exception>
    /// <exception cref="InvalidOperationException">The node does not exist in the loaded project.</exception>
    void SynchronizeNodeConfiguration(string nodeName, DesiredResources resources, BirdBlockSet blocks);

    /// <summary>
    /// Removes a node from the in-memory snapshot. The project must keep at least one node;
    /// the node directory is deleted when the project is saved.
    /// </summary>
    void DeleteNode(string nodeName);

    /// <summary>
    /// Saves the the value.
    /// </summary>
    void Save();

    /// <summary>
    /// Performs mark Dirty.
    /// </summary>
    void MarkDirty();
}
