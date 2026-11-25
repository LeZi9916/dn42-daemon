using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Client
{
    /// <summary>
    /// Defines the per-node operations required by <see cref="BatchPushService"/>.
    /// </summary>
    public interface IBatchNodeClient
    {
        /// <summary>
        /// Gets the name of the node this client communicates with.
        /// </summary>
        string NodeName { get; }

        /// <summary>
        /// Reads the current state snapshot from the node.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the node's current state.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        Task<StateResponse> GetStateAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Validates a manifest against the node's current configuration.
        /// </summary>
        /// <param name="manifest">The manifest to validate.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the validation result.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        /// <summary>
        /// Computes the changes a manifest would make on the node without applying them.
        /// </summary>
        /// <param name="manifest">The manifest to plan.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the computed plan.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        Task<PlanResponse> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        /// <summary>
        /// Applies a manifest to the node.
        /// </summary>
        /// <param name="manifest">The manifest to apply.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the apply operation details.</returns>
        /// <exception cref="DaemonClientException">Thrown when the daemon reports an error.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Associates a node name with the client used to apply a manifest to that node.
    /// </summary>
    public sealed class BatchPushTarget
    {
        /// <summary>
        /// Gets the name of the target node.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets the client used to communicate with the target node.
        /// </summary>
        public required IBatchNodeClient Client { get; init; }
    }

    /// <summary>
    /// Records the outcome of pushing a manifest to a single node.
    /// </summary>
    public sealed class BatchPushItem
    {
        /// <summary>
        /// Gets the name of the node this result belongs to.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets a value indicating whether the push to this node succeeded.
        /// </summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets a value indicating whether the manifest produced a configuration change.
        /// </summary>
        public bool Changed { get; init; }

        /// <summary>
        /// Gets the configuration generation observed on the node after the push.
        /// </summary>
        public long Generation { get; init; }

        /// <summary>
        /// Gets the identifier of the apply operation, when one was created.
        /// </summary>
        public string? OperationId { get; init; }

        /// <summary>
        /// Gets the machine-readable error code when the push failed.
        /// </summary>
        public string? ErrorCode { get; init; }

        /// <summary>
        /// Gets the human-readable error message when the push failed.
        /// </summary>
        public string? ErrorMessage { get; init; }
    }

    /// <summary>
    /// Aggregates the per-node outcomes of a batch push.
    /// </summary>
    public sealed class BatchPushResult
    {
        /// <summary>
        /// Gets the per-node results in the order the targets were supplied.
        /// </summary>
        public List<BatchPushItem> Items { get; init; } = [];

        /// <summary>
        /// Gets the number of nodes whose push succeeded.
        /// </summary>
        public int Succeeded => Items.Count(static item => item.Success);

        /// <summary>
        /// Gets the number of nodes whose push failed.
        /// </summary>
        public int Failed => Items.Count - Succeeded;

        /// <summary>
        /// Gets a value indicating whether every target succeeded.
        /// </summary>
        public bool AllSucceeded => Failed == 0;
    }

    /// <summary>
    /// Applies a per-node manifest to multiple connected daemons. The caller owns the client
    /// connections and supplies the project-to-manifest mapping; the service only orchestrates
    /// pull, validate, plan and apply.
    /// </summary>
    public sealed class BatchPushService
    {
        /// <summary>
        /// The maximum number of nodes processed concurrently.
        /// </summary>
        private readonly int _maxParallelism;

        /// <summary>
        /// Initializes a new instance of the <see cref="BatchPushService"/> class.
        /// </summary>
        /// <param name="maxParallelism">The maximum number of nodes to push to concurrently; values below one are clamped to one.</param>
        public BatchPushService(int maxParallelism = 4)
        {
            _maxParallelism = Math.Max(1, maxParallelism);
        }

        /// <summary>
        /// Pushes a per-node manifest to all supplied targets with bounded concurrency.
        /// </summary>
        /// <param name="targets">The nodes to push to.</param>
        /// <param name="manifestFactory">A callback that builds a manifest from a target and its current state.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the aggregated results for every target.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="targets"/> or <paramref name="manifestFactory"/> is null.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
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

        /// <summary>
        /// Runs the pull, validate, plan and apply sequence for one node.
        /// </summary>
        /// <param name="target">The target node and its client.</param>
        /// <param name="manifestFactory">A callback that builds a manifest from the target and its current state.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the outcome for this node.</returns>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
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

        /// <summary>
        /// Builds a failed result item from a node name and the exception that caused the failure.
        /// </summary>
        /// <param name="nodeName">The name of the node that failed.</param>
        /// <param name="exception">The exception that caused the failure.</param>
        /// <returns>A failed result item describing the error.</returns>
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
