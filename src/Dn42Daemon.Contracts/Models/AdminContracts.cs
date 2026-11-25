using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Contracts.Models
{

    /// <summary>
    /// Result of a manual reconcile triggered from the desktop client. Mirrors
    /// <see cref="StateSnapshot"/> after the reconcile pass so the UI can refresh in one round trip.
    /// </summary>
    public sealed class ReconcileResponse
    {
        public bool Changed { get; init; }

        public StateSnapshot? State { get; init; }

        public DateTimeOffset ReconciledAt { get; init; }
    }

    /// <summary>
    /// One stored generation. Deliberately only carries metadata: block and asset contents stay on
    /// the node and are fetched through <c>/v1/files</c> when the operator wants to inspect them.
    /// </summary>
    public sealed class GenerationSummary
    {
        public long Generation { get; init; }

        public required string GenerationId { get; init; }

        public DateTimeOffset CreatedAt { get; init; }

        public required string Actor { get; init; }

        public required string BirdConfHash { get; init; }

        public int BlockCount { get; init; }

        public int AssetCount { get; init; }
    }

    public sealed class GenerationsRequest
    {
        public int Limit { get; init; } = 50;
    }

    public sealed class GenerationsResponse
    {
        public List<GenerationSummary> Generations { get; init; } = [];
    }

    /// <summary>
    /// Requests one generation snapshot. The response is the stored <see cref="GenerationRecord"/>,
    /// which carries block/asset descriptors; contents are fetched separately through <c>/v1/files</c>.
    /// </summary>
    public sealed class GenerationRequest
    {
        public long Generation { get; init; }
    }

    public static class DiagnosticStatus
    {
        public const string Ok = "ok";

        public const string Warning = "warning";

        public const string Error = "error";
    }

    /// <summary>
    /// One diagnostics row. <see cref="Remedy"/> is an operator hint, never a command to run blindly.
    /// </summary>
    public sealed class DiagnosticCheck
    {
        public required string Id { get; init; }

        public required string Label { get; init; }

        /// <summary>One of <see cref="DiagnosticStatus"/>.</summary>
        public required string Status { get; init; }

        public string Detail { get; init; } = string.Empty;

        public string Remedy { get; init; } = string.Empty;
    }

    public sealed class DiagnosticsResponse
    {
        public List<DiagnosticCheck> Checks { get; init; } = [];

        public required string DaemonVersion { get; init; }

        public DateTimeOffset GeneratedAt { get; init; }
    }

    /// <summary>
    /// Read-only projection of the daemon configuration. Secret material, bearer tokens and key
    /// contents are never projected; only file paths, toggles and numeric limits.
    /// </summary>
    public sealed class DaemonConfigView
    {
        public int SchemaVersion { get; init; }

        public required string NodeName { get; init; }

        public List<string> Listen { get; init; } = [];

        public List<string> AllowedCidrs { get; init; } = [];

        public string StorageRoot { get; init; } = string.Empty;

        public string RuntimeDirectory { get; init; } = string.Empty;

        public int KeepGenerations { get; init; }

        public long MaxTotalBytes { get; init; }

        public bool BirdEnabled { get; init; }

        public string BirdBinary { get; init; } = string.Empty;

        public string BirdCtl { get; init; } = string.Empty;

        public string BirdRoot { get; init; } = string.Empty;

        public string BirdConfigFile { get; init; } = string.Empty;

        public int BirdReloadTimeoutSeconds { get; init; }

        public int BirdValidationTimeoutSeconds { get; init; }

        public string NetworkBackend { get; init; } = string.Empty;

        public int CommitConfirmSeconds { get; init; }

        public int ReconcileSeconds { get; init; }

        public string InterfacesFile { get; init; } = string.Empty;

        public string InterfacesDirectory { get; init; } = string.Empty;

        public int SessionIdleMinutes { get; init; }

        public int SessionMaxHours { get; init; }

        public int ClockSkewSeconds { get; init; }

        public long MaxBodyBytes { get; init; }

        public string TrustedRoot { get; init; } = string.Empty;

        public string GpgBinary { get; init; } = string.Empty;

        public string SshKeygenBinary { get; init; } = string.Empty;

        public string IpBinary { get; init; } = string.Empty;

        public string WgBinary { get; init; } = string.Empty;

        public string LoggingLevel { get; init; } = string.Empty;

        public bool AuditAnchorEnabled { get; init; }

        public string? AuditAnchorEndpoint { get; init; }

        public int AuditAnchorIntervalSeconds { get; init; }
    }

    public sealed class DaemonConfigRequest
    {
    }

    public sealed class TrustListResponse
    {
        public List<TrustEntry> Entries { get; init; } = [];

        public required string Version { get; init; }
    }

    /// <summary>
    /// Adds a trust entry. <see cref="Method"/> is <c>pgp</c> or <c>ssh</c>; PGP entries require an
    /// armored public key (the daemon imports it to derive the fingerprint), SSH entries require a
    /// principal plus an authorized-key line.
    /// </summary>
    public sealed class TrustAddRequest
    {
        public required string Method { get; init; }

        public required string Name { get; init; }

        public required string Role { get; init; }

        public string? PublicKeyArmored { get; init; }

        public string? SshPublicKey { get; init; }

        public string? Principal { get; init; }

        public string? Fingerprint { get; init; }
    }

    public sealed class TrustRemoveRequest
    {
        public required string Identity { get; init; }

        public required string Method { get; init; }
    }

    public sealed class TrustMutationResponse
    {
        public bool Success { get; init; }

        public string? Version { get; init; }

        public TrustEntry? Entry { get; init; }

        public string? Failure { get; init; }
    }
}
