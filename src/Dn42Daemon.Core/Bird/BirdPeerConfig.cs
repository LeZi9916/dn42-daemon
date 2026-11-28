using System;
using System.Collections.Generic;

namespace Dn42Daemon.Core.Bird;

/// <summary>
/// Structured view of one Bird BGP instance. The block content remains the source
/// of truth; this model is used by the Peer manager parser/writer.
/// </summary>
public sealed record BirdPeerDefinition
{
    /// <summary>
    /// Gets or initializes the name.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the template.
    /// </summary>
    public string Template { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the remote address.
    /// </summary>
    public string RemoteAddress { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the remote AS number or expression, or the BIRD <c>internal</c> or <c>external</c> keyword.
    /// </summary>
    public string RemoteAs { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the local as.
    /// </summary>
    public string LocalAs { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the source address.
    /// </summary>
    public string SourceAddress { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the description.
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the passive.
    /// </summary>
    public bool Passive { get; init; }

    /// <summary>
    /// Gets or initializes the multihop.
    /// </summary>
    public bool Multihop { get; init; }

    /// <summary>
    /// Gets or initializes the multihop hops.
    /// </summary>
    public int? MultihopHops { get; init; }

    /// <summary>
    /// Gets or initializes the bfd.
    /// </summary>
    public bool Bfd { get; init; }

    /// <summary>
    /// Gets or initializes the hold time.
    /// </summary>
    public int? HoldTime { get; init; }

    /// <summary>
    /// Gets or initializes the keepalive time.
    /// </summary>
    public int? KeepaliveTime { get; init; }

    /// <summary>
    /// Gets or initializes the ipv4.
    /// </summary>
    public BirdPeerChannel Ipv4 { get; init; } = new();

    /// <summary>
    /// Gets or initializes the ipv6.
    /// </summary>
    public BirdPeerChannel Ipv6 { get; init; } = new();

    /// <summary>
    /// Gets or initializes the extra config.
    /// </summary>
    public string ExtraConfig { get; init; } = string.Empty;

    /// <summary>Gets the optional local endpoint IP from a local clause.</summary>
    public string LocalAddress { get; init; } = string.Empty;

    /// <summary>Gets the optional local BGP port expression.</summary>
    public string LocalPort { get; init; } = string.Empty;

    /// <summary>Gets the optional remote BGP port expression.</summary>
    public string RemotePort { get; init; } = string.Empty;

    /// <summary>Gets the peer type when specified alongside an explicit remote AS.</summary>
    public string NeighborType { get; init; } = string.Empty;

    /// <summary>Gets whether the neighbor clause specifies onlink.</summary>
    public bool NeighborOnlink { get; init; }

    /// <summary>Gets the non-literal hold time expression, when one was specified.</summary>
    public string HoldTimeExpression { get; init; } = string.Empty;

    /// <summary>Gets the non-literal keepalive time expression, when one was specified.</summary>
    public string KeepaliveTimeExpression { get; init; } = string.Empty;

    /// <summary>Gets the non-literal multihop expression, when one was specified.</summary>
    public string MultihopExpression { get; init; } = string.Empty;

    /// <summary>Gets the original configuration and field ranges for a parsed Peer.</summary>
    internal BirdPeerSource? Source { get; init; }

    /// <summary>Checks whether a neighbor uses a peer type in place of a remote AS.</summary>
    /// <param name="value">The trimmed AS value or neighbor keyword.</param>
    /// <returns>True for a BIRD peer type keyword.</returns>
    internal static bool IsNeighborType(string value)
    {
        return value is "internal" or "external";
    }
}

/// <summary>
/// Represents the Bird peer channel.
/// </summary>
public sealed record BirdPeerChannel
{
    /// <summary>
    /// Gets or initializes the enabled.
    /// </summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// Gets or initializes the table.
    /// </summary>
    public string Table { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the import.
    /// </summary>
    public string Import { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the export.
    /// </summary>
    public string Export { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the extra.
    /// </summary>
    public string Extra { get; init; } = string.Empty;

    /// <summary>Gets the source of a parsed channel with a braced body.</summary>
    internal BirdPeerSource? Source { get; init; }
}

/// <summary>
/// Represents the Bird peer parse result.
/// </summary>
public sealed class BirdPeerParseResult
{
    /// <summary>
    /// Gets or initializes the is supported.
    /// </summary>
    public bool IsSupported { get; init; }

    /// <summary>
    /// Gets or initializes the peer.
    /// </summary>
    public BirdPeerDefinition? Peer { get; init; }

    /// <summary>
    /// Gets or initializes the warnings.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>
/// Defines the bird peer validation severity values.
/// </summary>
public enum BirdPeerValidationSeverity
{
    /// <summary>
    /// Represents the error value.
    /// </summary>
    Error,
    /// <summary>
    /// Represents the warning value.
    /// </summary>
    Warning
}

/// <summary>
/// Represents the Bird peer validation issue.
/// </summary>
public sealed class BirdPeerValidationIssue
{
    /// <summary>
    /// Gets or initializes the severity.
    /// </summary>
    public BirdPeerValidationSeverity Severity { get; init; }

    /// <summary>
    /// Gets or initializes the field.
    /// </summary>
    public string Field { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the message.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Gets the is error.
    /// </summary>
    public bool IsError => Severity == BirdPeerValidationSeverity.Error;

    /// <summary>
    /// Gets the is warning.
    /// </summary>
    public bool IsWarning => Severity == BirdPeerValidationSeverity.Warning;
}

/// <summary>
/// Represents the Bird peer validation context.
/// </summary>
public sealed class BirdPeerValidationContext
{
    /// <summary>
    /// Gets or initializes the template names.
    /// </summary>
    public IReadOnlySet<string> TemplateNames { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or initializes the existing names.
    /// </summary>
    public IReadOnlySet<string> ExistingNames { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or initializes the existing remote addresses.
    /// </summary>
    public IReadOnlySet<string> ExistingRemoteAddresses { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or initializes the default local asn.
    /// </summary>
    public uint? DefaultLocalAsn { get; init; }

    /// <summary>
    /// Gets or initializes the default source address4.
    /// </summary>
    public string DefaultSourceAddress4 { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the default source address6.
    /// </summary>
    public string DefaultSourceAddress6 { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the string.
    /// </summary>
    public IReadOnlyDictionary<string, string> Variables { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
