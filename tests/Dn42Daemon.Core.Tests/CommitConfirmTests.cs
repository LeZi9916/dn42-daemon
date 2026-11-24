using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    public sealed class CommitConfirmTests
    {
        [Fact]
        public async Task ArmAndConfirmClearsPendingState()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            var executor = new CommitRecordingRollbackExecutor();
            var store = new InMemoryCommitConfirmStore();
            using var manager = new CommitConfirmManager(clock, executor, store: store);

            var pending = await manager.ArmAsync(
                "op-1",
                CommitSampleSnapshots.Create(),
                CommitConfirmOptions.Default.Timeout,
                "first apply");

            Assert.Equal("op-1", pending.OperationId);
            Assert.Equal(CommitSampleSnapshots.Start, pending.ArmedAt);
            Assert.Equal(CommitSampleSnapshots.Start.AddSeconds(120), pending.Deadline);
            Assert.NotNull(store.Load());

            var outcome = await manager.ConfirmAsync("op-1");

            Assert.Equal(CommitConfirmOutcome.Confirmed, outcome);
            Assert.Null(manager.Pending);
            Assert.Empty(executor.Executed);
            Assert.Null(store.Load());
        }

        [Fact]
        public async Task TimeoutRollsBackPendingSnapshot()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            var executor = new CommitRecordingRollbackExecutor();
            var store = new InMemoryCommitConfirmStore();
            using var manager = new CommitConfirmManager(clock, executor, store: store);

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create());
            clock.Advance(TimeSpan.FromSeconds(121));
            var outcome = await manager.WaitForTimeoutRollbackAsync();

            Assert.Equal(CommitConfirmOutcome.TimedOut, outcome);
            Assert.Single(executor.Executed);
            Assert.Equal(
                new[] { "addr", "del", "10.100.0.1/32", "dev", "dn42-dummy0" },
                executor.Executed[0].Arguments);
            Assert.Null(manager.Pending);
            Assert.Null(store.Load());
        }

        [Fact]
        public async Task TimeoutDoesNotFireBeforeDeadline()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            var executor = new CommitRecordingRollbackExecutor();
            using var manager = new CommitConfirmManager(clock, executor);

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create());
            clock.Advance(TimeSpan.FromSeconds(119));

            Assert.NotNull(manager.Pending);
            Assert.Empty(executor.Executed);

            clock.Advance(TimeSpan.FromSeconds(2));
            Assert.Equal(CommitConfirmOutcome.TimedOut, await manager.WaitForTimeoutRollbackAsync());
        }

        [Fact]
        public async Task ConfirmAfterDeadlineRollsBack()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            var executor = new CommitRecordingRollbackExecutor();
            using var manager = new CommitConfirmManager(clock, executor);

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create(), TimeSpan.FromSeconds(30));
            clock.SetUtcNow(CommitSampleSnapshots.Start.AddSeconds(31));

            var outcome = await manager.ConfirmAsync("op-1");

            Assert.Equal(CommitConfirmOutcome.TimedOut, outcome);
            Assert.Single(executor.Executed);
            Assert.Null(manager.Pending);
        }

        [Fact]
        public async Task CancelRollsBackAndClearsState()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            var executor = new CommitRecordingRollbackExecutor();
            var store = new InMemoryCommitConfirmStore();
            using var manager = new CommitConfirmManager(clock, executor, store: store);

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create());
            var outcome = await manager.CancelAsync("op-1");

            Assert.Equal(CommitConfirmOutcome.Cancelled, outcome);
            Assert.Single(executor.Executed);
            Assert.Null(manager.Pending);
            Assert.Null(store.Load());
        }

        [Fact]
        public async Task RollbackExpiredIsNoOpBeforeDeadline()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            var executor = new CommitRecordingRollbackExecutor();
            using var manager = new CommitConfirmManager(clock, executor);

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create(), TimeSpan.FromSeconds(60));
            clock.Advance(TimeSpan.FromSeconds(10));

            var outcome = await manager.RollbackExpiredAsync();

            Assert.Equal(CommitConfirmOutcome.StillPending, outcome);
            Assert.Empty(executor.Executed);
            Assert.NotNull(manager.Pending);
        }

        [Fact]
        public async Task RestartRestoresPendingWindow()
        {
            using var directory = new CommitTempDirectory();
            var statePath = directory.GetFilePath("commit-confirm.json");
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);

            var first = new CommitConfirmManager(
                clock,
                new CommitRecordingRollbackExecutor(),
                store: new FileCommitConfirmStore(statePath));
            await first.ArmAsync("op-1", CommitSampleSnapshots.Create(), TimeSpan.FromSeconds(120), "restart");
            Assert.True(File.Exists(statePath));
            first.Dispose();

            var secondExecutor = new CommitRecordingRollbackExecutor();
            using var second = new CommitConfirmManager(
                clock,
                secondExecutor,
                store: new FileCommitConfirmStore(statePath));

            var restored = await second.RestoreAsync();

            Assert.NotNull(restored.Pending);
            Assert.False(restored.RolledBackImmediately);
            Assert.Equal("op-1", restored.Pending!.OperationId);
            Assert.Equal(CommitSampleSnapshots.Start.AddSeconds(120), restored.Pending.Deadline);
            Assert.Equal("restart", restored.Pending.Summary);

            clock.Advance(TimeSpan.FromSeconds(125));
            var outcome = await second.WaitForTimeoutRollbackAsync();

            Assert.Equal(CommitConfirmOutcome.TimedOut, outcome);
            Assert.Single(secondExecutor.Executed);
            Assert.Null(second.Pending);
            Assert.False(File.Exists(statePath));
        }

        [Fact]
        public async Task RestoreAfterDeadlineRollsBackImmediately()
        {
            using var directory = new CommitTempDirectory();
            var statePath = directory.GetFilePath("commit-confirm.json");
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);

            var first = new CommitConfirmManager(
                clock,
                new CommitRecordingRollbackExecutor(),
                store: new FileCommitConfirmStore(statePath));
            await first.ArmAsync("op-1", CommitSampleSnapshots.Create(), TimeSpan.FromSeconds(30));
            first.Dispose();

            clock.SetUtcNow(CommitSampleSnapshots.Start.AddMinutes(5));

            var executor = new CommitRecordingRollbackExecutor();
            using var second = new CommitConfirmManager(
                clock,
                executor,
                store: new FileCommitConfirmStore(statePath));

            var restored = await second.RestoreAsync();

            Assert.True(restored.RolledBackImmediately);
            Assert.Equal(CommitConfirmOutcome.TimedOut, restored.Outcome);
            Assert.Null(restored.Pending);
            Assert.Single(executor.Executed);
            Assert.False(File.Exists(statePath));
        }

        [Fact]
        public async Task DisposeKeepsPersistedPendingDocument()
        {
            using var directory = new CommitTempDirectory();
            var statePath = directory.GetFilePath("commit-confirm.json");
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);

            var manager = new CommitConfirmManager(
                clock,
                new CommitRecordingRollbackExecutor(),
                store: new FileCommitConfirmStore(statePath));
            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create());
            manager.Dispose();

            Assert.True(File.Exists(statePath));
            var loaded = new FileCommitConfirmStore(statePath).Load();
            Assert.NotNull(loaded);
            Assert.Equal("op-1", loaded.OperationId);
        }

        [Fact]
        public async Task ArmRejectsSecondPendingOperation()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            using var manager = new CommitConfirmManager(clock, new CommitRecordingRollbackExecutor());

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create());

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => manager.ArmAsync("op-2", CommitSampleSnapshots.Create("op-2")));

            Assert.Contains("already armed", exception.Message, StringComparison.Ordinal);
            Assert.Equal("op-1", manager.Pending!.OperationId);
        }

        [Fact]
        public async Task ArmRejectsCancelledToken()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            using var manager = new CommitConfirmManager(clock, new CommitRecordingRollbackExecutor());
            using var source = new CancellationTokenSource();
            await source.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => manager.ArmAsync(
                    "op-1",
                    CommitSampleSnapshots.Create(),
                    cancellationToken: source.Token));
            Assert.Null(manager.Pending);
        }

        [Fact]
        public async Task ConfirmUnknownOperationReturnsNotFound()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            using var manager = new CommitConfirmManager(clock, new CommitRecordingRollbackExecutor());

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create());

            Assert.Equal(CommitConfirmOutcome.NotFound, await manager.ConfirmAsync("op-2"));
            Assert.Equal(CommitConfirmOutcome.NotFound, await manager.CancelAsync("op-2"));
            Assert.NotNull(manager.Pending);
        }

        [Fact]
        public async Task FailedRollbackReportsFailure()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            var executor = new CommitRecordingRollbackExecutor { ThrowOnExecute = true };
            var store = new InMemoryCommitConfirmStore();
            using var manager = new CommitConfirmManager(clock, executor, store: store);

            await manager.ArmAsync("op-1", CommitSampleSnapshots.Create());
            var outcome = await manager.CancelAsync("op-1");

            Assert.Equal(CommitConfirmOutcome.Failed, outcome);
            Assert.NotNull(manager.LastError);
            Assert.Null(manager.Pending);
            Assert.Null(store.Load());
        }

        [Fact]
        public async Task PendingContractExposesDeadline()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            using var manager = new CommitConfirmManager(clock, new CommitRecordingRollbackExecutor());

            var pending = await manager.ArmAsync(
                "op-1",
                CommitSampleSnapshots.Create(),
                summary: "roll me back");
            var contract = pending.ToContract();

            Assert.Equal("op-1", contract.OperationId);
            Assert.Equal(pending.Deadline, contract.Deadline);
            Assert.Equal("roll me back", contract.Summary);
        }

        [Fact]
        public void PendingDocumentRoundTripsThroughJson()
        {
            using var directory = new CommitTempDirectory();
            var path = directory.GetFilePath("pending.json");
            var store = new FileCommitConfirmStore(path);
            var snapshot = new NetworkSnapshot
            {
                OperationId = "op-9",
                CapturedAt = CommitSampleSnapshots.Start,
                Interfaces =
                [
                    new NetworkInterfaceSnapshot
                    {
                        Name = "dn42-dummy0",
                        Kind = InterfaceKind.Dummy,
                        Existed = true,
                        Up = true,
                        Mtu = 1420,
                        Addresses = ["10.100.0.1/32"]
                    }
                ],
                RollbackCommands = CommitSampleSnapshots.Create().RollbackCommands
            };
            var document = new CommitConfirmDocument
            {
                OperationId = "op-9",
                ArmedAt = CommitSampleSnapshots.Start,
                Deadline = CommitSampleSnapshots.Start.AddSeconds(120),
                Summary = "roundtrip",
                Snapshot = snapshot
            };

            store.Save(document);
            var loaded = store.Load();

            Assert.NotNull(loaded);
            Assert.Equal("op-9", loaded.OperationId);
            Assert.Equal(CommitSampleSnapshots.Start, loaded.ArmedAt);
            Assert.Equal(CommitSampleSnapshots.Start.AddSeconds(120), loaded.Deadline);
            Assert.Equal("roundtrip", loaded.Summary);

            var loadedSnapshot = loaded.Snapshot!;
            Assert.Single(loadedSnapshot.RollbackCommands);
            Assert.Equal(
                new[] { "addr", "del", "10.100.0.1/32", "dev", "dn42-dummy0" },
                loadedSnapshot.RollbackCommands[0].Arguments);
            var loadedInterface = Assert.Single(loadedSnapshot.Interfaces);
            Assert.Equal("dn42-dummy0", loadedInterface.Name);
            Assert.Equal(InterfaceKind.Dummy, loadedInterface.Kind);
            Assert.Equal(1420, loadedInterface.Mtu);
        }

        [Fact]
        public async Task RestoreWithoutDocumentReturnsEmptyResult()
        {
            var clock = new CommitFakeTimeProvider(CommitSampleSnapshots.Start);
            using var manager = new CommitConfirmManager(clock, new CommitRecordingRollbackExecutor());

            var restored = await manager.RestoreAsync();

            Assert.Null(restored.Pending);
            Assert.False(restored.RolledBackImmediately);
            Assert.Null(restored.Outcome);
        }

        [Fact]
        public async Task ProcessRollbackExecutorCollectsBestEffortFailures()
        {
            var runner = new InterfaceScriptedProcessRunner(call =>
                call.Arguments.Contains("del")
                    ? InterfaceScriptedProcessRunner.Error("RTNETLINK answers: Cannot assign requested address")
                    : InterfaceScriptedProcessRunner.Ok());
            var executor = new ProcessRollbackExecutor(runner);
            var commands = new[]
            {
                NetworkCommand.Ip(
                    IpCommandBuilder.DeleteAddress("dn42-dummy0", "10.100.0.1/32"),
                    "remove address",
                    bestEffort: true)
            };

            var result = await executor.ExecuteAsync(commands);

            Assert.Equal(1, result.Executed);
            Assert.Single(result.Failures);
            Assert.False(result.Succeeded);
            Assert.Equal(
                new[] { "addr", "del", "10.100.0.1/32", "dev", "dn42-dummy0" },
                runner.Calls[0].Arguments);
        }

        [Fact]
        public async Task ProcessRollbackExecutorFailsHardForNonBestEffortCommands()
        {
            var runner = new InterfaceScriptedProcessRunner(
                _ => InterfaceScriptedProcessRunner.Error("permission denied"));
            var executor = new ProcessRollbackExecutor(runner);
            var commands = new[]
            {
                NetworkCommand.Ip(IpCommandBuilder.DeleteLink("dn42-dummy0"), "delete link")
            };

            var exception = await Assert.ThrowsAsync<NetworkManagementException>(
                () => executor.ExecuteAsync(commands));

            Assert.Contains("permission denied", exception.Message, StringComparison.Ordinal);
        }
    }
}
