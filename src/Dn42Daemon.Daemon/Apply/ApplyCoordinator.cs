using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Networking;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.Planning;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Core.Tunnels;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Globalization;

namespace Dn42Daemon.Daemon.Apply
{
    public sealed partial class ApplyCoordinator : IAsyncDisposable
    {
        private readonly DaemonConfiguration _configuration;
        private readonly StateStore _state;
        private readonly HistoryStore _history;
        private readonly AuditLog _audit;
        private readonly IProcessRunner _processRunner;
        private readonly InterfaceManager _interfaces;
        private readonly INetworkPersistenceBackend _persistence;
        private readonly TunnelRegistry _tunnels;
        private readonly CommitConfirmManager _commitConfirm;
        private readonly BirdConfigValidator _validator;
        private readonly BirdReloader _reloader;
        private readonly OperationManager _operations;
        private readonly TimeProvider _time;
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly ConcurrentDictionary<string, PendingApplyContext> _pendingContexts = new(StringComparer.Ordinal);
        private readonly ILogger<ApplyCoordinator> _logger;

        public ApplyCoordinator(
            DaemonConfiguration configuration,
            StateStore state,
            IProcessRunner processRunner,
            OperationManager operations,
            ILogger<ApplyCoordinator> logger,
            TimeProvider? timeProvider = null)
        {
            _configuration = configuration;
            _state = state;
            _processRunner = processRunner;
            _operations = operations;
            _logger = logger;
            _time = timeProvider ?? TimeProvider.System;
            _history = new HistoryStore(configuration.Storage.Root);
            _audit = new AuditLog(configuration.Storage.Root);
            _interfaces = new InterfaceManager(processRunner);
            _persistence = string.Equals(configuration.Network.Backend, "ifupdown", StringComparison.OrdinalIgnoreCase)
                ? new IfupdownBackend(
                    processRunner,
                    new IfupdownOptions
                    {
                        InterfacesDirectory = configuration.Network.InterfacesDirectory,
                        IfUpDownDirectory = configuration.Network.IfUpDirectory,
                        InterfacesFile = configuration.Network.InterfacesFile
                    })
                : new RuntimeOnlyBackend();
            _validator = new BirdConfigValidator(
                processRunner,
                configuration.Bird.Binary,
                TimeSpan.FromSeconds(configuration.Bird.ValidationTimeoutSeconds));
            _reloader = new BirdReloader(
                processRunner,
                configuration.Bird.Ctl,
                TimeSpan.FromSeconds(configuration.Bird.ReloadTimeoutSeconds));

            var tunnelContext = new TunnelContext
            {
                ProcessRunner = processRunner,
                SecretResolver = id => _state.TryGetSecret(id, out var value) ? value : null,
                RuntimeDirectory = Path.Combine(configuration.Storage.RuntimeDirectory, "tunnels"),
                IpBinary = configuration.Tools.IpBinary,
                WgBinary = configuration.Tools.WgBinary,
                CommandTimeout = TimeSpan.FromSeconds(30)
            };
            _tunnels = new TunnelRegistry(tunnelContext);

            var commitStore = new FileCommitConfirmStore(Path.Combine(configuration.Storage.Root, "commit-confirm.json"));
            _commitConfirm = new CommitConfirmManager(
                _time,
                new ProcessRollbackExecutor(processRunner),
                new CommitConfirmOptions
                {
                    Timeout = TimeSpan.FromSeconds(configuration.Network.CommitConfirmSeconds)
                },
                commitStore);
        }

        public OperationManager Operations => _operations;

        public CommitConfirmManager CommitConfirm => _commitConfirm;

        public async Task InitializeAsync(CancellationToken cancellationToken)
        {
            var restore = await _commitConfirm.RestoreAsync(cancellationToken).ConfigureAwait(false);
            if (restore.Pending is not null)
            {
                var id = restore.Pending.OperationId;
                _operations.Update(
                    id,
                    OperationState.AwaitingConfirmation,
                    100,
                    new ApplyResult
                    {
                        OperationId = id,
                        Changed = true,
                        State = _state.LoadState(),
                        Pending = restore.Pending.ToContract()
                    });
            }

            await ReconcileAsync("startup", cancellationToken).ConfigureAwait(false);
        }

        public async Task<bool> ReconcileAsync(
            string actor,
            CancellationToken cancellationToken,
            string? requestId = null)
        {
            if (_commitConfirm.Pending is not null)
            {
                return false;
            }

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var state = await GetStateWithDriftAsync(cancellationToken).ConfigureAwait(false);
                if (state is null)
                {
                    return false;
                }

                var changed = false;
                if (_configuration.Bird.Enabled && state.Drift.Count > 0)
                {
                    var files = _state.LoadGenerationFiles(state.CurrentGeneration);
                    if (files.Count > 0)
                    {
                        var configKey = _configuration.Bird.ConfigFile;
                        var birdConf = files.TryGetValue(configKey, out var confBytes)
                            ? System.Text.Encoding.UTF8.GetString(confBytes)
                            : string.Empty;
                        var generated = new BirdGeneratedConfig
                        {
                            Files = new Dictionary<string, byte[]>(files, StringComparer.Ordinal),
                            BirdConf = birdConf,
                            BirdConfHash = ContentHash.Sha256Hex(
                                files.TryGetValue(configKey, out var configBytes) ? configBytes : Array.Empty<byte>())
                        };
                        await BirdConfigApplier.ApplyAsync(_configuration.Bird.Root, generated, cancellationToken)
                            .ConfigureAwait(false);
                        await _reloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
                        changed = true;
                    }
                }

                foreach (var desired in state.Resources.Interfaces)
                {
                    if (!desired.AutoStart || desired.DesiredState == DesiredPresence.Absent)
                    {
                        continue;
                    }

                    try
                    {
                        var context = new InterfaceApplyContext
                        {
                            PreviouslyManagedAddresses = [.. desired.Addresses.Where(static address => address.Owned).Select(static address => address.Cidr)]
                        };
                        var live = await _interfaces.ReadAsync(desired, context, cancellationToken).ConfigureAwait(false);
                        if (!InterfaceMatches(live, desired))
                        {
                            var result = await _interfaces.ApplyAsync(desired, live, context, cancellationToken)
                                .ConfigureAwait(false);
                            changed |= result.Changed;
                        }
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        LogReconcileResourceFailed(_logger, exception, desired.Name);
                    }
                }

                foreach (var desired in state.Resources.Tunnels)
                {
                    if (!desired.AutoStart || desired.DesiredState == DesiredPresence.Absent)
                    {
                        continue;
                    }

                    try
                    {
                        var provider = _tunnels.Get(desired.Kind);
                        var live = await provider.ReadAsync(desired.Name, cancellationToken).ConfigureAwait(false);
                        if (!TunnelMatches(live, desired))
                        {
                            await provider.ApplyAsync(desired, cancellationToken).ConfigureAwait(false);
                            changed = true;
                        }
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        LogReconcileResourceFailed(_logger, exception, desired.Name);
                    }
                }

                if (changed)
                {
                    var persistence = await _persistence.ApplyAsync(
                        state.Resources.Interfaces,
                        PersistenceApplyContext.Default,
                        cancellationToken).ConfigureAwait(false);
                    foreach (var warning in persistence.Warnings)
                    {
                        LogPersistenceWarning(_logger, warning);
                    }

                    var reconciledAt = _time.GetUtcNow();
                    _state.SaveState(CopyState(state, drift: [], reconciledAt: reconciledAt));

                    if (!string.Equals(actor, "reconciler", StringComparison.Ordinal))
                    {
                        RecordManualReconcile(actor, requestId, state, reconciledAt);
                    }
                }

                return changed;
            }
            finally
            {
                _gate.Release();
            }
        }

        private void RecordManualReconcile(
            string actor,
            string? requestId,
            StateSnapshot state,
            DateTimeOffset reconciledAt)
        {
            var operationId = "reconcile-" + reconciledAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            _history.Append(new HistoryEntry
            {
                OperationId = operationId,
                Actor = actor,
                Action = "reconcile",
                Timestamp = reconciledAt,
                Result = "succeeded",
                Generation = state.CurrentGeneration,
                Summary = "Manual reconcile repaired managed drift."
            });
            _audit.Append(new AuditEntry
            {
                Timestamp = reconciledAt,
                Actor = actor,
                AuthMethod = "session",
                RequestId = requestId ?? string.Empty,
                OperationId = operationId,
                NodeName = _configuration.NodeName,
                Action = "reconcile",
                BaseGeneration = state.CurrentGeneration,
                TargetGeneration = state.CurrentGeneration,
                Result = "succeeded"
            });
        }

        private static bool InterfaceMatches(NetworkInterfaceState live, InterfaceDesired desired)
        {
            if (!live.Exists || live.Up != (desired.DesiredState == DesiredPresence.Up))
            {
                return false;
            }

            if (desired.Mtu is { } mtu && live.Mtu != mtu)
            {
                return false;
            }

            foreach (var desiredAddress in desired.Addresses)
            {
                if (!live.Addresses.Contains(desiredAddress.Cidr, StringComparer.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TunnelMatches(TunnelLiveState? live, TunnelDesired desired)
        {
            if (live is null || live.Exists != true || live.Up != (desired.DesiredState == DesiredPresence.Up))
            {
                return false;
            }

            if (desired.Mtu is { } mtu && live.Mtu != mtu)
            {
                return false;
            }

            return desired.Addresses.All(address => live.Addresses.Contains(address, StringComparer.Ordinal));
        }

        private static StateSnapshot CopyState(
            StateSnapshot state,
            List<DriftItem> drift,
            DateTimeOffset? reconciledAt)
        {
            return new StateSnapshot
            {
                NodeName = state.NodeName,
                CurrentGeneration = state.CurrentGeneration,
                CurrentGenerationId = state.CurrentGenerationId,
                Blocks = state.Blocks,
                Assets = state.Assets,
                Resources = state.Resources,
                GeneratedBirdConfHash = state.GeneratedBirdConfHash,
                BirdVersion = state.BirdVersion,
                LastBirdReloadAt = state.LastBirdReloadAt,
                LastReconciledAt = reconciledAt ?? state.LastReconciledAt,
                Pending = state.Pending,
                Drift = drift,
                LastApply = state.LastApply
            };
        }

        public PlanResult Plan(ApplyManifest manifest)
        {
            ArgumentNullException.ThrowIfNull(manifest);
            var current = _state.LoadState();
            ValidateManifest(manifest, current);
            var resolver = new Func<string, byte[]?>(hash =>
                _state.TryGetBlob(hash, out var content)
                    ? content
                    : manifest.Blobs.TryGetValue(hash, out var provided) ? provided : null);
            return DesiredStatePlanner.Plan(
                current,
                manifest,
                resolver,
                _configuration.Bird.Root,
                _configuration.Bird.ConfigFile);
        }

        public async Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(manifest);
            ValidateManifest(manifest, _state.LoadState());
            var blobs = MergeBlobs(manifest, requireAll: true);
            var production = Generate(manifest, blobs, _configuration.Bird.Root);
            if (!_configuration.Bird.Enabled)
            {
                return new ValidateResponse
                {
                    Valid = true,
                    GeneratedBirdConfHash = production.BirdConfHash,
                    Messages = [new ValidationMessage { Severity = "warning", Message = "Bird validation is disabled." }]
                };
            }

            var validation = await _validator.ValidateAsync(
                root => Generate(manifest, blobs, root),
                cancellationToken).ConfigureAwait(false);

            var messages = new List<ValidationMessage>();
            if (!validation.Success)
            {
                foreach (var line in SplitDiagnostics(validation.StandardError, validation.StandardOutput))
                {
                    messages.Add(new ValidationMessage { Severity = "error", Message = line, Target = _configuration.Bird.Root });
                }
            }

            return new ValidateResponse
            {
                Valid = validation.Success,
                GeneratedBirdConfHash = production.BirdConfHash,
                Messages = messages
            };
        }

        public async Task<OperationSnapshot> ApplyAsync(
            ApplyManifest manifest,
            string actor,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(manifest);
            var operationId = Guid.NewGuid().ToString("N");
            LogApplyStarted(_logger, operationId, manifest.NodeName, actor);
            _operations.Create(operationId, OperationState.Queued);
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            List<InterfaceApplyResult>? interfaceResults = null;
            PersistenceSnapshot? persistenceSnapshot = null;
            try
            {
                var current = _state.LoadState();
                ValidateManifest(manifest, current);
                if (_commitConfirm.Pending is not null)
                {
                    throw new ApplyException(
                        "pending_confirmation",
                        "Another network change is awaiting confirmation.");
                }

                var blobs = MergeBlobs(manifest, requireAll: true);
                foreach (var content in blobs.Values)
                {
                    _state.PutBlob(content);
                }

                var plan = DesiredStatePlanner.Plan(
                    current,
                    manifest,
                    hash => blobs.TryGetValue(hash, out var content) ? content : null,
                    _configuration.Bird.Root,
                    _configuration.Bird.ConfigFile);

                if (!plan.Changed)
                {
                    var unchangedState = current ?? CreateEmptyState();
                    var unchanged = new ApplyResult
                    {
                        OperationId = operationId,
                        Changed = false,
                        State = unchangedState
                    };
                    _operations.Update(operationId, OperationState.Succeeded, 100, unchanged);
                    LogApplyCompleted(_logger, operationId, false);
                    return _operations.Get(operationId)!;
                }

                // Block content changes keep the generated bird.conf include list identical, but Bird
                // must still re-read the include files, so any block change needs a reload too.
                var birdReloadNeeded = plan.BirdConfChanged || plan.BlocksChanged > 0;

                _operations.Update(operationId, OperationState.Validating, 10);
                var production = Generate(manifest, blobs, _configuration.Bird.Root);
                if (_configuration.Bird.Enabled)
                {
                    var validation = await _validator.ValidateAsync(
                        root => Generate(manifest, blobs, root),
                        cancellationToken).ConfigureAwait(false);
                    if (!validation.Success)
                    {
                        var diagnostic = string.Join(" | ", SplitDiagnostics(validation.StandardError, validation.StandardOutput));
                        throw new ApplyException("validation_failed", "Bird configuration validation failed: " + diagnostic);
                    }
                }

                _operations.Update(operationId, OperationState.Applying, 30);
                WriteSecrets(manifest);
                interfaceResults = await ApplyInterfacesAsync(current, manifest, cancellationToken).ConfigureAwait(false);
                var persistenceResult = await _persistence.ApplyAsync(
                    manifest.Resources.Interfaces,
                    PersistenceApplyContext.Default,
                    cancellationToken).ConfigureAwait(false);
                persistenceSnapshot = persistenceResult.Snapshot;
                if (persistenceResult.Warnings.Count > 0)
                {
                    foreach (var warning in persistenceResult.Warnings)
                    {
                        LogPersistenceWarning(_logger, warning);
                    }
                }

                await ApplyTunnelsAsync(manifest, cancellationToken).ConfigureAwait(false);

                BirdGeneratedConfig? previousBird = null;
                if (_configuration.Bird.Enabled && current is not null)
                {
                    var previousFiles = _state.LoadGenerationFiles(current.CurrentGeneration);
                    if (previousFiles.Count > 0)
                    {
                        var configKey = _configuration.Bird.ConfigFile;
                        previousBird = new BirdGeneratedConfig
                        {
                            Files = new Dictionary<string, byte[]>(previousFiles, StringComparer.Ordinal),
                            BirdConf = previousFiles.TryGetValue(configKey, out var previousConf)
                                ? System.Text.Encoding.UTF8.GetString(previousConf)
                                : string.Empty,
                            BirdConfHash = ContentHash.Sha256Hex(
                                previousFiles.TryGetValue(configKey, out var previousConfBytes)
                                    ? previousConfBytes
                                    : Array.Empty<byte>())
                        };
                    }
                }

                if (_configuration.Bird.Enabled)
                {
                    try
                    {
                        await BirdConfigApplier.ApplyAsync(_configuration.Bird.Root, production, cancellationToken).ConfigureAwait(false);
                        if (birdReloadNeeded)
                        {
                            await _reloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                    catch (BirdConfigurationException)
                    {
                        if (previousBird is not null)
                        {
                            await RestoreBirdAsync(previousBird, CancellationToken.None).ConfigureAwait(false);
                        }

                        throw;
                    }
                }

                await DeleteObsoleteTunnelsAsync(current, manifest, cancellationToken).ConfigureAwait(false);
                await DeleteObsoleteInterfacesAsync(current, manifest, cancellationToken).ConfigureAwait(false);

                var now = _time.GetUtcNow();
                var generation = (current?.CurrentGeneration ?? 0) + 1;
                var generationId = Guid.NewGuid().ToString("N");
                var record = new GenerationRecord
                {
                    Generation = generation,
                    GenerationId = generationId,
                    CreatedAt = now,
                    Actor = actor,
                    BirdConfHash = production.BirdConfHash,
                    Blocks = [.. manifest.Bird.Blocks],
                    Assets = [.. manifest.Bird.Assets],
                    DisabledGlobalBlockIds = [.. manifest.Bird.DisabledGlobalBlockIds],
                    Resources = manifest.Resources
                };
                _state.SaveGeneration(record, production.Files);

                PendingConfirmation? pending = null;
                if (plan.RequiresConfirmation && interfaceResults.Exists(static result => result.Changed))
                {
                    var snapshot = NetworkSnapshot.FromChangeSets(operationId, now, interfaceResults);
                    var timeout = TimeSpan.FromSeconds(
                        manifest.Options.CommitConfirmSeconds ?? _configuration.Network.CommitConfirmSeconds);
                    var pendingCommit = await _commitConfirm.ArmAsync(
                        operationId,
                        snapshot,
                        timeout,
                        "network interface changes",
                        cancellationToken).ConfigureAwait(false);
                    pending = pendingCommit.ToContract();
                    _pendingContexts[operationId] = new PendingApplyContext(current, previousBird, persistenceSnapshot);
                    _ = TrackCommitTimeoutAsync(operationId);
                }

                var newState = new StateSnapshot
                {
                    NodeName = _configuration.NodeName,
                    CurrentGeneration = generation,
                    CurrentGenerationId = generationId,
                    Blocks = [.. manifest.Bird.Blocks],
                    Assets = [.. manifest.Bird.Assets],
                    Resources = manifest.Resources,
                    GeneratedBirdConfHash = production.BirdConfHash,
                    BirdVersion = current?.BirdVersion,
                    LastBirdReloadAt = _configuration.Bird.Enabled && birdReloadNeeded ? now : current?.LastBirdReloadAt,
                    Pending = pending,
                    Drift = [],
                    LastApply = new LastApplySummary
                    {
                        OperationId = operationId,
                        Actor = actor,
                        AppliedAt = now,
                        Changed = true,
                        Result = pending is null ? "succeeded" : "awaiting_confirmation"
                    }
                };
                _state.SaveState(newState);
                PruneSecrets(manifest, current);
                _state.PruneGenerations(_configuration.Storage.KeepGenerations, newState.CurrentGeneration);
                _history.Append(new HistoryEntry
                {
                    OperationId = operationId,
                    Actor = actor,
                    Action = "apply",
                    Timestamp = now,
                    Result = pending is null ? "succeeded" : "awaiting_confirmation",
                    Generation = generation,
                    Summary = $"{manifest.Bird.Blocks.Count} blocks, {manifest.Resources.Interfaces.Count} interfaces, {manifest.Resources.Tunnels.Count} tunnels"
                });
                _audit.Append(new AuditEntry
                {
                    Timestamp = now,
                    Actor = actor,
                    AuthMethod = "session",
                    RequestId = manifest.RequestId,
                    OperationId = operationId,
                    NodeName = _configuration.NodeName,
                    Action = "apply",
                    BaseGeneration = current?.CurrentGeneration ?? 0,
                    TargetGeneration = generation,
                    ChangedFiles = manifest.Bird.Blocks.Count + manifest.Bird.Assets.Count,
                    ChangedResources = manifest.Resources.Interfaces.Count + manifest.Resources.Tunnels.Count,
                    Result = pending is null ? "succeeded" : "awaiting_confirmation"
                });

                var result = new ApplyResult
                {
                    OperationId = operationId,
                    Changed = true,
                    State = newState,
                    Pending = pending
                };
                _operations.Update(
                    operationId,
                    pending is null ? OperationState.Succeeded : OperationState.AwaitingConfirmation,
                    100,
                    result);
                LogApplyCompleted(_logger, operationId, true);
                return _operations.Get(operationId)!;
            }
            catch (Exception exception)
            {
                if (persistenceSnapshot is not null)
                {
                    try
                    {
                        await _persistence.RollbackAsync(persistenceSnapshot, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception rollbackException)
                    {
                        LogPersistenceRollbackFailed(_logger, rollbackException);
                    }
                }

                if (interfaceResults is not null && interfaceResults.Count > 0)
                {
                    await TryRollbackInterfacesAsync(interfaceResults, CancellationToken.None).ConfigureAwait(false);
                }

                LogApplyFailed(_logger, exception, operationId);
                _operations.Update(operationId, OperationState.Failed, 100, error: exception.Message);
                throw;
            }
            finally
            {
                _gate.Release();
            }
        }

        public Task<StateSnapshot?> GetStateWithDriftAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = _state.LoadState();
            if (state is null)
            {
                return Task.FromResult<StateSnapshot?>(null);
            }

            var drift = new List<DriftItem>();
            foreach (var block in state.Blocks)
            {
                var relative = BirdConfigPaths.GetBlockRelativePath(block.Scope, _configuration.NodeName, block.Id);
                var path = BirdConfigPaths.ToAbsolutePath(_configuration.Bird.Root, relative);
                if (!File.Exists(path))
                {
                    drift.Add(new DriftItem
                    {
                        Kind = "missing_file",
                        Target = relative,
                        Detail = "Managed Bird block file is missing."
                    });
                    continue;
                }

                var actual = ContentHash.Sha256Hex(File.ReadAllBytes(path));
                if (!string.Equals(actual, block.Sha256, StringComparison.Ordinal))
                {
                    drift.Add(new DriftItem
                    {
                        Kind = "changed_file",
                        Target = relative,
                        Detail = "Managed Bird block content differs from the applied generation."
                    });
                }
            }

            foreach (var asset in state.Assets)
            {
                var relative = BirdConfigPaths.GetAssetRelativePath(asset.Path);
                var path = BirdConfigPaths.ToAbsolutePath(_configuration.Bird.Root, relative);
                if (!File.Exists(path))
                {
                    drift.Add(new DriftItem
                    {
                        Kind = "missing_file",
                        Target = relative,
                        Detail = "Managed Bird asset is missing."
                    });
                    continue;
                }

                var actual = ContentHash.Sha256Hex(File.ReadAllBytes(path));
                if (!string.Equals(actual, asset.Sha256, StringComparison.Ordinal))
                {
                    drift.Add(new DriftItem
                    {
                        Kind = "changed_file",
                        Target = relative,
                        Detail = "Managed Bird asset content differs from the applied generation."
                    });
                }
            }

            var configPath = BirdConfigPaths.ToAbsolutePath(
                _configuration.Bird.Root,
                BirdConfigPaths.GetBirdConfRelativePath(_configuration.Bird.ConfigFile));
            if (!File.Exists(configPath))
            {
                drift.Add(new DriftItem
                {
                    Kind = "missing_file",
                    Target = _configuration.Bird.ConfigFile,
                    Detail = "Generated bird.conf is missing."
                });
            }
            else
            {
                var actual = ContentHash.Sha256Hex(File.ReadAllBytes(configPath));
                if (!string.Equals(actual, state.GeneratedBirdConfHash, StringComparison.Ordinal))
                {
                    drift.Add(new DriftItem
                    {
                        Kind = "changed_file",
                        Target = _configuration.Bird.ConfigFile,
                        Detail = "Generated bird.conf differs from the applied generation."
                    });
                }
            }

            var snapshot = new StateSnapshot
            {
                NodeName = state.NodeName,
                CurrentGeneration = state.CurrentGeneration,
                CurrentGenerationId = state.CurrentGenerationId,
                Blocks = state.Blocks,
                Assets = state.Assets,
                Resources = state.Resources,
                GeneratedBirdConfHash = state.GeneratedBirdConfHash,
                BirdVersion = state.BirdVersion,
                LastBirdReloadAt = state.LastBirdReloadAt,
                LastReconciledAt = state.LastReconciledAt,
                Pending = state.Pending,
                Drift = drift,
                LastApply = state.LastApply
            };
            return Task.FromResult<StateSnapshot?>(snapshot);
        }

        public Task<GeneratedBirdConfResponse> GetGeneratedBirdConfigAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = _state.LoadState();
            if (state is null)
            {
                return Task.FromResult(new GeneratedBirdConfResponse());
            }

            var record = _state.LoadGeneration(state.CurrentGeneration);
            var disabled = record?.DisabledGlobalBlockIds ?? [];
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var block in state.Blocks)
            {
                if (_state.TryGetBlob(block.Sha256, out var content))
                {
                    blobs[block.Sha256] = content;
                }
            }

            foreach (var asset in state.Assets)
            {
                if (_state.TryGetBlob(asset.Sha256, out var content))
                {
                    blobs[asset.Sha256] = content;
                }
            }

            var generated = BirdConfigGenerator.Generate(
                _configuration.NodeName,
                _configuration.Bird.Root,
                _configuration.Bird.ConfigFile,
                state.Blocks,
                disabled,
                state.Assets,
                blobs);
            return Task.FromResult(new GeneratedBirdConfResponse
            {
                Content = generated.BirdConf,
                Sha256 = generated.BirdConfHash
            });
        }

        public async Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
        {
            var state = _state.LoadState();
            var interfaces = new List<NetworkInterfaceState>();
            var tunnels = new List<TunnelLiveState>();
            if (state is not null)
            {
                foreach (var desired in state.Resources.Interfaces)
                {
                    var live = await _interfaces.ReadAsync(desired, null, cancellationToken).ConfigureAwait(false);
                    interfaces.Add(live);
                }

                foreach (var desired in state.Resources.Tunnels)
                {
                    if (desired.DesiredState == DesiredPresence.Absent)
                    {
                        continue;
                    }

                    var provider = _tunnels.Get(desired.Kind);
                    var live = await provider.ReadAsync(desired.Name, cancellationToken).ConfigureAwait(false);
                    tunnels.Add(live ?? new TunnelLiveState
                    {
                        Name = desired.Name,
                        Kind = desired.Kind,
                        Exists = false
                    });
                }
            }

            return new NetworkStateResponse
            {
                Interfaces = interfaces,
                Tunnels = tunnels
            };
        }

        public async Task<OperationSnapshot> RollbackToGenerationAsync(
            long generation,
            string actor,
            CancellationToken cancellationToken)
        {
            var record = _state.LoadGeneration(generation)
                         ?? throw new ApplyException("generation_not_found", $"Generation {generation} was not found.");
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var block in record.Blocks)
            {
                if (_state.TryGetBlob(block.Sha256, out var content))
                {
                    blobs[block.Sha256] = content;
                }
            }

            foreach (var asset in record.Assets)
            {
                if (_state.TryGetBlob(asset.Sha256, out var content))
                {
                    blobs[asset.Sha256] = content;
                }
            }

            var current = _state.LoadState();
            var manifest = new ApplyManifest
            {
                NodeName = _configuration.NodeName,
                BaseGeneration = current?.CurrentGeneration ?? 0,
                RequestId = Guid.NewGuid().ToString("N"),
                Bird = new BirdDesiredState
                {
                    Blocks = [.. record.Blocks],
                    Assets = [.. record.Assets],
                    DisabledGlobalBlockIds = [.. record.DisabledGlobalBlockIds]
                },
                Resources = record.Resources,
                Blobs = blobs
            };
            return await ApplyAsync(manifest, actor, cancellationToken).ConfigureAwait(false);
        }

        public async Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken)
        {
            var outcome = await _commitConfirm.ConfirmAsync(operationId, cancellationToken).ConfigureAwait(false);
            var operation = _operations.Get(operationId)
                ?? throw new ApplyException("operation_not_found", $"Operation '{operationId}' was not found.");

            if (outcome == CommitConfirmOutcome.Confirmed)
            {
                _pendingContexts.TryRemove(operationId, out _);
                var state = _state.LoadState();
                if (state is not null)
                {
                    _state.SaveState(WithPending(state, null));
                }

                return _operations.Update(operationId, OperationState.Succeeded, 100, operation.Result);
            }

            return _operations.Update(
                operationId,
                outcome == CommitConfirmOutcome.TimedOut ? OperationState.RolledBack : OperationState.Failed,
                100,
                operation.Result,
                _commitConfirm.LastError);
        }

        public async Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken)
        {
            var outcome = await _commitConfirm.CancelAsync(operationId, cancellationToken).ConfigureAwait(false);
            var operation = _operations.Get(operationId)
                ?? throw new ApplyException("operation_not_found", $"Operation '{operationId}' was not found.");

            var context = _pendingContexts.TryRemove(operationId, out var pendingContext) ? pendingContext : null;
            if (context is not null)
            {
                await RestorePendingContextAsync(context, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var state = _state.LoadState();
                if (state is not null)
                {
                    _state.SaveState(WithPending(state, null));
                }
            }

            return _operations.Update(
                operationId,
                outcome == CommitConfirmOutcome.Failed ? OperationState.Failed : OperationState.RolledBack,
                100,
                operation.Result,
                _commitConfirm.LastError);
        }

        public async ValueTask DisposeAsync()
        {
            _commitConfirm.Dispose();
            _gate.Dispose();
            await Task.CompletedTask.ConfigureAwait(false);
        }

        private async Task<List<InterfaceApplyResult>> ApplyInterfacesAsync(
            StateSnapshot? current,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            var results = new List<InterfaceApplyResult>();
            foreach (var desired in manifest.Resources.Interfaces)
            {
                if (desired.DesiredState == DesiredPresence.Absent)
                {
                    continue;
                }

                var previous = current?.Resources.Interfaces.FirstOrDefault(
                    candidate => string.Equals(candidate.Name, desired.Name, StringComparison.Ordinal));
                var context = new InterfaceApplyContext
                {
                    PreviouslyManagedAddresses = previous is null
                        ? []
                        : [.. previous.Addresses.Where(static address => address.Owned).Select(static address => address.Cidr)]
                };
                var live = await _interfaces.ReadAsync(desired, context, cancellationToken).ConfigureAwait(false);
                var result = await _interfaces.ApplyAsync(desired, live, context, cancellationToken).ConfigureAwait(false);
                results.Add(result);
            }

            return results;
        }

        private async Task ApplyTunnelsAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            foreach (var tunnel in manifest.Resources.Tunnels)
            {
                if (tunnel.DesiredState == DesiredPresence.Absent)
                {
                    continue;
                }

                var provider = _tunnels.Get(tunnel.Kind);
                await provider.ApplyAsync(tunnel, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task DeleteObsoleteTunnelsAsync(
            StateSnapshot? current,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            if (current is null)
            {
                return;
            }

            var desiredNames = new HashSet<string>(
                manifest.Resources.Tunnels
                    .Where(static tunnel => tunnel.DesiredState != DesiredPresence.Absent)
                    .Select(static tunnel => tunnel.Name),
                StringComparer.Ordinal);
            foreach (var previous in current.Resources.Tunnels)
            {
                if (desiredNames.Contains(previous.Name))
                {
                    continue;
                }

                var provider = _tunnels.Get(previous.Kind);
                await provider.DeleteAsync(previous.Name, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task RestoreBirdAsync(BirdGeneratedConfig previous, CancellationToken cancellationToken)
        {
            try
            {
                await BirdConfigApplier.ApplyAsync(_configuration.Bird.Root, previous, cancellationToken).ConfigureAwait(false);
                await _reloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogBirdRollbackFailed(_logger, exception);
            }
        }

        private async Task DeleteObsoleteInterfacesAsync(
            StateSnapshot? current,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            if (current is null)
            {
                return;
            }

            var desiredNames = new HashSet<string>(
                manifest.Resources.Interfaces
                    .Where(static iface => iface.DesiredState != DesiredPresence.Absent)
                    .Select(static iface => iface.Name),
                StringComparer.Ordinal);
            foreach (var previous in current.Resources.Interfaces)
            {
                if (desiredNames.Contains(previous.Name))
                {
                    continue;
                }

                var removal = new InterfaceDesired
                {
                    Id = previous.Id,
                    Name = previous.Name,
                    Kind = previous.Kind,
                    DesiredState = DesiredPresence.Absent,
                    AutoStart = false,
                    Addresses = previous.Addresses,
                    Mtu = previous.Mtu
                };
                var context = new InterfaceApplyContext
                {
                    PreviouslyManagedAddresses = [.. previous.Addresses.Where(static address => address.Owned).Select(static address => address.Cidr)]
                };
                var live = await _interfaces.ReadAsync(removal, context, cancellationToken).ConfigureAwait(false);
                await _interfaces.ApplyAsync(removal, live, context, cancellationToken).ConfigureAwait(false);
            }
        }

        private void WriteSecrets(ApplyManifest manifest)
        {
            foreach (var pair in manifest.SecretValues)
            {
                _state.PutSecret(pair.Key, pair.Value);
            }
        }

        private async Task TryRollbackInterfacesAsync(
            IReadOnlyList<InterfaceApplyResult> interfaceResults,
            CancellationToken cancellationToken)
        {
            try
            {
                var commands = interfaceResults
                    .SelectMany(static result => result.Changes.InverseCommands)
                    .ToList();
                if (commands.Count == 0)
                {
                    return;
                }

                var executor = new ProcessRollbackExecutor(_processRunner);
                await executor.ExecuteAsync(commands, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                LogRollbackFailed(_logger, exception);
            }
        }

        private async Task TrackCommitTimeoutAsync(string operationId)
        {
            try
            {
                var outcome = await _commitConfirm.WaitForTimeoutRollbackAsync().ConfigureAwait(false);
                if (outcome is CommitConfirmOutcome.TimedOut or CommitConfirmOutcome.Cancelled)
                {
                    var context = _pendingContexts.TryRemove(operationId, out var pendingContext) ? pendingContext : null;
                    if (context is not null)
                    {
                        await RestorePendingContextAsync(context, CancellationToken.None).ConfigureAwait(false);
                    }
                    else
                    {
                        var state = _state.LoadState();
                        if (state is not null)
                        {
                            _state.SaveState(WithPending(state, null));
                        }
                    }

                    _operations.Update(
                        operationId,
                        outcome == CommitConfirmOutcome.TimedOut ? OperationState.RolledBack : OperationState.RollbackFailed,
                        100,
                        _operations.Get(operationId)?.Result,
                        _commitConfirm.LastError);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task RestorePendingContextAsync(
            PendingApplyContext context,
            CancellationToken cancellationToken)
        {
            if (context.Persistence is not null)
            {
                try
                {
                    await _persistence.RollbackAsync(context.Persistence, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    LogPersistenceRollbackFailed(_logger, exception);
                }
            }

            if (context.PreviousBird is not null)
            {
                await RestoreBirdAsync(context.PreviousBird, cancellationToken).ConfigureAwait(false);
            }

            if (context.PreviousState is not null)
            {
                _state.SaveState(context.PreviousState);
            }
        }

        private static StateSnapshot WithPending(StateSnapshot state, PendingConfirmation? pending)
        {
            return new StateSnapshot
            {
                NodeName = state.NodeName,
                CurrentGeneration = state.CurrentGeneration,
                CurrentGenerationId = state.CurrentGenerationId,
                Blocks = state.Blocks,
                Assets = state.Assets,
                Resources = state.Resources,
                GeneratedBirdConfHash = state.GeneratedBirdConfHash,
                BirdVersion = state.BirdVersion,
                LastBirdReloadAt = state.LastBirdReloadAt,
                LastReconciledAt = state.LastReconciledAt,
                Pending = pending,
                Drift = state.Drift,
                LastApply = state.LastApply
            };
        }

        private Dictionary<string, byte[]> MergeBlobs(ApplyManifest manifest, bool requireAll)
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var pair in manifest.Blobs)
            {
                if (!ContentHash.IsValidSha256Hex(pair.Key) ||
                    !string.Equals(ContentHash.Sha256Hex(pair.Value), pair.Key, StringComparison.Ordinal))
                {
                    throw new ApplyException("invalid_blob", $"Blob '{pair.Key}' has an invalid hash.");
                }

                blobs[pair.Key] = pair.Value;
            }

            foreach (var block in manifest.Bird.Blocks)
            {
                if (blobs.ContainsKey(block.Sha256))
                {
                    continue;
                }

                if (_state.TryGetBlob(block.Sha256, out var content))
                {
                    blobs[block.Sha256] = content;
                }
                else if (requireAll)
                {
                    throw new ApplyException("missing_blob", $"Block '{block.Id}' is missing content blob '{block.Sha256}'.");
                }
            }

            foreach (var asset in manifest.Bird.Assets)
            {
                if (blobs.ContainsKey(asset.Sha256))
                {
                    continue;
                }

                if (_state.TryGetBlob(asset.Sha256, out var content))
                {
                    blobs[asset.Sha256] = content;
                }
                else if (requireAll)
                {
                    throw new ApplyException("missing_blob", $"Asset '{asset.Id}' is missing content blob '{asset.Sha256}'.");
                }
            }

            return blobs;
        }

        private BirdGeneratedConfig Generate(
            ApplyManifest manifest,
            IReadOnlyDictionary<string, byte[]> blobs,
            string birdRoot)
        {
            return BirdConfigGenerator.Generate(
                _configuration.NodeName,
                birdRoot,
                _configuration.Bird.ConfigFile,
                manifest.Bird.Blocks,
                manifest.Bird.DisabledGlobalBlockIds,
                manifest.Bird.Assets,
                blobs);
        }

        private void ValidateManifest(ApplyManifest manifest, StateSnapshot? current)
        {
            if (manifest.SchemaVersion != Contracts.SchemaVersions.Manifest)
            {
                throw new ApplyException("schema_unsupported", $"Unsupported manifest schema version {manifest.SchemaVersion}.");
            }

            if (!string.Equals(manifest.NodeName, _configuration.NodeName, StringComparison.Ordinal))
            {
                throw new ApplyException("node_mismatch", "Manifest node name does not match this daemon.");
            }

            var generation = current?.CurrentGeneration ?? 0;
            if (manifest.BaseGeneration != generation)
            {
                throw new ApplyException(
                    "generation_conflict",
                    $"Base generation {manifest.BaseGeneration} does not match current generation {generation}.");
            }

            if (string.IsNullOrWhiteSpace(manifest.RequestId))
            {
                throw new ApplyException("invalid_manifest", "requestId is required.");
            }

            ValidateSecretReferences(manifest);
        }

        /// <summary>
        /// Rejects manifests whose tunnels reference a secret that is neither declared nor stored on
        /// this node. Running this before interfaces are touched keeps a missing key from turning into
        /// a half-applied operation.
        /// </summary>
        private void ValidateSecretReferences(ApplyManifest manifest)
        {
            var resources = manifest.Resources ?? new DesiredResources();
            var referenced = CollectTunnelSecretReferences(resources.Tunnels);
            if (referenced.Count == 0)
            {
                return;
            }

            var declared = new HashSet<string>(
                resources.Secrets.Select(static item => item.Id),
                StringComparer.Ordinal);
            foreach (var id in referenced.OrderBy(static item => item, StringComparer.Ordinal))
            {
                var stored = _state.HasSecret(id);
                var uploaded = manifest.SecretValues?.ContainsKey(id) == true;
                if (declared.Contains(id))
                {
                    if (stored || uploaded)
                    {
                        continue;
                    }

                    throw new ApplyException(
                        "missing_secret",
                        $"Secret '{id}' is declared for a WireGuard tunnel but no value was supplied and none is stored on this node.");
                }

                if (stored)
                {
                    continue;
                }

                throw new ApplyException(
                    "missing_secret",
                    $"WireGuard tunnel references secret '{id}' which is neither declared nor stored on this node.");
            }
        }

        private static HashSet<string> CollectTunnelSecretReferences(IReadOnlyList<TunnelDesired>? tunnels)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (tunnels is null)
            {
                return ids;
            }

            foreach (var tunnel in tunnels)
            {
                var settings = tunnel.WireGuard;
                if (settings is null)
                {
                    continue;
                }

                if (settings.PrivateKeyRef is { Length: > 0 } privateKeyRef)
                {
                    ids.Add(privateKeyRef);
                }

                foreach (var peer in settings.Peers)
                {
                    if (peer.PresharedKeyRef is { Length: > 0 } presharedKeyRef)
                    {
                        ids.Add(presharedKeyRef);
                    }
                }
            }

            return ids;
        }

        /// <summary>
        /// Removes secret files that the previous state declared and the new manifest no longer keeps.
        /// Secrets still referenced by a desired tunnel are skipped, mirroring the planner.
        /// </summary>
        private void PruneSecrets(ApplyManifest manifest, StateSnapshot? previous)
        {
            var previousSecrets = previous?.Resources?.Secrets;
            if (previousSecrets is null || previousSecrets.Count == 0)
            {
                return;
            }

            var desired = new HashSet<string>(
                (manifest.Resources?.Secrets ?? []).Select(static item => item.Id),
                StringComparer.Ordinal);
            var referenced = CollectTunnelSecretReferences(manifest.Resources?.Tunnels);
            foreach (var secret in previousSecrets)
            {
                if (desired.Contains(secret.Id) || referenced.Contains(secret.Id))
                {
                    continue;
                }

                if (_state.DeleteSecret(secret.Id))
                {
                    LogSecretRemoved(_logger, secret.Id);
                }
            }
        }

        private StateSnapshot CreateEmptyState()
        {
            return new StateSnapshot
            {
                NodeName = _configuration.NodeName,
                CurrentGeneration = 0,
                CurrentGenerationId = string.Empty
            };
        }

        private static IEnumerable<string> SplitDiagnostics(string standardError, string standardOutput)
        {
            var text = string.IsNullOrWhiteSpace(standardError) ? standardOutput : standardError;
            return text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Take(20);
        }

        private sealed class PendingApplyContext
        {
            public PendingApplyContext(
                StateSnapshot? previousState,
                BirdGeneratedConfig? previousBird,
                PersistenceSnapshot? persistence)
            {
                PreviousState = previousState;
                PreviousBird = previousBird;
                Persistence = persistence;
            }

            public StateSnapshot? PreviousState { get; }

            public BirdGeneratedConfig? PreviousBird { get; }

            public PersistenceSnapshot? Persistence { get; }
        }

        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Error,
            Message = "Apply operation {OperationId} failed.")]
        private static partial void LogApplyFailed(ILogger logger, Exception exception, string operationId);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Interface rollback failed.")]
        private static partial void LogRollbackFailed(ILogger logger, Exception exception);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Network persistence warning: {Warning}")]
        private static partial void LogPersistenceWarning(ILogger logger, string warning);

        [LoggerMessage(
            EventId = 6,
            Level = LogLevel.Information,
            Message = "Removed secret {SecretId} because no desired tunnel references it.")]
        private static partial void LogSecretRemoved(ILogger logger, string secretId);

        [LoggerMessage(
            EventId = 4,
            Level = LogLevel.Warning,
            Message = "Network persistence rollback failed.")]
        private static partial void LogPersistenceRollbackFailed(ILogger logger, Exception exception);

        [LoggerMessage(
            EventId = 5,
            Level = LogLevel.Warning,
            Message = "Autostart reconcile failed.")]
        private static partial void LogReconcileFailed(ILogger logger, Exception exception);

        [LoggerMessage(
            EventId = 10,
            Level = LogLevel.Error,
            Message = "Bird configuration rollback failed.")]
        private static partial void LogBirdRollbackFailed(ILogger logger, Exception exception);

        [LoggerMessage(
            EventId = 7,
            Level = LogLevel.Warning,
            Message = "Reconcile failed for resource {Resource}.")]
        private static partial void LogReconcileResourceFailed(ILogger logger, Exception exception, string resource);

        /// <summary>
        /// Logs the start of an apply operation at debug level with locatable context.
        /// </summary>
        /// <param name="logger">The logger used to write the entry.</param>
        /// <param name="operationId">The unique identifier of the apply operation.</param>
        /// <param name="nodeName">The target node name.</param>
        /// <param name="actor">The actor that requested the apply.</param>
        [LoggerMessage(
            EventId = 8,
            Level = LogLevel.Debug,
            Message = "Apply {OperationId} started for node {NodeName} by {Actor}.")]
        private static partial void LogApplyStarted(ILogger logger, string operationId, string nodeName, string actor);

        /// <summary>
        /// Logs the successful completion of an apply operation at debug level.
        /// </summary>
        /// <param name="logger">The logger used to write the entry.</param>
        /// <param name="operationId">The unique identifier of the apply operation.</param>
        /// <param name="changed">Whether the apply modified any resource.</param>
        [LoggerMessage(
            EventId = 9,
            Level = LogLevel.Debug,
            Message = "Apply {OperationId} completed (changed: {Changed}).")]
        private static partial void LogApplyCompleted(ILogger logger, string operationId, bool changed);
    }
}
