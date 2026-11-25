using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    /// <summary>
    /// Lifecycle states of an apply operation.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<OperationState>))]
    public enum OperationState
    {
        /// <summary>The operation has been created but has not started.</summary>
        Queued,
        /// <summary>The manifest is being validated.</summary>
        Validating,
        /// <summary>Resources and Bird configuration are being applied.</summary>
        Applying,
        /// <summary>The operation succeeded but awaits commit confirmation.</summary>
        AwaitingConfirmation,
        /// <summary>The operation completed successfully.</summary>
        Succeeded,
        /// <summary>The operation failed.</summary>
        Failed,
        /// <summary>The operation was rolled back.</summary>
        RolledBack,
        /// <summary>The rollback attempt failed.</summary>
        RollbackFailed
    }

    /// <summary>
    /// Kinds of changes that can appear in a deployment plan.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<PlanOperationKind>))]
    public enum PlanOperationKind
    {
        /// <summary>A Bird block will be added.</summary>
        BlockAdd,
        /// <summary>A Bird block will be updated.</summary>
        BlockUpdate,
        /// <summary>A Bird block will be deleted.</summary>
        BlockDelete,
        /// <summary>An asset will be added.</summary>
        AssetAdd,
        /// <summary>An asset will be updated.</summary>
        AssetUpdate,
        /// <summary>An asset will be deleted.</summary>
        AssetDelete,
        /// <summary>The generated bird.conf will be updated.</summary>
        BirdConfUpdate,
        /// <summary>A network interface will be created.</summary>
        InterfaceCreate,
        /// <summary>A network interface will be updated.</summary>
        InterfaceUpdate,
        /// <summary>A network interface will be deleted.</summary>
        InterfaceDelete,
        /// <summary>A tunnel will be created.</summary>
        TunnelCreate,
        /// <summary>A tunnel will be updated.</summary>
        TunnelUpdate,
        /// <summary>A tunnel will be deleted.</summary>
        TunnelDelete,
        /// <summary>A secret will be added.</summary>
        SecretAdd,
        /// <summary>A secret will be updated.</summary>
        SecretUpdate,
        /// <summary>A secret will be deleted.</summary>
        SecretDelete,
        /// <summary>Bird will be reloaded.</summary>
        BirdReload
    }

    /// <summary>
    /// One observed difference between desired and actual state.
    /// </summary>
    public sealed class DriftItem
    {
        /// <summary>
        /// Gets or initializes the kind of drift.
        /// </summary>
        public required string Kind { get; init; }

        /// <summary>
        /// Gets or initializes the target that drifted.
        /// </summary>
        public required string Target { get; init; }

        /// <summary>
        /// Gets or initializes a description of the drift.
        /// </summary>
        public required string Detail { get; init; }
    }

    /// <summary>
    /// Details of a commit-confirm operation awaiting confirmation.
    /// </summary>
    public sealed class PendingConfirmation
    {
        /// <summary>
        /// Gets or initializes the identifier of the operation.
        /// </summary>
        public required string OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the deadline for confirmation.
        /// </summary>
        public DateTimeOffset Deadline { get; init; }

        /// <summary>
        /// Gets or initializes the human-readable summary.
        /// </summary>
        public string Summary { get; init; } = string.Empty;
    }

    /// <summary>
    /// Summary of the most recent apply operation.
    /// </summary>
    public sealed class LastApplySummary
    {
        /// <summary>
        /// Gets or initializes the identifier of the operation.
        /// </summary>
        public required string OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the actor that performed the action.
        /// </summary>
        public required string Actor { get; init; }

        /// <summary>
        /// Gets or initializes the time when the operation was applied.
        /// </summary>
        public DateTimeOffset AppliedAt { get; init; }

        /// <summary>
        /// Gets or initializes whether anything was changed.
        /// </summary>
        public bool Changed { get; init; }

        /// <summary>
        /// Gets or initializes the result of the operation.
        /// </summary>
        public required string Result { get; init; }
    }

    /// <summary>
    /// Snapshot of a node's current desired and observed state.
    /// </summary>
    public sealed class StateSnapshot
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the node name.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets or initializes the current generation number.
        /// </summary>
        public long CurrentGeneration { get; init; }

        /// <summary>
        /// Gets or initializes the identifier of the current generation.
        /// </summary>
        public required string CurrentGenerationId { get; init; }

        /// <summary>
        /// Gets or initializes the BIRD blocks.
        /// </summary>
        public List<BirdBlockDescriptor> Blocks { get; init; } = [];

        /// <summary>
        /// Gets or initializes the BIRD assets.
        /// </summary>
        public List<BirdAssetDescriptor> Assets { get; init; } = [];

        /// <summary>
        /// Gets or initializes the desired network resources.
        /// </summary>
        public DesiredResources Resources { get; init; } = new();

        /// <summary>
        /// Gets or initializes the SHA-256 hash of the generated BIRD configuration.
        /// </summary>
        public string GeneratedBirdConfHash { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the BIRD version, if known.
        /// </summary>
        public string? BirdVersion { get; init; }

        /// <summary>
        /// Gets or initializes the time of the last BIRD reload, if known.
        /// </summary>
        public DateTimeOffset? LastBirdReloadAt { get; init; }

        /// <summary>
        /// Gets or initializes the time of the last reconciliation, if known.
        /// </summary>
        public DateTimeOffset? LastReconciledAt { get; init; }

        /// <summary>
        /// Gets or initializes the pending confirmation, if any.
        /// </summary>
        public PendingConfirmation? Pending { get; init; }

        /// <summary>
        /// Gets or initializes the observed drift items.
        /// </summary>
        public List<DriftItem> Drift { get; init; } = [];

        /// <summary>
        /// Gets or initializes a summary of the last apply, if any.
        /// </summary>
        public LastApplySummary? LastApply { get; init; }
    }

    /// <summary>
    /// One change included in a deployment plan.
    /// </summary>
    public sealed class PlanOperation
    {
        /// <summary>
        /// Gets or initializes the kind of change.
        /// </summary>
        public PlanOperationKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the target of the change.
        /// </summary>
        public required string Target { get; init; }

        /// <summary>
        /// Gets or initializes the human-readable description.
        /// </summary>
        public required string Description { get; init; }

        /// <summary>
        /// Gets or initializes whether this operation removes existing data.
        /// </summary>
        public bool Destructive { get; init; }
    }

    /// <summary>
    /// Result of computing a deployment plan.
    /// </summary>
    public sealed class PlanResult
    {
        /// <summary>
        /// Gets or initializes whether anything was changed.
        /// </summary>
        public bool Changed { get; init; }

        /// <summary>
        /// Gets or initializes the generation the operation starts from.
        /// </summary>
        public long BaseGeneration { get; init; }

        /// <summary>
        /// Gets or initializes the planned or performed operations.
        /// </summary>
        public List<PlanOperation> Operations { get; init; } = [];

        /// <summary>
        /// Gets or initializes the warning messages.
        /// </summary>
        public List<string> Warnings { get; init; } = [];

        /// <summary>
        /// Gets or initializes whether the plan requires commit-confirm confirmation.
        /// </summary>
        public bool RequiresConfirmation { get; init; }

        /// <summary>
        /// Gets or initializes the estimated number of bytes to write.
        /// </summary>
        public long EstimatedBytes { get; init; }

        /// <summary>
        /// Gets or initializes the number of BIRD blocks that change.
        /// </summary>
        public int BlocksChanged { get; init; }

        /// <summary>
        /// Gets or initializes whether the main BIRD configuration changes.
        /// </summary>
        public bool BirdConfChanged { get; init; }

        /// <summary>
        /// Gets or initializes the SHA-256 hash of the generated BIRD configuration.
        /// </summary>
        public string GeneratedBirdConfHash { get; init; } = string.Empty;
    }

    /// <summary>
    /// Result of applying a manifest to a node.
    /// </summary>
    public sealed class ApplyResult
    {
        /// <summary>
        /// Gets or initializes the identifier of the apply operation.
        /// </summary>
        public required string OperationId { get; init; }

        /// <summary>
        /// Gets or initializes whether anything was changed.
        /// </summary>
        public bool Changed { get; init; }

        /// <summary>
        /// Gets or initializes the state snapshot after applying, if available.
        /// </summary>
        public StateSnapshot? State { get; init; }

        /// <summary>
        /// Gets or initializes the pending confirmation, if any.
        /// </summary>
        public PendingConfirmation? Pending { get; init; }
    }

    /// <summary>
    /// Current state and progress of an operation.
    /// </summary>
    public sealed class OperationSnapshot
    {
        /// <summary>
        /// Gets or initializes the operation identifier.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the lifecycle state of the operation.
        /// </summary>
        public OperationState State { get; init; }

        /// <summary>
        /// Gets or initializes the operation progress as a percentage.
        /// </summary>
        public int Progress { get; init; }

        /// <summary>
        /// Gets or initializes the time when the operation started.
        /// </summary>
        public DateTimeOffset StartedAt { get; init; }

        /// <summary>
        /// Gets or initializes the time when the operation completed.
        /// </summary>
        public DateTimeOffset? CompletedAt { get; init; }

        /// <summary>
        /// Gets or initializes the error message when the operation failed.
        /// </summary>
        public string? Error { get; init; }

        /// <summary>
        /// Gets or initializes the result of the operation.
        /// </summary>
        public ApplyResult? Result { get; init; }
    }

    /// <summary>
    /// One entry in the operation history.
    /// </summary>
    public sealed class HistoryEntry
    {
        /// <summary>
        /// Gets or initializes the identifier of the operation.
        /// </summary>
        public required string OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the actor that performed the action.
        /// </summary>
        public required string Actor { get; init; }

        /// <summary>
        /// Gets or initializes the action that was performed.
        /// </summary>
        public required string Action { get; init; }

        /// <summary>
        /// Gets or initializes the time when the event occurred.
        /// </summary>
        public DateTimeOffset Timestamp { get; init; }

        /// <summary>
        /// Gets or initializes the result of the operation.
        /// </summary>
        public required string Result { get; init; }

        /// <summary>
        /// Gets or initializes the generation number associated with the operation.
        /// </summary>
        public long Generation { get; init; }

        /// <summary>
        /// Gets or initializes the human-readable summary.
        /// </summary>
        public string Summary { get; init; } = string.Empty;
    }
}
