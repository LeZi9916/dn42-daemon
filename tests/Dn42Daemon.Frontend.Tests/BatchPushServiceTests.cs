using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for batch push service.
/// </summary>
public sealed class BatchPushServiceTests
{
    /// <summary>
    /// Applies changed nodes and reports no op nodes.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task AppliesChangedNodesAndReportsNoOpNodes()
    {
        var changed = new FakeNodeClient("cn1", changed: true);
        var unchanged = new FakeNodeClient("de1", changed: false);
        var invalid = new FakeNodeClient("jp1", valid: false);
        var service = new BatchPushService(maxParallelism: 2);
        var targets = new[]
        {
            new BatchPushTarget { NodeName = "cn1", Client = changed },
            new BatchPushTarget { NodeName = "de1", Client = unchanged },
            new BatchPushTarget { NodeName = "jp1", Client = invalid }
        };

        var result = await service.PushAsync(
            targets,
            static (target, state) => new ApplyManifest
            {
                NodeName = target.NodeName,
                BaseGeneration = state.CurrentGeneration,
                RequestId = Guid.NewGuid().ToString("N")
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.True(changed.Applied);
        Assert.False(unchanged.Applied);
        Assert.False(invalid.Applied);
        Assert.Contains(result.Items, static item => item.NodeName == "jp1" && item.ErrorCode == "validation_failed");
    }

    /// <summary>Reports the identifier of an interrupted batch apply to its caller.</summary>
    /// <returns>The asynchronous batch verification task.</returns>
    [Fact]
    public async Task UnknownApplyReportsTheOperationIdentifier()
    {
        var operationId = Guid.NewGuid().ToString("N");
        var failure = new DaemonClientException("operation_outcome_unknown", "Result unknown.")
        {
            OperationId = operationId
        };
        var target = new BatchPushTarget
        {
            NodeName = "cn1",
            Client = new FakeNodeClient("cn1", applyFailure: failure)
        };

        var result = await new BatchPushService().PushAsync(
            [target],
            static (node, state) => new ApplyManifest
            {
                NodeName = node.NodeName,
                BaseGeneration = state.CurrentGeneration,
                RequestId = Guid.NewGuid().ToString("N")
            },
            TestContext.Current.CancellationToken);

        var item = Assert.Single(result.Items);
        Assert.False(item.Success);
        Assert.Equal("operation_outcome_unknown", item.ErrorCode);
        Assert.Equal(operationId, item.OperationId);
    }

    /// <summary>
    /// Provides the fake node client implementation used by tests.
    /// </summary>
    private sealed class FakeNodeClient : IBatchNodeClient
    {
        /// <summary>
        /// Stores the _changed value used by tests.
        /// </summary>
        private readonly bool _changed;
        /// <summary>
        /// Stores the _valid value used by tests.
        /// </summary>
        private readonly bool _valid;

        /// <summary>The optional failure raised by the fake apply.</summary>
        private readonly DaemonClientException? _applyFailure;

        /// <summary>
        /// Initializes a new instance of the FakeNodeClient class.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <param name="changed">The changed.</param>
        /// <param name="valid">The valid.</param>
        /// <param name="applyFailure">The optional apply failure.</param>
        public FakeNodeClient(string nodeName, bool changed = true, bool valid = true, DaemonClientException? applyFailure = null)
        {
            NodeName = nodeName;
            _changed = changed;
            _valid = valid;
            _applyFailure = applyFailure;
        }

        /// <summary>
        /// Gets the node name.
        /// </summary>
        public string NodeName { get; }

        /// <summary>
        /// Gets or sets the applied.
        /// </summary>
        public bool Applied { get; private set; }

        /// <summary>
        /// Gets state async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<StateResponse> GetStateAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(new StateResponse
            {
                State = new StateSnapshot
                {
                    NodeName = NodeName,
                    CurrentGeneration = 4,
                    CurrentGenerationId = "gen"
                }
            });
        }

        /// <summary>
        /// Performs validate async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return Task.FromResult(new ValidateResponse
            {
                Valid = _valid,
                Messages = _valid ? [] : [new ValidationMessage { Severity = "error", Message = "bad" }]
            });
        }

        /// <summary>
        /// Performs plan async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<PlanResponse> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return Task.FromResult(new PlanResponse
            {
                Plan = new PlanResult { Changed = _changed }
            });
        }

        /// <summary>
        /// Performs apply async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            Applied = true;
            if (_applyFailure is not null)
            {
                return Task.FromException<ApplyResponse>(_applyFailure);
            }

            return Task.FromResult(new ApplyResponse
            {
                Operation = new OperationSnapshot
                {
                    Id = Guid.NewGuid().ToString("N"),
                    State = OperationState.Succeeded,
                    Result = new ApplyResult
                    {
                        OperationId = "op",
                        Changed = true,
                        State = new StateSnapshot
                        {
                            NodeName = NodeName,
                            CurrentGeneration = 5,
                            CurrentGenerationId = "gen2"
                        }
                    }
                }
            });
        }
    }
}
