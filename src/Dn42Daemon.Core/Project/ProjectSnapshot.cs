using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Project;

/// <summary>
/// Represents the Project snapshot.
/// </summary>
public sealed class ProjectSnapshot
{
    /// <summary>Gets the source directory of a snapshot loaded from disk.</summary>
    public string? RootPath { get; init; }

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

    /// <summary>Gets the shared and node-specific templates used for peer authoring.</summary>
    public List<PeerTemplateDefinition> PeerTemplates { get; init; } = [];
}
