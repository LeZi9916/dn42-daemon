using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Contains unit tests for apply coordinator.
/// </summary>
public sealed class ApplyCoordinatorTests
{
    /// <summary>
    /// Apply writes state and generation.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Reconcile repairs missing bird file.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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
            var configPath = Path.Combine(root, "bird", "bird.conf");
            Assert.False(Directory.Exists(Path.Combine(root, "bird", "blocks")));
            Assert.True(store.TryGetBlob(hash, out var originalBlock));
            Assert.Equal(content, originalBlock);
            Assert.True(File.Exists(configPath));
            File.Delete(configPath);
            var drift = await coordinator.GetStateWithDriftAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(drift);
            Assert.NotEmpty(drift.Drift);

            var repaired = await coordinator.ReconcileAsync("test", TestContext.Current.CancellationToken);
            Assert.True(repaired);
            Assert.True(File.Exists(configPath));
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

    /// <summary>
    /// No op apply does not create generation.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Apply reloads bird when only block content changes.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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

            // Changing a block changes the content and hash of the standalone configuration.
            var plan = coordinator.Plan(secondManifest);
            Assert.Equal(1, plan.BlocksChanged);
            Assert.True(plan.BirdConfChanged);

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

    /// <summary>Checks that a historical replay uses persisted source and the archived node include.</summary>
    /// <returns>A task completing after apply, a node-file edit, and rollback.</returns>
    [Fact]
    public async Task RollbackRegeneratesStandaloneConfigFromTheRetainedSources()
    {
        var root = CreateTempDirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var configuration = CreateConfiguration(root, birdEnabled: true);
            var include = Path.Combine(root, "node-input.conf");
            configuration.Bird.AllowedNodeIncludes.Add(include);
            const string nodeLocalSource = "define LOCAL_AS = 64512;\r\n";
            await File.WriteAllTextAsync(include, nodeLocalSource, token);
            var store = new StateStore(root);
            await using var coordinator = new ApplyCoordinator(configuration, store, new NoopProcessRunner(),
                new OperationManager(), NullLogger<ApplyCoordinator>.Instance);
            var firstManifest = CreateManifest(0, $"include \"{include}\";\r\ndefine EFFECTIVE_AS = LOCAL_AS;\r\n");
            var plan = coordinator.Plan(firstManifest);
            var validation = await coordinator.ValidateAsync(firstManifest, token);
            Assert.True(validation.Valid);
            var first = await coordinator.ApplyAsync(firstManifest, "admin", token);
            Assert.Equal(OperationState.Succeeded, first.State);
            var saved = await coordinator.GetGeneratedBirdConfigAsync(token);
            Assert.Equal(plan.GeneratedBirdConfHash, saved.Sha256);
            Assert.Equal(validation.GeneratedBirdConfHash, saved.Sha256);
            Assert.Contains("node-local inputs", saved.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("LOCAL_AS", saved.Content, StringComparison.Ordinal);
            Assert.Equal("bird.conf", Assert.Single(store.LoadGenerationFiles(1).Keys));
            var installed = await File.ReadAllTextAsync(Path.Combine(configuration.Bird.Root, "bird.conf"), token);
            Assert.Contains("define LOCAL_AS = 64512;", installed, StringComparison.Ordinal);
            Assert.DoesNotContain("include", installed, StringComparison.Ordinal);
            Assert.Equal(saved.Sha256, ContentHash.Sha256Hex(installed));
            Assert.DoesNotContain("\r", installed, StringComparison.Ordinal);
            var captured = Assert.Single(store.LoadGenerationIncludes(1));
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(nodeLocalSource), captured.Value);
            var original = Assert.Single(firstManifest.Blobs);
            Assert.True(store.TryGetBlob(original.Key, out var persisted));
            Assert.Equal(original.Value, persisted);

            await File.WriteAllTextAsync(include, "define LOCAL_AS = 64513;\n", token);
            Assert.Equal(saved.Content, (await coordinator.GetGeneratedBirdConfigAsync(token)).Content);
            var next = CreateManifest(1, "define EFFECTIVE_AS = 64514;\n");
            Assert.Equal(OperationState.Succeeded, (await coordinator.ApplyAsync(next, "admin", token)).State);
            File.Delete(include);

            var restored = await coordinator.RollbackToGenerationAsync(1, "admin", token);
            Assert.Equal(OperationState.Succeeded, restored.State);
            var effective = await coordinator.GetGeneratedBirdConfigAsync(token);
            Assert.Equal(saved.Content, effective.Content);
            Assert.Equal(saved.Sha256, effective.Sha256);
            Assert.Equal(installed, await File.ReadAllTextAsync(Path.Combine(configuration.Bird.Root, "bird.conf"), token));
            Assert.False(Directory.Exists(Path.Combine(configuration.Bird.Root, "blocks")));
            Assert.Equal(3, store.LoadState()!.CurrentGeneration);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Creates manifest.
    /// </summary>
    /// <param name="baseGeneration">The base generation.</param>
    /// <param name="blockContent">The block content.</param>
    /// <returns>The computed result.</returns>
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

    /// <summary>
    /// Performs count reloads.
    /// </summary>
    /// <param name="runner">The runner.</param>
    /// <param name="birdCtl">The bird ctl.</param>
    /// <returns>The computed result.</returns>
    private static int CountReloads(RecordingProcessRunner runner, string birdCtl)
    {
        return runner.Calls.Count(call =>
            string.Equals(call.FileName, birdCtl, StringComparison.Ordinal) &&
            call.Arguments.Count > 0 &&
            string.Equals(call.Arguments[^1], "configure", StringComparison.Ordinal));
    }

    /// <summary>
    /// Apply rejects tunnel that references an unresolved secret.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Apply writes declared secrets and prunes unreferenced ones.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Manual reconcile records history and audit.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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
            var blockPath = Path.Combine(configuration.Bird.Root, "bird.conf");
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

    /// <summary>Checks unchanged and changed pushed configurations when a node-local include is involved.</summary>
    /// <returns>The asynchronous apply test.</returns>
    [Fact]
    public async Task UnchangedPushSkipsBirdCommandsUntilItsLocalIncludeChanges()
    {
        var root = CreateTempDirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var configuration = CreateConfiguration(root, birdEnabled: true);
            var include = Path.Combine(root, "node-input.conf");
            configuration.Bird.AllowedNodeIncludes.Add(include);
            await File.WriteAllTextAsync(include, "define LOCAL_AS = 64512;\n", token);
            var content = $"include \"{include}\";\ndefine EFFECTIVE_AS = LOCAL_AS;\n";
            var store = new StateStore(root);
            var runner = new RecordingProcessRunner();
            await using var coordinator = new ApplyCoordinator(
                configuration, store, runner, new OperationManager(), NullLogger<ApplyCoordinator>.Instance);
            var initial = await coordinator.ApplyAsync(CreateManifest(0, content), "admin", token);
            Assert.Equal(OperationState.Succeeded, initial.State);
            var audit = new AuditLog(root);
            var month = store.LoadState()!.LastApply!.AppliedAt;
            var commandCount = runner.Calls.Count;
            var noOpId = Guid.NewGuid().ToString("N");
            var unchanged = await coordinator.ApplyFromApiAsync(
                CreateManifest(1, content), "admin", noOpId, static () => true, token);

            Assert.Equal(OperationState.Succeeded, unchanged.State);
            Assert.False(unchanged.Result?.Changed);
            Assert.Equal(1, unchanged.Result?.State?.CurrentGeneration);
            Assert.Equal(commandCount, runner.Calls.Count);
            Assert.Single(store.ListGenerations());
            Assert.Single(audit.Read(month, 10));
            Assert.Single(Directory.EnumerateFiles(Path.Combine(root, "apply-operations")));

            await File.WriteAllTextAsync(include, "define LOCAL_AS = 64513;\n", token);
            var changed = await coordinator.ApplyFromApiAsync(
                CreateManifest(1, content), "admin", Guid.NewGuid().ToString("N"), static () => true, token);

            Assert.True(changed.Result?.Changed);
            Assert.Equal(2, store.LoadState()?.CurrentGeneration);
            Assert.Equal(2, CountReloads(runner, configuration.Bird.Ctl));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Checks large files in the stored generation tree for exact byte drift.</summary>
    /// <returns>The asynchronous comparison test.</returns>
    [Fact]
    public async Task DriftDetectsChangedAndMissingFilesInAnOlderGenerationTree()
    {
        var root = CreateTempDirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var configuration = CreateConfiguration(root);
            var store = new StateStore(root);
            var content = new byte[(1024 * 1024) + 1];
            var relative = BirdIncludePolicy.SnapshotPrefix + new string('0', 64) + ".conf";
            store.SaveGeneration(new GenerationRecord
            {
                Generation = 1,
                GenerationId = "legacy",
                Actor = "admin",
                BirdConfHash = string.Empty
            }, new Dictionary<string, byte[]> { [relative] = content });
            store.SaveState(new StateSnapshot
            {
                NodeName = "cn1",
                CurrentGeneration = 1,
                CurrentGenerationId = "legacy"
            });
            Assert.Equal(relative, Assert.Single(store.LoadGenerationIncludes(1)).Key);
            var installed = BirdConfigPaths.ToAbsolutePath(configuration.Bird.Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
            await File.WriteAllBytesAsync(installed, content, token);
            await using var coordinator = new ApplyCoordinator(
                configuration, store, new NoopProcessRunner(), new OperationManager(), NullLogger<ApplyCoordinator>.Instance);

            Assert.Empty((await coordinator.GetStateWithDriftAsync(token))!.Drift);

            content[^1] = 1;
            await File.WriteAllBytesAsync(installed, content, token);
            var changed = Assert.Single((await coordinator.GetStateWithDriftAsync(token))!.Drift);
            Assert.Equal("changed_file", changed.Kind);
            Assert.Equal(relative, changed.Target);

            File.Delete(installed);
            var missing = Assert.Single((await coordinator.GetStateWithDriftAsync(token))!.Drift);
            Assert.Equal("missing_file", missing.Kind);
            Assert.Equal(relative, missing.Target);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Checks drift against the installed standalone configuration after node include expansion.</summary>
    /// <returns>A task that completes after verifying drift and repair of the generated file.</returns>
    [Fact]
    public async Task DriftIgnoresDescriptorHashRewrittenByIncludeCapture()
    {
        var root = CreateTempDirectory();
        try
        {
            var token = TestContext.Current.CancellationToken;
            var configuration = CreateConfiguration(root, birdEnabled: true);
            var include = Path.Combine(root, "node-input.conf");
            configuration.Bird.AllowedNodeIncludes.Add(include);
            await File.WriteAllTextAsync(include, "define LOCAL_AS = 64512;\n", token);

            var store = new StateStore(root);
            await using var coordinator = new ApplyCoordinator(
                configuration,
                store,
                new NoopProcessRunner(),
                new OperationManager(),
                NullLogger<ApplyCoordinator>.Instance);
            var manifest = CreateManifest(0, $"include \"{include}\";\ndefine EFFECTIVE_AS = LOCAL_AS;\n");

            var operation = await coordinator.ApplyAsync(manifest, "admin", token);
            Assert.Equal(OperationState.Succeeded, operation.State);
            var state = Assert.IsType<StateSnapshot>(store.LoadState());
            var sourceHash = Assert.Single(manifest.Blobs).Key;
            Assert.Equal(sourceHash, Assert.Single(state.Blocks).Sha256);

            var configPath = Path.Combine(configuration.Bird.Root, configuration.Bird.ConfigFile);
            var installed = await File.ReadAllTextAsync(configPath, token);
            Assert.Contains("define LOCAL_AS = 64512;", installed, StringComparison.Ordinal);
            Assert.NotEqual(sourceHash, ContentHash.Sha256Hex(installed));

            File.Delete(include);
            var drift = Assert.IsType<StateSnapshot>(await coordinator.GetStateWithDriftAsync(token));
            Assert.Empty(drift.Drift);
            Assert.False(await coordinator.ReconcileAsync("test", token));

            File.Delete(configPath);
            var missing = Assert.IsType<StateSnapshot>(await coordinator.GetStateWithDriftAsync(token));
            var missingFile = Assert.Single(missing.Drift);
            Assert.Equal("missing_file", missingFile.Kind);
            Assert.Equal(configuration.Bird.ConfigFile, missingFile.Target);

            Assert.True(await coordinator.ReconcileAsync("test", token));
            Assert.Equal(installed, await File.ReadAllTextAsync(configPath, token));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Verifies drift is computed from the recorded generation tree rather than from the block
    /// descriptor hashes in state.json, so a descriptor hash rewritten outside the daemon
    /// (for example after a node include is embedded) does not raise drift on its own.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DriftFollowsGenerationSnapshotNotDescriptorHash()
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

            var content = System.Text.Encoding.UTF8.GetBytes("protocol rip RIP_LOCAL {}\n");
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
                            Id = "node.peer.local",
                            Scope = BirdBlockScope.Node,
                            Kind = BirdBlockKind.Peer,
                            Order = 330,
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

            // The recorded descriptor hash can diverge from what was deployed (for example after
            // a node include is embedded). Drift must follow the recorded generation, not the
            // manifest descriptors stored in state.json.
            var replaced = ContentHash.Sha256Hex(System.Text.Encoding.UTF8.GetBytes("captured include"));
            var statePath = Path.Combine(store.Root, "state.json");
            var stateText = File.ReadAllText(statePath);
            Assert.Contains(hash, stateText, StringComparison.Ordinal);
            File.WriteAllText(statePath, stateText.Replace(hash, replaced, StringComparison.Ordinal));

            var drift = await coordinator.GetStateWithDriftAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(drift);
            Assert.Empty(drift.Drift);

            var repaired = await coordinator.ReconcileAsync("test", TestContext.Current.CancellationToken);
            Assert.False(repaired);

            var configPath = Path.Combine(configuration.Bird.Root, "bird.conf");
            Assert.True(File.Exists(configPath));
            File.Delete(configPath);
            var missing = await coordinator.GetStateWithDriftAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(missing);
            Assert.Contains(missing.Drift, static item => string.Equals(item.Kind, "missing_file", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Performs wire guard tunnel.
    /// </summary>
    /// <param name="privateKeyRef">The private key ref.</param>
    /// <returns>The computed result.</returns>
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

    /// <summary>
    /// Creates configuration.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="birdEnabled">The bird enabled.</param>
    /// <returns>The computed result.</returns>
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
                Backend = "runtime-only",
                CommitConfirmSeconds = 120
            }
        };
    }

    /// <summary>
    /// Creates temp directory.
    /// </summary>
    /// <returns>The resulting string.</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Provides the noop process runner implementation used by tests.
    /// </summary>
    private sealed class NoopProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Performs run async.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Provides the recording process runner implementation used by tests.
    /// </summary>
    private sealed class RecordingProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Gets the calls.
        /// </summary>
        public List<(string FileName, IReadOnlyList<string> Arguments)> Calls { get; } = [];

        /// <summary>
        /// Performs run async.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Provides the test time provider implementation used by tests.
    /// </summary>
    private sealed class TestTimeProvider : TimeProvider
    {
        /// <summary>
        /// Stores the _utcNow value used by tests.
        /// </summary>
        private DateTimeOffset _utcNow;

        /// <summary>
        /// Initializes a new instance of the TestTimeProvider class.
        /// </summary>
        /// <param name="utcNow">The utc now.</param>
        public TestTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        /// <summary>
        /// Gets the local time zone.
        /// </summary>
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        /// <summary>
        /// Gets the current coordinated universal time.
        /// </summary>
        /// <returns>The computed result.</returns>
        public override DateTimeOffset GetUtcNow()
        {
            return _utcNow;
        }

        /// <summary>
        /// Sets utc now.
        /// </summary>
        /// <param name="value">The value.</param>
        public void SetUtcNow(DateTimeOffset value)
        {
            _utcNow = value;
        }
    }
}
