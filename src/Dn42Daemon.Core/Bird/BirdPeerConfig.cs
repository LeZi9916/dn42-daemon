using System;
using System.Collections.Generic;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Structured view of one Bird BGP instance. The block content remains the source
    /// of truth; this model is used by the Peer manager parser/writer.
    /// </summary>
    public sealed class BirdPeerDefinition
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
        /// Gets or initializes the remote as.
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
    }

    /// <summary>
    /// Represents the Bird peer channel.
    /// </summary>
    public sealed class BirdPeerChannel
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
}
