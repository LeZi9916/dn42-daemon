using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    public sealed class ApplyCoordinatorTests
    {
        [Fact]
        public async Task ApplyWritesStateAndGeneration()
        {
            var root = CreateTempDirectory();
            try
            {
                var configuration = CreateConfiguration(root);
                var store = new StateStore(root);
                var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    new NoopProcessRunner(),
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);

                var content = System.Text.Encoding.UTF8.GetBytes("define OWNIP = 172.22.137.97;\n");
                var hash = ContentHash.Sha256Hex(content);
                var manifest = new ApplyManifest
                {
                    NodeName = "cn1",
                    BaseGeneration = 0,
                    RequestId = Guid.NewGuid().ToString("N"),
                    Bird = new BirdDesiredState
                    {
                        Blocks =
                        [
                            new BirdBlockDescriptor
                            {
                                Id = "node.id",
                                Scope = BirdBlockScope.Node,
                                Kind = BirdBlockKind.Defines,
                                Order = 10,
                                Sha256 = hash,
                                Size = content.LongLength
                            }
                        ]
                    },
                    Resources = new DesiredResources(),
                    Blobs = new Dictionary<string, byte[]> { [hash] = content }
                };

                var operation = await coordinator.ApplyAsync(manifest, "admin", TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, operation.State);
                Assert.Equal(1, operation.Result?.State?.CurrentGeneration);

                var state = store.LoadState();
                Assert.NotNull(state);
                Assert.Equal(1, state.CurrentGeneration);
                Assert.Single(state.Blocks);
                Assert.NotNull(store.LoadGeneration(1));
                var generated = await coordinator.GetGeneratedBirdConfigAsync(TestContext.Current.CancellationToken);
                Assert.False(string.IsNullOrWhiteSpace(generated.Content));
                Assert.False(string.IsNullOrWhiteSpace(generated.Sha256));
                var drifted = await coordinator.GetStateWithDriftAsync(TestContext.Current.CancellationToken);
                Assert.NotNull(drifted);
                Assert.NotEmpty(drifted.Drift);
                await coordinator.DisposeAsync();
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task ReconcileRepairsMissingBirdFile()
        {
            var root = CreateTempDirectory();
            try
            {
                var configuration = CreateConfiguration(root, birdEnabled: true);
                var store = new StateStore(root);
                var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    new NoopProcessRunner(),
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);
                var content = System.Text.Encoding.UTF8.GetBytes("define OWNIP = 172.22.137.97;\n");
                var hash = ContentHash.Sha256Hex(content);
                var manifest = new ApplyManifest
                {
                    NodeName = "cn1",
                    BaseGeneration = 0,
                    RequestId = Guid.NewGuid().ToString("N"),
                    Bird = new BirdDesiredState
                    {
                        Blocks =
                        [
                            new BirdBlockDescriptor
                            {
                                Id = "node.id",
                                Scope = BirdBlockScope.Node,
                                Kind = BirdBlockKind.Defines,
                                Order = 10,
                                Sha256 = hash,
                                Size = content.LongLength
                            }
                        ]
                    },
                    Resources = new DesiredResources(),
                    Blobs = new Dictionary<string, byte[]> { [hash] = content }
                };

                var operation = await coordinator.ApplyAsync(manifest, "admin", TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, operation.State);
                var blockPath = Path.Combine(root, "bird", "blocks", "nodes", "cn1", "node.id.conf");
                Assert.True(File.Exists(blockPath));
                File.Delete(blockPath);
                var drift = await coordinator.GetStateWithDriftAsync(TestContext.Current.CancellationToken);
                Assert.NotNull(drift);
                Assert.NotEmpty(drift.Drift);

                var repaired = await coordinator.ReconcileAsync("test", TestContext.Current.CancellationToken);
                Assert.True(repaired);
                Assert.True(File.Exists(blockPath));
                var after = await coordinator.GetStateWithDriftAsync(TestContext.Current.CancellationToken);
                Assert.NotNull(after);
                Assert.Empty(after.Drift);
                Assert.NotNull(after.LastReconciledAt);
                await coordinator.DisposeAsync();
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task NoOpApplyDoesNotCreateGeneration()
        {
            var root = CreateTempDirectory();
            try
            {
                var configuration = CreateConfiguration(root);
                var store = new StateStore(root);
                var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    new NoopProcessRunner(),
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);
                var manifest = new ApplyManifest
                {
                    NodeName = "cn1",
                    BaseGeneration = 0,
                    RequestId = Guid.NewGuid().ToString("N"),
                    Bird = new BirdDesiredState(),
                    Resources = new DesiredResources()
                };

                var operation = await coordinator.ApplyAsync(manifest, "admin", TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, operation.State);
                Assert.False(operation.Result?.Changed);
                Assert.Null(store.LoadState());
                await coordinator.DisposeAsync();
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task ApplyReloadsBirdWhenOnlyBlockContentChanges()
        {
            var root = CreateTempDirectory();
            try
            {
                var configuration = CreateConfiguration(root, birdEnabled: true);
                var store = new StateStore(root);
                var runner = new RecordingProcessRunner();
                var time = new TestTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
                var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    runner,
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance,
                    time);

                var first = await coordinator.ApplyAsync(
                    CreateManifest(0, "define OWNIP = 172.22.137.97;\n"),
                    "admin",
                    TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, first.State);
                Assert.Equal(1, CountReloads(runner, configuration.Bird.Ctl));
                var firstReload = store.LoadState()?.LastBirdReloadAt;
                Assert.NotNull(firstReload);

                time.SetUtcNow(time.GetUtcNow().AddMinutes(1));
                var secondManifest = CreateManifest(1, "define OWNIP = 172.22.137.98;\n");

                // Changing block content does not alter the bird.conf include list, so only the
                // block list changes; Bird still has to re-read the include file.
                var plan = coordinator.Plan(secondManifest);
                Assert.Equal(1, plan.BlocksChanged);
                Assert.False(plan.BirdConfChanged);

                var second = await coordinator.ApplyAsync(
                    secondManifest,
                    "admin",
                    TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, second.State);
                Assert.Equal(2, CountReloads(runner, configuration.Bird.Ctl));

                var state = store.LoadState();
                Assert.NotNull(state);
                Assert.Equal(2, state.CurrentGeneration);
                Assert.NotNull(state.LastBirdReloadAt);
                Assert.Equal(time.GetUtcNow(), state.LastBirdReloadAt.Value);
                Assert.True(state.LastBirdReloadAt.Value > firstReload!.Value);
                await coordinator.DisposeAsync();
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static ApplyManifest CreateManifest(long baseGeneration, string blockContent)
        {
            var content = System.Text.Encoding.UTF8.GetBytes(blockContent);
            var hash = ContentHash.Sha256Hex(content);
            return new ApplyManifest
            {
                NodeName = "cn1",
                BaseGeneration = baseGeneration,
                RequestId = Guid.NewGuid().ToString("N"),
                Bird = new BirdDesiredState
                {
                    Blocks =
                    [
                        new BirdBlockDescriptor
                        {
                            Id = "node.id",
                            Scope = BirdBlockScope.Node,
                            Kind = BirdBlockKind.Defines,
                            Order = 10,
                            Sha256 = hash,
                            Size = content.LongLength
                        }
                    ]
                },
                Resources = new DesiredResources(),
                Blobs = new Dictionary<string, byte[]> { [hash] = content }
            };
        }

        private static int CountReloads(RecordingProcessRunner runner, string birdCtl)
        {
            return runner.Calls.Count(call =>
                string.Equals(call.FileName, birdCtl, StringComparison.Ordinal) &&
                call.Arguments.Count > 0 &&
                string.Equals(call.Arguments[0], "configure", StringComparison.Ordinal));
        }

        [Fact]
        public async Task ApplyRejectsTunnelThatReferencesAnUnresolvedSecret()
        {
            var root = CreateTempDirectory();
            try
            {
                var configuration = CreateConfiguration(root);
                var store = new StateStore(root);
                await using var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    new NoopProcessRunner(),
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);

                var manifest = new ApplyManifest
                {
                    NodeName = "cn1",
                    BaseGeneration = 0,
                    RequestId = Guid.NewGuid().ToString("N"),
                    Resources = new DesiredResources
                    {
                        Tunnels = [WireGuardTunnel("wg0-key")]
                    }
                };

                var exception = await Assert.ThrowsAsync<ApplyException>(
                    () => coordinator.ApplyAsync(manifest, "admin", TestContext.Current.CancellationToken));

                Assert.Equal("missing_secret", exception.Code);
                Assert.Null(store.LoadState());
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task ApplyWritesDeclaredSecretsAndPrunesUnreferencedOnes()
        {
            const string value = "c2VjcmV0LXZhbHVlLWZvci13ZzA=";
            var root = CreateTempDirectory();
            try
            {
                var configuration = CreateConfiguration(root);
                var store = new StateStore(root);
                await using var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    new NoopProcessRunner(),
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);

                var blockContent = System.Text.Encoding.UTF8.GetBytes("define OWNIP = 172.22.137.97;\n");
                var blockHash = ContentHash.Sha256Hex(blockContent);
                var block = new BirdBlockDescriptor
                {
                    Id = "node.id",
                    Scope = BirdBlockScope.Node,
                    Kind = BirdBlockKind.Defines,
                    Order = 10,
                    Sha256 = blockHash,
                    Size = blockContent.LongLength
                };
                var first = new ApplyManifest
                {
                    NodeName = "cn1",
                    BaseGeneration = 0,
                    RequestId = Guid.NewGuid().ToString("N"),
                    Bird = new BirdDesiredState { Blocks = [block] },
                    Resources = new DesiredResources
                    {
                        Secrets =
                        [
                            new SecretDescriptor
                            {
                                Id = "wg0-key",
                                Label = "wg0-key",
                                Sha256 = ContentHash.Sha256Hex(value)
                            }
                        ]
                    },
                    Blobs = new Dictionary<string, byte[]> { [blockHash] = blockContent },
                    SecretValues = new Dictionary<string, string>(StringComparer.Ordinal) { ["wg0-key"] = value }
                };

                var firstOperation = await coordinator.ApplyAsync(first, "admin", TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, firstOperation.State);
                Assert.True(store.HasSecret("wg0-key"));

                var second = new ApplyManifest
                {
                    NodeName = "cn1",
                    BaseGeneration = 1,
                    RequestId = Guid.NewGuid().ToString("N"),
                    Bird = new BirdDesiredState { Blocks = [block] },
                    Resources = new DesiredResources(),
                    Blobs = new Dictionary<string, byte[]> { [blockHash] = blockContent }
                };

                var secondOperation = await coordinator.ApplyAsync(second, "admin", TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, secondOperation.State);
                Assert.False(store.HasSecret("wg0-key"));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task ManualReconcileRecordsHistoryAndAudit()
        {
            var root = CreateTempDirectory();
            try
            {
                var configuration = CreateConfiguration(root, birdEnabled: true);
                var store = new StateStore(root);
                await using var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    new NoopProcessRunner(),
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);

                var content = System.Text.Encoding.UTF8.GetBytes("define OWNIP = 172.22.137.97;\n");
                var hash = ContentHash.Sha256Hex(content);
                var manifest = new ApplyManifest
                {
                    NodeName = "cn1",
                    BaseGeneration = 0,
                    RequestId = Guid.NewGuid().ToString("N"),
                    Bird = new BirdDesiredState
                    {
                        Blocks =
                        [
                            new BirdBlockDescriptor
                            {
                                Id = "node.id",
                                Scope = BirdBlockScope.Node,
                                Kind = BirdBlockKind.Defines,
                                Order = 10,
                                Sha256 = hash,
                                Size = content.LongLength
                            }
                        ]
                    },
                    Resources = new DesiredResources(),
                    Blobs = new Dictionary<string, byte[]> { [hash] = content }
                };

                var applied = await coordinator.ApplyAsync(manifest, "admin", TestContext.Current.CancellationToken);
                Assert.Equal(OperationState.Succeeded, applied.State);

                // Delete a managed file so the reconcile pass has something to repair and records it.
                var blockPath = Path.Combine(configuration.Bird.Root, "blocks", "nodes", "cn1", "node.id.conf");
                if (File.Exists(blockPath))
                {
                    File.Delete(blockPath);
                }

                var changed = await coordinator.ReconcileAsync("pgp:ADMIN", TestContext.Current.CancellationToken, "req-manual");
                Assert.True(changed);

                var history = new HistoryStore(root).Read(10);
                Assert.Contains(history, static entry => string.Equals(entry.Action, "reconcile", StringComparison.Ordinal));
                var audit = new AuditLog(root);
                var entries = audit.Read(DateTimeOffset.UtcNow, 10);
                Assert.Contains(entries, static entry => string.Equals(entry.Action, "reconcile", StringComparison.Ordinal));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static TunnelDesired WireGuardTunnel(string privateKeyRef)
        {
            return new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                Addresses = ["172.20.0.2/32"],
                WireGuard = new WireGuardSettings
                {
                    ListenPort = 51820,
                    PrivateKeyRef = privateKeyRef,
                    Peers = []
                }
            };
        }

        private static DaemonConfiguration CreateConfiguration(string root, bool birdEnabled = false)
        {
            return new DaemonConfiguration
            {
                NodeName = "cn1",
                Storage = new StorageOptions
                {
                    Root = root,
                    RuntimeDirectory = Path.Combine(root, "run")
                },
                Bird = new BirdOptions
                {
                    Enabled = birdEnabled,
                    Root = Path.Combine(root, "bird")
                },
                Network = new NetworkOptions
                {
                    Backend = "runtime",
                    CommitConfirmSeconds = 120
                }
            };
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private sealed class NoopProcessRunner : IProcessRunner
        {
            public Task<ProcessResult> RunAsync(
                string fileName,
                IReadOnlyList<string> arguments,
                TimeSpan timeout,
                string? workingDirectory,
                CancellationToken cancellationToken)
            {
                return Task.FromResult(new ProcessResult { ExitCode = 0 });
            }
        }

        private sealed class RecordingProcessRunner : IProcessRunner
        {
            public List<(string FileName, IReadOnlyList<string> Arguments)> Calls { get; } = [];

            public Task<ProcessResult> RunAsync(
                string fileName,
                IReadOnlyList<string> arguments,
                TimeSpan timeout,
                string? workingDirectory,
                CancellationToken cancellationToken)
            {
                Calls.Add((fileName, arguments.ToList()));
                return Task.FromResult(new ProcessResult { ExitCode = 0 });
            }
        }

        private sealed class TestTimeProvider : TimeProvider
        {
            private DateTimeOffset _utcNow;

            public TestTimeProvider(DateTimeOffset utcNow)
            {
                _utcNow = utcNow;
            }

            public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

            public override DateTimeOffset GetUtcNow()
            {
                return _utcNow;
            }

            public void SetUtcNow(DateTimeOffset value)
            {
                _utcNow = value;
            }
        }
    }
}
