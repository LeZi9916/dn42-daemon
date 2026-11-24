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
        public string Name { get; init; } = string.Empty;

        public string Template { get; init; } = string.Empty;

        public string RemoteAddress { get; init; } = string.Empty;

        public string RemoteAs { get; init; } = string.Empty;

        public string LocalAs { get; init; } = string.Empty;

        public string SourceAddress { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public bool Passive { get; init; }

        public bool Multihop { get; init; }

        public int? MultihopHops { get; init; }

        public bool Bfd { get; init; }

        public int? HoldTime { get; init; }

        public int? KeepaliveTime { get; init; }

        public BirdPeerChannel Ipv4 { get; init; } = new();

        public BirdPeerChannel Ipv6 { get; init; } = new();

        public string ExtraConfig { get; init; } = string.Empty;
    }

    public sealed class BirdPeerChannel
    {
        public bool Enabled { get; init; }

        public string Table { get; init; } = string.Empty;

        public string Import { get; init; } = string.Empty;

        public string Export { get; init; } = string.Empty;

        public string Extra { get; init; } = string.Empty;
    }

    public sealed class BirdPeerParseResult
    {
        public bool IsSupported { get; init; }

        public BirdPeerDefinition? Peer { get; init; }

        public IReadOnlyList<string> Warnings { get; init; } = [];
    }

    public enum BirdPeerValidationSeverity
    {
        Error,
        Warning
    }

    public sealed class BirdPeerValidationIssue
    {
        public BirdPeerValidationSeverity Severity { get; init; }

        public string Field { get; init; } = string.Empty;

        public required string Message { get; init; }

        public bool IsError => Severity == BirdPeerValidationSeverity.Error;

        public bool IsWarning => Severity == BirdPeerValidationSeverity.Warning;
    }

    public sealed class BirdPeerValidationContext
    {
        public IReadOnlySet<string> TemplateNames { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        public IReadOnlySet<string> ExistingNames { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        public IReadOnlySet<string> ExistingRemoteAddresses { get; init; } = new HashSet<string>(StringComparer.Ordinal);

        public uint? DefaultLocalAsn { get; init; }

        public string DefaultSourceAddress4 { get; init; } = string.Empty;

        public string DefaultSourceAddress6 { get; init; } = string.Empty;

        public IReadOnlyDictionary<string, string> Variables { get; init; } =
            new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
