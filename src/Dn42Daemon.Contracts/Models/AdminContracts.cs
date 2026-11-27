namespace Dn42Daemon.Contracts.Models;


/// <summary>Requests an idempotent manual repair of the current generation.</summary>
public sealed class ReconcileRequest
{
    /// <summary>Gets the client-generated operation identifier.</summary>
    public required string OperationId { get; init; }
}

/// <summary>
/// Result of a manual reconcile triggered from the desktop client. Mirrors
/// <see cref="StateSnapshot"/> after the reconcile pass so the UI can refresh in one round trip.
/// </summary>
public sealed class ReconcileResponse
{
    /// <summary>Gets the durable snapshot for the manual repair.</summary>
    public OperationSnapshot? Operation { get; init; }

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
/// the node and are fetched through <c>/v2/files</c> when the operator wants to inspect them.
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
/// which carries block/asset descriptors; contents are fetched separately through <c>/v2/files</c>.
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

    /// <summary>Gets the effective read-only BIRD Unix socket path, when requested.</summary>
    public string? BirdQuerySocketPath { get; init; }

    /// <summary>Gets the effective BIRD snapshot refresh interval in seconds, when requested.</summary>
    public int? BirdQueryRefreshSeconds { get; init; }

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
    /// Gets or initializes the maximum HTTP request body size in bytes.
    /// </summary>
    public long MaxBodyBytes { get; init; }

    /// <summary>
    /// Gets or initializes the path to the gpg executable.
    /// </summary>
    public string GpgBinary { get; init; } = string.Empty;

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
