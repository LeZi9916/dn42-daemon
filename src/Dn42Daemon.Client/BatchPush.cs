using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Client
{
    public interface IBatchNodeClient
    {
        string NodeName { get; }

        Task<StateResponse> GetStateAsync(CancellationToken cancellationToken);

        Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        Task<PlanResponse> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken);
    }

    public sealed class BatchPushTarget
    {
        public required string NodeName { get; init; }

        public required IBatchNodeClient Client { get; init; }
    }

    public sealed class BatchPushItem
    {
        public required string NodeName { get; init; }

        public bool Success { get; init; }

        public bool Changed { get; init; }

        public long Generation { get; init; }

        public string? OperationId { get; init; }

        public string? ErrorCode { get; init; }

        public string? ErrorMessage { get; init; }
    }

    public sealed class BatchPushResult
    {
        public List<BatchPushItem> Items { get; init; } = [];

        public int Succeeded => Items.Count(static item => item.Success);

        public int Failed => Items.Count - Succeeded;

        public bool AllSucceeded => Failed == 0;
    }

    /// <summary>
    /// Applies a per-node manifest to multiple connected daemons. The caller owns the client
    /// connections and supplies the project-to-manifest mapping; the service only orchestrates
    /// pull, validate, plan and apply.
    /// </summary>
    public sealed class BatchPushService
    {
        private readonly int _maxParallelism;

        public BatchPushService(int maxParallelism = 4)
        {
            _maxParallelism = Math.Max(1, maxParallelism);
        }

        public async Task<BatchPushResult> PushAsync(
            IReadOnlyList<BatchPushTarget> targets,
            Func<BatchPushTarget, StateSnapshot, ApplyManifest> manifestFactory,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(targets);
            ArgumentNullException.ThrowIfNull(manifestFactory);
            using var gate = new SemaphoreSlim(_maxParallelism);
            var results = new BatchPushItem[targets.Count];
            var tasks = new List<Task>(targets.Count);
            for (var index = 0; index < targets.Count; index++)
            {
                var localIndex = index;
                var target = targets[index];
                tasks.Add(Task.Run(async () =>
                {
                    await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        results[localIndex] = await PushOneAsync(target, manifestFactory, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        results[localIndex] = Failure(target.NodeName, exception);
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, cancellationToken));
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
            return new BatchPushResult { Items = [.. results.Where(static result => result is not null)] };
        }

        private static async Task<BatchPushItem> PushOneAsync(
            BatchPushTarget target,
            Func<BatchPushTarget, StateSnapshot, ApplyManifest> manifestFactory,
            CancellationToken cancellationToken)
        {
            var state = await target.Client.GetStateAsync(cancellationToken).ConfigureAwait(false);
            var manifest = manifestFactory(target, state.State);
            var validation = await target.Client.ValidateAsync(manifest, cancellationToken).ConfigureAwait(false);
            if (!validation.Valid)
            {
                return new BatchPushItem
                {
                    NodeName = target.NodeName,
                    Success = false,
                    ErrorCode = "validation_failed",
                    ErrorMessage = string.Join(" | ", validation.Messages
                        .Where(static message => string.Equals(message.Severity, "error", StringComparison.OrdinalIgnoreCase))
                        .Select(static message => message.Message))
                };
            }

            var plan = await target.Client.PlanAsync(manifest, cancellationToken).ConfigureAwait(false);
            if (!plan.Plan.Changed)
            {
                return new BatchPushItem
                {
                    NodeName = target.NodeName,
                    Success = true,
                    Changed = false,
                    Generation = state.State.CurrentGeneration
                };
            }

            var applied = await target.Client.ApplyAsync(manifest, cancellationToken).ConfigureAwait(false);
            return new BatchPushItem
            {
                NodeName = target.NodeName,
                Success = applied.Operation.State is OperationState.Succeeded or OperationState.AwaitingConfirmation,
                Changed = true,
                Generation = applied.Operation.Result?.State?.CurrentGeneration ?? state.State.CurrentGeneration,
                OperationId = applied.Operation.Id,
                ErrorCode = applied.Operation.State is OperationState.Succeeded or OperationState.AwaitingConfirmation
                    ? null
                    : "operation_failed",
                ErrorMessage = applied.Operation.Error
            };
        }

        private static BatchPushItem Failure(string nodeName, Exception exception)
        {
            return new BatchPushItem
            {
                NodeName = nodeName,
                Success = false,
                ErrorCode = exception is DaemonClientException client ? client.Code : exception.GetType().Name,
                ErrorMessage = exception.Message
            };
        }
    }
}
