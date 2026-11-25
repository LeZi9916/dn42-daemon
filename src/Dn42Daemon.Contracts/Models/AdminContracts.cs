using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Contracts.Models
{

    /// <summary>
    /// Result of a manual reconcile triggered from the desktop client. Mirrors
    /// <see cref="StateSnapshot"/> after the reconcile pass so the UI can refresh in one round trip.
    /// </summary>
    public sealed class ReconcileResponse
    {
        /// <summary>
        /// Gets or initializes whether the reconcile pass changed node state.
        /// </summary>
        public bool Changed { get; init; }

        /// <summary>
        /// Gets or initializes the state snapshot after reconciliation, when available.
        /// </summary>
        public StateSnapshot? State { get; init; }

        /// <summary>
        /// Gets or initializes the time when reconciliation completed.
        /// </summary>
        public DateTimeOffset ReconciledAt { get; init; }
    }

    /// <summary>
    /// One stored generation. Deliberately only carries metadata: block and asset contents stay on
    /// the node and are fetched through <c>/v1/files</c> when the operator wants to inspect them.
    /// </summary>
    public sealed class GenerationSummary
    {
        /// <summary>
        /// Gets or initializes the monotonically increasing generation number.
        /// </summary>
        public long Generation { get; init; }

        /// <summary>
        /// Gets or initializes the unique identifier of the generation.
        /// </summary>
        public required string GenerationId { get; init; }

        /// <summary>
        /// Gets or initializes the time when the generation was created.
        /// </summary>
        public DateTimeOffset CreatedAt { get; init; }

        /// <summary>
        /// Gets or initializes the actor that created the generation.
        /// </summary>
        public required string Actor { get; init; }

        /// <summary>
        /// Gets or initializes the SHA-256 hash of the generated BIRD configuration.
        /// </summary>
        public required string BirdConfHash { get; init; }

        /// <summary>
        /// Gets or initializes the number of BIRD blocks in the generation.
        /// </summary>
        public int BlockCount { get; init; }

        /// <summary>
        /// Gets or initializes the number of BIRD assets in the generation.
        /// </summary>
        public int AssetCount { get; init; }
    }

    /// <summary>
    /// Request for a page of stored generation summaries.
    /// </summary>
    public sealed class GenerationsRequest
    {
        /// <summary>
        /// Gets or initializes the maximum number of generations to return.
        /// </summary>
        public int Limit { get; init; } = 50;
    }

    /// <summary>
    /// Response containing a page of generation summaries.
    /// </summary>
    public sealed class GenerationsResponse
    {
        /// <summary>
        /// Gets or initializes the generation summaries.
        /// </summary>
        public List<GenerationSummary> Generations { get; init; } = [];
    }

    /// <summary>
    /// Requests one generation snapshot. The response is the stored <see cref="GenerationRecord"/>,
    /// which carries block/asset descriptors; contents are fetched separately through <c>/v1/files</c>.
    /// </summary>
    public sealed class GenerationRequest
    {
        /// <summary>
        /// Gets or initializes the generation number to retrieve.
        /// </summary>
        public long Generation { get; init; }
    }

    /// <summary>
    /// Defines the status strings used by diagnostic checks.
    /// </summary>
    public static class DiagnosticStatus
    {
        /// <summary>
        /// Status string indicating that the check passed.
        /// </summary>
        public const string Ok = "ok";

        /// <summary>
        /// Status string indicating a non-fatal issue.
        /// </summary>
        public const string Warning = "warning";

        /// <summary>
        /// Status string indicating a failed check.
        /// </summary>
        public const string Error = "error";
    }

    /// <summary>
    /// One diagnostics row. <see cref="Remedy"/> is an operator hint, never a command to run blindly.
    /// </summary>
    public sealed class DiagnosticCheck
    {
        /// <summary>
        /// Gets or initializes the stable identifier of the check.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the human-readable label of the check.
        /// </summary>
        public required string Label { get; init; }

        /// <summary>One of <see cref="DiagnosticStatus"/>.</summary>
        public required string Status { get; init; }

        /// <summary>
        /// Gets or initializes additional detail about the check result.
        /// </summary>
        public string Detail { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes an operator hint for resolving the issue.
        /// </summary>
        public string Remedy { get; init; } = string.Empty;
    }

    /// <summary>
    /// Response containing the result of all diagnostic checks.
    /// </summary>
    public sealed class DiagnosticsResponse
    {
        /// <summary>
        /// Gets or initializes the diagnostic checks.
        /// </summary>
        public List<DiagnosticCheck> Checks { get; init; } = [];

        /// <summary>
        /// Gets or initializes the version of the daemon producing the report.
        /// </summary>
        public required string DaemonVersion { get; init; }

        /// <summary>
        /// Gets or initializes the time when the report was generated.
        /// </summary>
        public DateTimeOffset GeneratedAt { get; init; }
    }

    /// <summary>
    /// Read-only projection of the daemon configuration. Secret material, bearer tokens and key
    /// contents are never projected; only file paths, toggles and numeric limits.
    /// </summary>
    public sealed class DaemonConfigView
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; }

        /// <summary>
        /// Gets or initializes the node name.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets or initializes the HTTP listen addresses.
        /// </summary>
        public List<string> Listen { get; init; } = [];

        /// <summary>
        /// Gets or initializes the CIDRs allowed to access the API.
        /// </summary>
        public List<string> AllowedCidrs { get; init; } = [];

        /// <summary>
        /// Gets or initializes the root directory for persistent state.
        /// </summary>
        public string StorageRoot { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the directory for runtime files.
        /// </summary>
        public string RuntimeDirectory { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the number of generations to retain.
        /// </summary>
        public int KeepGenerations { get; init; }

        /// <summary>
        /// Gets or initializes the maximum total size of stored blobs in bytes.
        /// </summary>
        public long MaxTotalBytes { get; init; }

        /// <summary>
        /// Gets or initializes whether BIRD integration is enabled.
        /// </summary>
        public bool BirdEnabled { get; init; }

        /// <summary>
        /// Gets or initializes the path to the BIRD executable.
        /// </summary>
        public string BirdBinary { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the path to the BIRD control executable.
        /// </summary>
        public string BirdCtl { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the root directory for BIRD configuration files.
        /// </summary>
        public string BirdRoot { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the name of the main BIRD configuration file.
        /// </summary>
        public string BirdConfigFile { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the BIRD reload timeout in seconds.
        /// </summary>
        public int BirdReloadTimeoutSeconds { get; init; }

        /// <summary>
        /// Gets or initializes the BIRD validation timeout in seconds.
        /// </summary>
        public int BirdValidationTimeoutSeconds { get; init; }

        /// <summary>
        /// Gets or initializes the network configuration backend.
        /// </summary>
        public string NetworkBackend { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the commit-confirm timeout in seconds.
        /// </summary>
        public int CommitConfirmSeconds { get; init; }

        /// <summary>
        /// Gets or initializes the interval between reconciliations in seconds.
        /// </summary>
        public int ReconcileSeconds { get; init; }

        /// <summary>
        /// Gets or initializes the path to the interfaces configuration file.
        /// </summary>
        public string InterfacesFile { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the directory holding interface configuration fragments.
        /// </summary>
        public string InterfacesDirectory { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the idle session timeout in minutes.
        /// </summary>
        public int SessionIdleMinutes { get; init; }

        /// <summary>
        /// Gets or initializes the maximum session lifetime in hours.
        /// </summary>
        public int SessionMaxHours { get; init; }

        /// <summary>
        /// Gets or initializes the tolerated clock skew in seconds.
        /// </summary>
        public int ClockSkewSeconds { get; init; }

        /// <summary>
        /// Gets or initializes the maximum HTTP request body size in bytes.
        /// </summary>
        public long MaxBodyBytes { get; init; }

        /// <summary>
        /// Gets or initializes the directory containing trusted keys.
        /// </summary>
        public string TrustedRoot { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the path to the gpg executable.
        /// </summary>
        public string GpgBinary { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the path to the ssh-keygen executable.
        /// </summary>
        public string SshKeygenBinary { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the path to the ip executable.
        /// </summary>
        public string IpBinary { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the path to the wg executable.
        /// </summary>
        public string WgBinary { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the configured logging level.
        /// </summary>
        public string LoggingLevel { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes whether audit anchoring is enabled.
        /// </summary>
        public bool AuditAnchorEnabled { get; init; }

        /// <summary>
        /// Gets or initializes the remote audit anchor endpoint, if configured.
        /// </summary>
        public string? AuditAnchorEndpoint { get; init; }

        /// <summary>
        /// Gets or initializes the interval between audit anchor submissions in seconds.
        /// </summary>
        public int AuditAnchorIntervalSeconds { get; init; }
    }

    /// <summary>
    /// Request for the read-only daemon configuration view.
    /// </summary>
    public sealed class DaemonConfigRequest
    {
    }

    /// <summary>
    /// Response containing all entries in the trust store.
    /// </summary>
    public sealed class TrustListResponse
    {
        /// <summary>
        /// Gets or initializes the trust entries.
        /// </summary>
        public List<TrustEntry> Entries { get; init; } = [];

        /// <summary>
        /// Gets or initializes the trust store version.
        /// </summary>
        public required string Version { get; init; }
    }

    /// <summary>
    /// Adds a trust entry. <see cref="Method"/> is <c>pgp</c> or <c>ssh</c>; PGP entries require an
    /// armored public key (the daemon imports it to derive the fingerprint), SSH entries require a
    /// principal plus an authorized-key line.
    /// </summary>
    public sealed class TrustAddRequest
    {
        /// <summary>
        /// Gets or initializes the authentication method.
        /// </summary>
        public required string Method { get; init; }

        /// <summary>
        /// Gets or initializes the display name of the trust entry.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the role granted to the trust entry.
        /// </summary>
        public required string Role { get; init; }

        /// <summary>
        /// Gets or initializes the armored PGP public key for PGP entries.
        /// </summary>
        public string? PublicKeyArmored { get; init; }

        /// <summary>
        /// Gets or initializes the SSH authorized-key line for SSH entries.
        /// </summary>
        public string? SshPublicKey { get; init; }

        /// <summary>
        /// Gets or initializes the SSH principal for SSH entries.
        /// </summary>
        public string? Principal { get; init; }

        /// <summary>
        /// Gets or initializes an optional pinned fingerprint.
        /// </summary>
        public string? Fingerprint { get; init; }
    }

    /// <summary>
    /// Request to remove an entry from the trust store.
    /// </summary>
    public sealed class TrustRemoveRequest
    {
        /// <summary>
        /// Gets or initializes the identity of the trust entry to remove.
        /// </summary>
        public required string Identity { get; init; }

        /// <summary>
        /// Gets or initializes the authentication method of the trust entry to remove.
        /// </summary>
        public required string Method { get; init; }
    }

    /// <summary>
    /// Response describing the result of a trust store mutation.
    /// </summary>
    public sealed class TrustMutationResponse
    {
        /// <summary>
        /// Gets or initializes whether the mutation succeeded.
        /// </summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets or initializes the resulting trust store version, if available.
        /// </summary>
        public string? Version { get; init; }

        /// <summary>
        /// Gets or initializes the affected trust entry, if available.
        /// </summary>
        public TrustEntry? Entry { get; init; }

        /// <summary>
        /// Gets or initializes a description of the failure, if any.
        /// </summary>
        public string? Failure { get; init; }
    }
}
