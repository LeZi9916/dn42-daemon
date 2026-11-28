namespace Dn42Daemon.Contracts.Models;

/// <summary>Defines a parameterized BGP peer in a desktop project.</summary>
public sealed record PeerTemplateDefinition
{
    /// <summary>Gets the stable identifier within the template's scope.</summary>
    public required string Id { get; init; }

    /// <summary>Gets the display name.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the owning node, or null for a shared template.</summary>
    public string? NodeName { get; init; }

    /// <summary>Gets the BGP declaration with placeholders.</summary>
    public required string Content { get; init; }

    /// <summary>Gets variables and their defaults. A null default requires an explicit value.</summary>
    public Dictionary<string, string?> Variables { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>Stores a peer's project-local association, values, and source edits.</summary>
public sealed record PeerTemplateBinding
{
    /// <summary>Gets the referenced template's stable identifier.</summary>
    public required string TemplateId { get; init; }

    /// <summary>Gets the scope used to resolve the reference.</summary>
    public BirdBlockScope TemplateScope { get; init; }

    /// <summary>Gets the explicitly overridden values.</summary>
    public Dictionary<string, string> Overrides { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Gets the template source from which the peer's source edits were made.</summary>
    public string? BaseContent { get; init; }

    /// <summary>Gets the edited source, or null when the peer inherits the full template body.</summary>
    public string? EditedContent { get; init; }
}

/// <summary>Stores the project authoring data in the shared Bird document.</summary>
public sealed class PeerTemplateCatalog
{
    /// <summary>Gets shared and node-specific templates.</summary>
    public List<PeerTemplateDefinition> Templates { get; init; } = [];

    /// <summary>Gets linked peers whose BIRD source is generated on demand.</summary>
    public List<StoredLinkedPeer> Peers { get; init; } = [];
}

/// <summary>Stores one node peer and its binding in the authoring catalog.</summary>
public sealed class StoredLinkedPeer
{
    /// <summary>Gets the owning node.</summary>
    public required string NodeName { get; init; }

    /// <summary>Gets the deployable block metadata.</summary>
    public required BirdBlockDefinition Block { get; init; }

    /// <summary>Gets the project-local binding.</summary>
    public required PeerTemplateBinding Binding { get; init; }
}
