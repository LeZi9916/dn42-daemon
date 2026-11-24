using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    [JsonConverter(typeof(JsonStringEnumConverter<OperationState>))]
    public enum OperationState
    {
        Queued,
        Validating,
        Applying,
        AwaitingConfirmation,
        Succeeded,
        Failed,
        RolledBack,
        RollbackFailed
    }

    [JsonConverter(typeof(JsonStringEnumConverter<PlanOperationKind>))]
    public enum PlanOperationKind
    {
        BlockAdd,
        BlockUpdate,
        BlockDelete,
        AssetAdd,
        AssetUpdate,
        AssetDelete,
        BirdConfUpdate,
        InterfaceCreate,
        InterfaceUpdate,
        InterfaceDelete,
        TunnelCreate,
        TunnelUpdate,
        TunnelDelete,
        SecretAdd,
        SecretUpdate,
        SecretDelete,
        BirdReload
    }

    public sealed class DriftItem
    {
        public required string Kind { get; init; }

        public required string Target { get; init; }

        public required string Detail { get; init; }
    }

    public sealed class PendingConfirmation
    {
        public required string OperationId { get; init; }

        public DateTimeOffset Deadline { get; init; }

        public string Summary { get; init; } = string.Empty;
    }

    public sealed class LastApplySummary
    {
        public required string OperationId { get; init; }

        public required string Actor { get; init; }

        public DateTimeOffset AppliedAt { get; init; }

        public bool Changed { get; init; }

        public required string Result { get; init; }
    }

    public sealed class StateSnapshot
    {
        public int SchemaVersion { get; init; } = 1;

        public required string NodeName { get; init; }

        public long CurrentGeneration { get; init; }

        public required string CurrentGenerationId { get; init; }

        public List<BirdBlockDescriptor> Blocks { get; init; } = [];

        public List<BirdAssetDescriptor> Assets { get; init; } = [];

        public DesiredResources Resources { get; init; } = new();

        public string GeneratedBirdConfHash { get; init; } = string.Empty;

        public string? BirdVersion { get; init; }

        public DateTimeOffset? LastBirdReloadAt { get; init; }

        public DateTimeOffset? LastReconciledAt { get; init; }

        public PendingConfirmation? Pending { get; init; }

        public List<DriftItem> Drift { get; init; } = [];

        public LastApplySummary? LastApply { get; init; }
    }

    public sealed class PlanOperation
    {
        public PlanOperationKind Kind { get; init; }

        public required string Target { get; init; }

        public required string Description { get; init; }

        public bool Destructive { get; init; }
    }

    public sealed class PlanResult
    {
        public bool Changed { get; init; }

        public long BaseGeneration { get; init; }

        public List<PlanOperation> Operations { get; init; } = [];

        public List<string> Warnings { get; init; } = [];

        public bool RequiresConfirmation { get; init; }

        public long EstimatedBytes { get; init; }

        public int BlocksChanged { get; init; }

        public bool BirdConfChanged { get; init; }

        public string GeneratedBirdConfHash { get; init; } = string.Empty;
    }

    public sealed class ApplyResult
    {
        public required string OperationId { get; init; }

        public bool Changed { get; init; }

        public StateSnapshot? State { get; init; }

        public PendingConfirmation? Pending { get; init; }
    }

    public sealed class OperationSnapshot
    {
        public required string Id { get; init; }

        public OperationState State { get; init; }

        public int Progress { get; init; }

        public DateTimeOffset StartedAt { get; init; }

        public DateTimeOffset? CompletedAt { get; init; }

        public string? Error { get; init; }

        public ApplyResult? Result { get; init; }
    }

    public sealed class HistoryEntry
    {
        public required string OperationId { get; init; }

        public required string Actor { get; init; }

        public required string Action { get; init; }

        public DateTimeOffset Timestamp { get; init; }

        public required string Result { get; init; }

        public long Generation { get; init; }

        public string Summary { get; init; } = string.Empty;
    }
}
