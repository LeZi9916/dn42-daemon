using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for push view model.
/// </summary>
public sealed class PushViewModelTests
{
    /// <summary>Batch push resolves a shared project preshared key under the separate reference on each node.</summary>
    /// <returns>The task that verifies both apply manifests.</returns>
    [Fact]
    public async Task BatchPushUsesOnePresharedKeyForMultipleNodes()
    {
        using var session = new FrontendTestSession();
        foreach (var node in new[] { "cn1", "cn2" })
        {
            session.Service.UpdateNodeResources(node, [],
            [
                new TunnelDesired
                {
                    Id = "wg-test",
                    Name = "wg-test",
                    Kind = TunnelKind.WireGuard,
                    WireGuard = new WireGuardSettings
                    {
                        PrivateKeyRef = node + "-private",
                        Peers =
                        [
                            new WireGuardPeer
                            {
                                PublicKey = WireGuardKeyGenerator.Generate().PublicKey,
                                PresharedKeyRef = node + "-psk",
                                AllowedIps = ["192.0.2.2/32"]
                            }
                        ]
                    }
                }
            ]);
            session.SecretVault.SetValue(node, node + "-private", WireGuardKeyGenerator.Generate().PrivateKey);
        }

        var key = WireGuardKeyGenerator.Generate();
        var store = new ProjectWireGuardKeys(session.Service.ProjectRoot!);
        var manager = new WireGuardKeysViewModel(session.Service.Snapshot!, store, session.Dialogs, "cn1");
        manager.NewKeyName = "shared-psk";
        manager.ImportValue = key.PrivateKey;
        manager.ImportPresharedKeyCommand.Execute(null);
        foreach (var target in manager.Targets)
        {
            target.IsSelected = true;
        }

        manager.ApplyCommand.Execute(null);
        Assert.Equal(2, Assert.Single(store.List()).Targets.Count);
        session.Connection.SimulateConnected("cn2");
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 1);

        await session.Push.BatchPushCommand.ExecuteAsync(null);

        Assert.Equal(2, session.Connection.AppliedManifests.Count);
        Assert.All(session.Connection.AppliedManifests, manifest =>
            Assert.Equal(key.PrivateKey, manifest.SecretValues[manifest.NodeName + "-psk"]));
    }

    /// <summary>A batch stops if the target SSH connection changes after reading applied state.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task BatchDoesNotApplyAfterTheTargetReconnects()
    {
        using var session = new FrontendTestSession();
        session.Connection.StateReader = _ =>
        {
            session.Connection.SimulateConnected("cn1");
            return Task.FromResult(FakeDaemonConnection.CreateState("cn1", 1));
        };

        await session.Push.BatchPushCommand.ExecuteAsync(null);

        Assert.Equal(1, session.Connection.PullCount);
        Assert.Equal(0, session.Connection.ApplyCount);
        Assert.Contains("批量推送已停止", session.Push.StatusText, StringComparison.Ordinal);
    }

    /// <summary>A batch submits exactly one apply per node and reports the result confirmed by each daemon.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact]
    public async Task BatchAppliesEachNodeOnceAndReportsUnchangedResults()
    {
        using var session = new FrontendTestSession();
        session.Connection.SimulateConnected("cn2");
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 1);
        session.Connection.ApplyResponder = manifest => FakeDaemonConnection.CreateOperation(
            manifest.NodeName, OperationState.Succeeded, new ApplyResult
            {
                OperationId = manifest.NodeName,
                Changed = manifest.NodeName == "cn2"
            });

        await session.Push.BatchPushCommand.ExecuteAsync(null);

        Assert.Equal(2, session.Connection.PullCount);
        Assert.Equal(2, session.Connection.ApplyCount);
        Assert.Equal(0, session.Connection.PlanCount);
        Assert.Equal(0, session.Connection.ValidateCount);
        Assert.Contains("cn1: 无变更", session.Push.StatusText, StringComparison.Ordinal);
        Assert.Contains("cn2: Succeeded", session.Push.StatusText, StringComparison.Ordinal);
    }

    /// <summary>Reuses the loaded state only when the successful no-op receipt identifies the same generation.</summary>
    /// <param name="matchingId">Whether the returned generation ID matches the loaded state.</param>
    /// <returns>The asynchronous test.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnchangedApplyRefreshesOnlyWhenTheGenerationDiffers(bool matchingId)
    {
        using var session = new FrontendTestSession();
        session.Push.SelectedNodeName = "cn1";
        var loaded = FakeDaemonConnection.CreateState("cn1", 4);
        loaded.Drift.Add(new DriftItem { Kind = "changed_file", Target = "bird.conf", Detail = "Detected drift." });
        session.Connection.State = loaded;
        await session.Push.PullStateCommand.ExecuteAsync(null);

        session.Connection.ApplyOperation = FakeDaemonConnection.CreateOperation("unchanged", OperationState.Succeeded,
            new ApplyResult
            {
                OperationId = "unchanged",
                State = new StateSnapshot
                {
                    NodeName = loaded.NodeName,
                    CurrentGeneration = loaded.CurrentGeneration,
                    CurrentGenerationId = matchingId ? loaded.CurrentGenerationId : "different-id"
                }
            });

        await session.Push.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(1, session.Connection.ApplyCount);
        Assert.Equal(matchingId ? 1 : 2, session.Connection.PullCount);
        Assert.Contains("无变更", session.Push.StatusText, StringComparison.Ordinal);
        Assert.Contains("漂移 1", session.Push.RemoteSummary, StringComparison.Ordinal);
    }

    /// <summary>Read-only SSH operators can plan without enabling write or validation controls.</summary>
    [Fact]
    public void ReadOnlyOperatorCanPlanButCannotValidateOrApply()
    {
        using var session = new FrontendTestSession();
        session.Push.SelectedNodeName = "cn1";
        session.Connection.Role = Dn42Daemon.Contracts.Protocol.TrustRole.ReadOnly;
        session.Connection.SimulateConnected("cn1");

        Assert.True(session.Push.PlanCommand.CanExecute(null));
        Assert.False(session.Push.ValidateCommand.CanExecute(null));
        Assert.False(session.Push.ApplyCommand.CanExecute(null));
    }

    /// <summary>
    /// An interrupted apply shows the operation ID for lookup and is not retried.
    /// </summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task InterruptedApplyShowsOperationIdWithoutRetry()
    {
        using var session = new FrontendTestSession();
        session.Push.SelectedNodeName = "cn1";
        const string operationId = "0123456789abcdeffedcba9876543210";
        session.Connection.Failure = new DaemonClientException("operation_outcome_unknown", "connection lost")
        {
            OperationId = operationId
        };

        await session.Push.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(1, session.Connection.ApplyCount);
        Assert.True(session.Push.HasUnknownOperation);
        Assert.Equal(operationId, session.Push.UnknownOperationId);
        Assert.Contains(operationId, session.Push.ErrorText, StringComparison.Ordinal);
    }

    /// <summary>Checks that the validation list shows the block title, identifier, and source line.</summary>
    /// <returns>A task that completes after the validation command populates the list.</returns>
    [Fact]
    public async Task FailedValidationDisplaysTheBlockAndItsSourceLine()
    {
        using var session = new FrontendTestSession();
        var snapshot = session.Service.Snapshot;
        Assert.NotNull(snapshot);
        snapshot.NodeBlocks["cn1"].Blocks.Add(new BirdBlockDefinition { Id = "test.block", Title = "导入规则" });
        var push = session.Push;
        push.Load(snapshot);
        push.SelectedNodeName = "cn1";
        session.Connection.State = FakeDaemonConnection.CreateState("cn1", 4);
        const string diagnostic = "bird: /etc/bird/bird.conf:18:5 syntax error";
        session.Connection.Validation = new ValidateResponse
        {
            Messages =
            [
                new ValidationMessage { Severity = "error", Message = diagnostic, Target = "test.block:3" },
                new ValidationMessage { Severity = "error", Message = "syntax error", Target = "untitled.block:1" },
                new ValidationMessage { Severity = "error", Message = "Validation worker failed.", Target = "/etc/bird" }
            ]
        };

        await push.PullStateCommand.ExecuteAsync(null);
        await push.ValidateCommand.ExecuteAsync(null);

        Assert.True(push.HasValidation);
        Assert.False(push.ValidationValid);
        Assert.Collection(push.ValidationMessages,
            item =>
            {
                Assert.True(item.IsError);
                Assert.True(item.HasTarget);
                Assert.Equal("配置块 导入规则（test.block） · 第 3 行", item.Target);
                Assert.Equal(diagnostic, item.Message);
            },
            static item => Assert.Equal("配置块 untitled.block · 第 1 行", item.Target),
            static item => Assert.Equal("/etc/bird", item.Target));
    }

    /// <summary>
    /// Pull validate plan and apply refreshes generation.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task PullValidatePlanAndApplyRefreshesGeneration()
    {
        using var session = new FrontendTestSession();
        var push = session.Push;
        var fake = session.Connection;
        push.SelectedNodeName = "cn1";
        fake.State = FakeDaemonConnection.CreateState("cn1", 4);
        fake.Validation = new ValidateResponse
        {
            Valid = true,
            GeneratedBirdConfHash = "abcdef0123456789",
            Messages =
            [
                new ValidationMessage
                {
                    Severity = "Warning",
                    Message = "配置块顺序有重复。",
                    Target = "node.id"
                }
            ]
        };
        fake.Plan = new PlanResult
        {
            Changed = true,
            BaseGeneration = 4,
            EstimatedBytes = 2048,
            BlocksChanged = 1,
            BirdConfChanged = true,
            RequiresConfirmation = false,
            Warnings = ["warning: order duplicated"],
            Operations =
            [
                new PlanOperation
                {
                    Kind = PlanOperationKind.BlockUpdate,
                    Target = "node.id",
                    Description = "更新节点身份块"
                }
            ]
        };
        fake.ApplyOperation = FakeDaemonConnection.CreateOperation(
            "op-1",
            OperationState.Succeeded,
            new ApplyResult
            {
                OperationId = "op-1",
                Changed = true,
                State = FakeDaemonConnection.CreateState("cn1", 5)
            });

        await push.PullStateCommand.ExecuteAsync(null);

        Assert.True(push.IsRemoteLoaded);
        Assert.Equal("4", push.GenerationText);
        Assert.Equal("4", push.BaseGenerationText);
        Assert.Contains("增量", push.IncrementSummary, StringComparison.Ordinal);
        Assert.Equal(1, fake.PullCount);

        await push.ValidateCommand.ExecuteAsync(null);

        Assert.True(push.HasValidation);
        Assert.True(push.ValidationValid);
        var validation = Assert.Single(push.ValidationMessages);
        Assert.False(validation.IsError);
        Assert.Equal("node.id", validation.Target);
        var validated = Assert.Single(fake.ValidatedManifests);
        Assert.Equal("cn1", validated.NodeName);

        await push.PlanCommand.ExecuteAsync(null);

        Assert.True(push.HasPlan);
        var operation = Assert.Single(push.PlanOperations);
        Assert.Equal("更新块", operation.KindLabel);
        Assert.Contains("预计传输 2.0 KB", push.PlanSummary, StringComparison.Ordinal);
        Assert.Contains("order duplicated", push.PlanWarnings, StringComparison.Ordinal);
        Assert.Equal(4, fake.PlannedManifests[0].BaseGeneration);

        fake.State = FakeDaemonConnection.CreateState("cn1", 5);
        await push.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(1, fake.ApplyCount);
        Assert.Equal(4, fake.AppliedManifests[0].BaseGeneration);
        Assert.False(push.HasPendingConfirmation);
        Assert.Equal("5", push.GenerationText);
        Assert.Equal("成功", push.OperationStateText);
        Assert.Equal(100, push.OperationProgress);
        Assert.False(push.HasError);
    }

    /// <summary>
    /// Pending confirmation shows countdown and confirm refreshes state.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task PendingConfirmationShowsCountdownAndConfirmRefreshesState()
    {
        using var session = new FrontendTestSession();
        var push = session.Push;
        var fake = session.Connection;
        push.SelectedNodeName = "cn1";
        fake.State = FakeDaemonConnection.CreateState("cn1", 4);
        var pending = new PendingConfirmation
        {
            OperationId = "op-2",
            Deadline = DateTimeOffset.UtcNow.AddMinutes(2),
            Summary = "应用 BIRD 配置后需要确认"
        };
        fake.ApplyOperation = FakeDaemonConnection.CreateOperation(
            "op-2",
            OperationState.AwaitingConfirmation,
            new ApplyResult
            {
                OperationId = "op-2",
                Changed = true,
                Pending = pending
            });
        fake.ConfirmOperation = FakeDaemonConnection.CreateOperation(
            "op-2",
            OperationState.Succeeded,
            new ApplyResult
            {
                OperationId = "op-2",
                Changed = true,
                State = FakeDaemonConnection.CreateState("cn1", 6)
            });

        await push.PullStateCommand.ExecuteAsync(null);
        await push.ApplyCommand.ExecuteAsync(null);

        Assert.True(push.HasPendingConfirmation);
        Assert.Equal("应用 BIRD 配置后需要确认", push.PendingSummary);
        Assert.Contains("剩余", push.CountdownText, StringComparison.Ordinal);
        Assert.False(push.IsCountdownExpired);
        Assert.True(push.ConfirmCommand.CanExecute(null));
        Assert.True(push.RollbackCommand.CanExecute(null));
        Assert.Equal("4", push.GenerationText);
        Assert.Equal("等待确认", push.OperationStateText);

        fake.State = FakeDaemonConnection.CreateState("cn1", 6);
        await push.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(1, fake.ConfirmCount);
        Assert.Equal("op-2", fake.LastOperationId);
        Assert.False(push.HasPendingConfirmation);
        Assert.False(push.HasError);
        Assert.Equal("6", push.GenerationText);
        Assert.Equal("成功", push.OperationStateText);
    }

    /// <summary>
    /// Rollback clears pending and refreshes generation.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RollbackClearsPendingAndRefreshesGeneration()
    {
        using var session = new FrontendTestSession();
        var push = session.Push;
        var fake = session.Connection;
        push.SelectedNodeName = "cn1";
        fake.State = FakeDaemonConnection.CreateState("cn1", 4);
        fake.ApplyOperation = FakeDaemonConnection.CreateOperation(
            "op-3",
            OperationState.AwaitingConfirmation,
            new ApplyResult
            {
                OperationId = "op-3",
                Changed = true,
                Pending = new PendingConfirmation
                {
                    OperationId = "op-3",
                    Deadline = DateTimeOffset.UtcNow.AddMinutes(1),
                    Summary = "待确认"
                }
            });
        fake.RollbackOperation = FakeDaemonConnection.CreateOperation(
            "op-3",
            OperationState.RolledBack,
            new ApplyResult
            {
                OperationId = "op-3",
                Changed = true,
                State = FakeDaemonConnection.CreateState("cn1", 3)
            });

        await push.PullStateCommand.ExecuteAsync(null);
        await push.ApplyCommand.ExecuteAsync(null);
        Assert.True(push.HasPendingConfirmation);

        fake.State = FakeDaemonConnection.CreateState("cn1", 3);
        await push.RollbackCommand.ExecuteAsync(null);

        Assert.Equal(1, fake.RollbackCount);
        Assert.Equal("op-3", fake.LastOperationId);
        Assert.False(push.HasPendingConfirmation);
        Assert.False(push.HasError);
        Assert.Equal("3", push.GenerationText);
    }

    /// <summary>
    /// Daemon error is displayed without crashing.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DaemonErrorIsDisplayedWithoutCrashing()
    {
        using var session = new FrontendTestSession();
        var push = session.Push;
        var fake = session.Connection;
        push.SelectedNodeName = "cn1";
        fake.Failure = new DaemonClientException("fingerprint_mismatch", "mismatch");

        await push.PullStateCommand.ExecuteAsync(null);

        Assert.True(push.HasError);
        Assert.Contains("指纹", push.ErrorText, StringComparison.Ordinal);
        Assert.Equal("拉取状态失败。", push.StatusText);
        Assert.False(push.IsRemoteLoaded);

        fake.Failure = new DaemonClientException("http_error", "boom");
        await push.PlanCommand.ExecuteAsync(null);

        Assert.True(push.HasError);
        Assert.Contains("生成计划失败", push.ErrorText, StringComparison.Ordinal);
        Assert.False(push.HasPlan);

        fake.Failure = new DaemonClientException("generation_conflict", "generation");
        await push.PlanCommand.ExecuteAsync(null);

        Assert.Contains("代次已变化", push.ErrorText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Disconnect disables push commands.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DisconnectDisablesPushCommands()
    {
        using var session = new FrontendTestSession();
        var push = session.Push;
        push.SelectedNodeName = "cn1";
        Assert.True(push.PullStateCommand.CanExecute(null));

        await session.Connection.DisconnectAsync();

        Assert.False(push.IsConnected);
        Assert.False(push.PullStateCommand.CanExecute(null));
        Assert.False(push.ValidateCommand.CanExecute(null));
        Assert.False(push.PlanCommand.CanExecute(null));
        Assert.False(push.ApplyCommand.CanExecute(null));
    }
}
