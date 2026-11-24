using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class BatchPushServiceTests
    {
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

        private sealed class FakeNodeClient : IBatchNodeClient
        {
            private readonly bool _changed;
            private readonly bool _valid;

            public FakeNodeClient(string nodeName, bool changed = true, bool valid = true)
            {
                NodeName = nodeName;
                _changed = changed;
                _valid = valid;
            }

            public string NodeName { get; }

            public bool Applied { get; private set; }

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

            public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
            {
                return Task.FromResult(new ValidateResponse
                {
                    Valid = _valid,
                    Messages = _valid ? [] : [new ValidationMessage { Severity = "error", Message = "bad" }]
                });
            }

            public Task<PlanResponse> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
            {
                return Task.FromResult(new PlanResponse
                {
                    Plan = new PlanResult { Changed = _changed }
                });
            }

            public Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
            {
                Applied = true;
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
}
