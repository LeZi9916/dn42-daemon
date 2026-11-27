using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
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
using System.Security.Cryptography;
using System.Text.Json;

namespace Dn42Daemon.Daemon.Apply;

/// <summary>
/// Coordinates planning, validation, application, confirmation, rollback, reconciliation, and
/// state or audit reporting for the local daemon.
/// State-changing operations are serialized so generation and network state remain consistent.
/// </summary>
public sealed partial class ApplyCoordinator : IAsyncDisposable
{
    /// <summary>
    /// Daemon configuration that supplies paths, binary names, limits, and timeouts.
    /// </summary>
    private readonly DaemonConfiguration _configuration;
    /// <summary>
    /// Store for applied state, generations, blobs, and secrets.
    /// </summary>
    private readonly StateStore _state;
    /// <summary>
    /// Store for operation history entries.
    /// </summary>
    private readonly HistoryStore _history;
    /// <summary>
    /// Audit log for apply and reconcile actions.
    /// </summary>
    private readonly AuditLog _audit;
    /// <summary>
    /// Process runner used by network and Bird helper components.
    /// </summary>
    private readonly IProcessRunner _processRunner;
    /// <summary>
    /// Manager for reading and applying interface state.
    /// </summary>
    private readonly InterfaceManager _interfaces;
    /// <summary>
    /// Selected backend for persisting network changes across restarts.
    /// </summary>
    private readonly INetworkPersistenceBackend _persistence;
    /// <summary>
    /// Conventional paths used for backend selection and inactive backend cleanup.
    /// </summary>
    private readonly NetworkBackendPaths _networkPaths;
    /// <summary>
    /// Registry of supported tunnel providers.
    /// </summary>
    private readonly TunnelRegistry _tunnels;
    /// <summary>
    /// Manager for commit-confirm timers and rollback state.
    /// </summary>
    private readonly CommitConfirmManager _commitConfirm;
    /// <summary>
    /// Validator that checks generated Bird configuration before it is applied.
    /// </summary>
    private readonly BirdConfigValidator _validator;
    /// <summary>
    /// Reloader that asks Bird to load the current configuration.
    /// </summary>
    private readonly BirdReloader _reloader;
    /// <summary>
    /// Manager that tracks operation snapshots and progress.
    /// </summary>
    private readonly OperationManager _operations;

    /// <summary>Stores admission and outcomes of SSH API apply operations across restarts.</summary>
    private readonly ApiApplyJournal _apiJournal;
    /// <summary>
    /// Time provider used for generation timestamps and timers.
    /// </summary>
    private readonly TimeProvider _time;
    /// <summary>
    /// Semaphore that serializes state-changing operations.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>
    /// Contexts needed to roll back applies that are awaiting confirmation.
    /// </summary>
    private readonly ConcurrentDictionary<string, PendingApplyContext> _pendingContexts = new(StringComparer.Ordinal);
    /// <summary>
    /// Logger used for apply, reconcile, and rollback diagnostics.
    /// </summary>
    private readonly ILogger<ApplyCoordinator> _logger;

    /// <summary>
    /// Initializes the coordinator and constructs its state, network, and Bird helpers.
    /// The persistence backend is selected from the configured network backend name.
    /// </summary>
    /// <param name="configuration">Daemon configuration that supplies paths, binaries, and timeouts.</param>
    /// <param name="state">Store containing applied state, generations, blobs, and secrets.</param>
    /// <param name="processRunner">Runner used to execute external network and Bird commands.</param>
    /// <param name="operations">Manager that receives operation snapshots.</param>
    /// <param name="logger">Logger used for coordinator diagnostics.</param>
    /// <param name="timeProvider">Optional time provider; the system clock is used when null.</param>
    /// <param name="networkPaths">Optional backend paths, primarily for tests.</param>
    /// <exception cref="ArgumentNullException">A required service or configuration argument is null.</exception>
    public ApplyCoordinator(
        DaemonConfiguration configuration,
        StateStore state,
        IProcessRunner processRunner,
        OperationManager operations,
        ILogger<ApplyCoordinator> logger,
        TimeProvider? timeProvider = null,
        NetworkBackendPaths? networkPaths = null)
    {
        _configuration = configuration;
        _state = state;
        _processRunner = processRunner;
        _operations = operations;
        _apiJournal = new ApiApplyJournal(configuration.Storage.Root);
        _logger = logger;
        _time = timeProvider ?? TimeProvider.System;
        _history = new HistoryStore(configuration.Storage.Root);
        _audit = new AuditLog(configuration.Storage.Root);
        _interfaces = new InterfaceManager(processRunner);
        var defaults = NetworkBackendPaths.Default;
        _networkPaths = networkPaths ?? new NetworkBackendPaths
        {
            IfupdownInterfacesDirectory = string.IsNullOrWhiteSpace(configuration.Network.InterfacesDirectory)
                ? defaults.IfupdownInterfacesDirectory
                : configuration.Network.InterfacesDirectory,
            IfupdownIfUpDirectory = string.IsNullOrWhiteSpace(configuration.Network.IfUpDirectory)
                ? defaults.IfupdownIfUpDirectory
                : configuration.Network.IfUpDirectory
        };
        _persistence = NetworkPersistenceBackendFactory.Create(
            configuration.Network.Backend,
            processRunner,
            new IfupdownOptions
            {
                InterfacesDirectory = _networkPaths.IfupdownInterfacesDirectory,
                IfUpDownDirectory = _networkPaths.IfupdownIfUpDirectory,
                InterfacesFile = string.IsNullOrWhiteSpace(configuration.Network.InterfacesFile)
                    ? _networkPaths.IfupdownInterfacesFile
                    : configuration.Network.InterfacesFile
            },
            _networkPaths);
        LogPersistenceBackendSelected(_logger, _persistence.Name);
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

    /// <summary>
    /// Gets the manager that tracks operation snapshots and progress.
    /// </summary>
    public OperationManager Operations => _operations;

    /// <summary>
    /// Gets the manager that owns commit-confirm timers and rollback state.
    /// </summary>
    public CommitConfirmManager CommitConfirm => _commitConfirm;

    /// <summary>
    /// Restores pending commit-confirm state, refreshes the selected network persistence backend,
    /// and reconciles drift at daemon startup. A restored pending change is represented as an
    /// operation awaiting confirmation.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels restore and reconciliation.</param>
    /// <returns>A task that completes after startup recovery and reconciliation.</returns>
    /// <exception cref="OperationCanceledException">Startup recovery or reconciliation is canceled.</exception>
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        var deployedState = _state.LoadState();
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
            _ = TrackCommitTimeoutAsync(id);
        }
        else if (restore.RolledBackImmediately && deployedState?.Pending is { } expired)
        {
            _state.SaveState(WithPending(deployedState, null));
            UpdateCommitOutcome(expired.OperationId, restore.Outcome ?? CommitConfirmOutcome.Failed);
        }

        await RefreshPersistenceAsync(cancellationToken).ConfigureAwait(false);
        await ReconcileAsync("startup", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Rewrites the current desired state through the selected persistence backend at startup.
    /// This makes a backend switch take effect even when the next pushed manifest would be
    /// unchanged, and repairs missing generated files without touching live interfaces.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the persistence refresh.</param>
    /// <returns>A task that completes when the refresh and inactive backend cleanup finish.</returns>
    private async Task RefreshPersistenceAsync(CancellationToken cancellationToken)
    {
        var state = _state.LoadState();
        if (state is null)
        {
            return;
        }

        try
        {
            var result = await _persistence.ApplyAsync(
                state.Resources.Interfaces,
                PersistenceApplyContext.Default,
                cancellationToken).ConfigureAwait(false);
            foreach (var warning in result.Warnings)
            {
                LogPersistenceWarning(_logger, warning);
            }

            if (_commitConfirm.Pending is null)
            {
                await CleanupInactiveBackendsAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogPersistenceStartupRefreshFailed(_logger, exception);
        }
    }

    /// <summary>
    /// Removes managed files left behind by a backend that is no longer selected.
    /// Failures are logged and do not fail the apply or reconcile operation.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the cleanup.</param>
    /// <returns>A task that completes when cleanup finishes.</returns>
    private async Task CleanupInactiveBackendsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await NetworkBackendCleanup.CleanupInactiveAsync(
                _persistence.Name,
                _networkPaths,
                cancellationToken).ConfigureAwait(false);
            foreach (var warning in result.Warnings)
            {
                LogPersistenceWarning(_logger, warning);
            }

            foreach (var path in result.RemovedFiles)
            {
                LogInactiveBackendFileRemoved(_logger, path);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogInactiveBackendCleanupFailed(_logger, exception);
        }
    }

    /// <summary>
    /// Repairs managed Bird and network drift for the applied generation.
    /// Automatic reconciliation is skipped while another change awaits confirmation.
    /// </summary>
    /// <param name="actor">Actor name recorded for manual reconciliation.</param>
    /// <param name="cancellationToken">Token that cancels the reconcile operation.</param>
    /// <param name="requestId">Optional request identifier recorded in the audit entry for manual reconciliation.</param>
    /// <param name="authorize">Optional authorization check once the mutation gate is acquired.</param>
    /// <exception cref="ApplyException">The account was revoked before repair could start.</exception>
    /// <returns>True when at least one resource was repaired; otherwise false.</returns>
    /// <exception cref="OperationCanceledException">The reconcile operation is canceled.</exception>
    public async Task<bool> ReconcileAsync(
        string actor,
        CancellationToken cancellationToken,
        string? requestId = null,
        Func<bool>? authorize = null)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken = BeginMutation(authorize, cancellationToken);
            var state = await GetStateWithDriftAsync(cancellationToken).ConfigureAwait(false);
            if (state is null || state.Pending is not null || _commitConfirm.Pending is not null)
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
                await CleanupInactiveBackendsAsync(cancellationToken).ConfigureAwait(false);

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

    /// <summary>
    /// Appends history and audit entries for a manual reconciliation that repaired drift.
    /// </summary>
    /// <param name="actor">Authenticated actor that requested reconciliation.</param>
    /// <param name="requestId">Request identifier from the encrypted envelope, or null when unavailable.</param>
    /// <param name="state">State snapshot that was reconciled.</param>
    /// <param name="reconciledAt">Timestamp used for both records.</param>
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
            AuthMethod = actor.StartsWith("ssh:", StringComparison.Ordinal) ? "ssh" : "local",
            RequestId = requestId ?? string.Empty,
            OperationId = operationId,
            NodeName = _configuration.NodeName,
            Action = "reconcile",
            BaseGeneration = state.CurrentGeneration,
            TargetGeneration = state.CurrentGeneration,
            Result = "succeeded"
        });
    }

    /// <summary>
    /// Determines whether a live interface matches its desired presence, administrative state, MTU, and addresses.
    /// </summary>
    /// <param name="live">Observed interface state.</param>
    /// <param name="desired">Desired interface state.</param>
    /// <returns>True when the live interface satisfies the desired state; otherwise false.</returns>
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

    /// <summary>
    /// Determines whether a live tunnel matches its desired presence, administrative state, MTU, and addresses.
    /// </summary>
    /// <param name="live">Observed tunnel state, or null when the tunnel does not exist.</param>
    /// <param name="desired">Desired tunnel state.</param>
    /// <returns>True when the live tunnel satisfies the desired state; otherwise false.</returns>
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

    /// <summary>
    /// Copies a state snapshot while replacing drift and last-reconciled metadata.
    /// </summary>
    /// <param name="state">State snapshot to copy.</param>
    /// <param name="drift">Drift items to attach to the copy.</param>
    /// <param name="reconciledAt">Reconciliation timestamp, or null to retain the existing value.</param>
    /// <returns>New state snapshot with updated reconciliation metadata.</returns>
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

    /// <summary>
    /// Builds a plan comparing a manifest with the currently applied state.
    /// The manifest is validated and blobs may be resolved from the store or the manifest itself.
    /// </summary>
    /// <param name="manifest">Manifest describing desired Bird and network state.</param>
    /// <returns>Plan containing generated changes, drift, and confirmation requirements.</returns>
    /// <exception cref="ApplyException">The manifest is invalid or conflicts with current state.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="manifest"/> is null.</exception>
    public PlanResult Plan(ApplyManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var current = _state.LoadState();
        ValidateManifest(manifest, current, allowDeferredSecrets: true);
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

    /// <summary>
    /// Validates a manifest and its generated Bird configuration without applying changes.
    /// When Bird management is disabled, validation succeeds with a warning message.
    /// </summary>
    /// <param name="manifest">Manifest describing desired Bird and network state.</param>
    /// <param name="cancellationToken">Token that cancels Bird validation.</param>
    /// <returns>Validation result with generated configuration hash and diagnostic messages.</returns>
    /// <exception cref="ApplyException">The manifest is invalid, has invalid blobs, or is missing secrets.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="manifest"/> is null.</exception>
    /// <exception cref="OperationCanceledException">Bird validation is canceled.</exception>
    public async Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ValidateManifest(manifest, _state.LoadState(), allowDeferredSecrets: true);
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

    /// <summary>
    /// Applies a manifest to Bird and managed network resources.
    /// The operation is tracked, guarded by a serialization gate, and rolled back on failure.
    /// Changes that affect physical interfaces may remain pending until explicitly confirmed.
    /// </summary>
    /// <param name="manifest">Manifest describing desired Bird and network state.</param>
    /// <param name="actor">Authenticated actor recorded in history and audit entries.</param>
    /// <param name="cancellationToken">Token that cancels validation and apply steps.</param>
    /// <returns>Snapshot of the completed, pending, or failed operation.</returns>
    /// <exception cref="ApplyException">The manifest is invalid, validation fails, or another change awaits confirmation.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="manifest"/> is null.</exception>
    /// <exception cref="BirdConfigurationException">Bird files cannot be written and the previous configuration cannot be reused.</exception>
    /// <exception cref="OperationCanceledException">The apply operation is canceled.</exception>
    public Task<OperationSnapshot> ApplyAsync(
        ApplyManifest manifest,
        string actor,
        CancellationToken cancellationToken)
    {
        return ApplyCoreAsync(manifest, actor, Guid.NewGuid().ToString("N"), cancellationToken);
    }

    /// <summary>Admits or retrieves a durable apply attempt from the authenticated management API.</summary>
    /// <param name="manifest">Desired BIRD and network state.</param>
    /// <param name="actor">Verified identity submitting the operation.</param>
    /// <param name="operationId">Stable operation identifier supplied by the client.</param>
    /// <param name="authorize">Checks that the SSH account still has write access at admission.</param>
    /// <param name="cancellationToken">Cancels waiting for admission. Accepted operations continue on disconnect.</param>
    /// <returns>The persisted or newly produced operation result.</returns>
    /// <exception cref="ApplyException">The operation ID, authorization or manifest is invalid.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled before admission.</exception>
    public Task<OperationSnapshot> ApplyFromApiAsync(
        ApplyManifest manifest,
        string actor,
        string operationId,
        Func<bool> authorize,
        CancellationToken cancellationToken)
    {
        if (!ApiApplyJournal.IsOperationId(operationId))
        {
            throw new ApplyException("invalid_operation", "A canonical operation ID is required.");
        }

        return ApplyCoreAsync(manifest, actor, operationId, cancellationToken, authorize, persist: true);
    }

    /// <summary>Returns the state of an admitted apply, including outcomes recorded before a restart.</summary>
    /// <param name="operationId">Operation to retrieve.</param>
    /// <param name="actor">Verified identity querying the operation.</param>
    /// <param name="isAdmin">Whether the caller may inspect other accounts' operations.</param>
    /// <returns>The visible operation snapshot, or null if it is unknown or inaccessible.</returns>
    public OperationSnapshot? GetOperation(string? operationId, string actor, bool isAdmin)
    {
        if (string.IsNullOrWhiteSpace(operationId))
        {
            return null;
        }

        var record = _apiJournal.Read(operationId);
        if (record is null)
        {
            return _operations.Get(operationId);
        }

        return isAdmin || string.Equals(record.Actor, actor, StringComparison.Ordinal)
            ? ResolveApiOutcome(record)
            : null;
    }

    /// <summary>Resolves an apply outcome using current progress, the durable result or committed state.</summary>
    /// <param name="record">Durable admission record.</param>
    /// <returns>The best available result for the operation.</returns>
    private OperationSnapshot ResolveApiOutcome(ApiApplyRecord record)
    {
        if ((_operations.Get(record.OperationId) ?? record.Outcome) is { } outcome)
        {
            return outcome;
        }

        var state = _state.LoadState();
        if (state?.LastApply?.OperationId == record.OperationId)
        {
            var awaiting = state.Pending?.OperationId == record.OperationId;
            return new OperationSnapshot
            {
                Id = record.OperationId,
                StartedAt = record.StartedAt,
                Progress = 100,
                State = awaiting ? OperationState.AwaitingConfirmation : OperationState.Succeeded,
                Result = new ApplyResult
                {
                    OperationId = record.OperationId,
                    Changed = true,
                    State = state,
                    Pending = state.Pending
                }
            };
        }

        return new OperationSnapshot
        {
            Id = record.OperationId,
            StartedAt = record.StartedAt,
            State = OperationState.Failed,
            Error = "The daemon stopped before recording an outcome. Inspect the node state before submitting a new operation."
        };
    }

    /// <summary>Checks cancellation and authorization at the boundary where an operation starts.</summary>
    /// <param name="cancellationToken">Token for waiting and pre-admission cancellation.</param>
    /// <param name="authorize">Optional check of the latest SSH account authorization.</param>
    /// <returns>The token used after admission, independent of the SSH channel for API requests.</returns>
    /// <exception cref="ApplyException">The SSH account can no longer make changes.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled before admission.</exception>
    private static CancellationToken BeginMutation(Func<bool>? authorize, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (authorize is null)
        {
            return cancellationToken;
        }

        if (!authorize())
        {
            throw new ApplyException("forbidden", "The SSH account no longer has write access.");
        }

        return CancellationToken.None;
    }

    /// <summary>Executes an apply under the shared mutation gate.</summary>
    /// <param name="manifest">Desired node configuration.</param>
    /// <param name="actor">Verified account or local operator initiating the change.</param>
    /// <param name="operationId">Identifier to record in state and history.</param>
    /// <param name="cancellationToken">Token for waiting or a locally run apply.</param>
    /// <param name="authorize">Optional check of SSH authorization at admission.</param>
    /// <param name="persist">Whether the request needs durable deduplication and outcome tracking.</param>
    /// <returns>The operation snapshot.</returns>
    /// <exception cref="ApplyException">The operation was rejected or failed.</exception>
    private async Task<OperationSnapshot> ApplyCoreAsync(
        ApplyManifest manifest,
        string actor,
        string operationId,
        CancellationToken cancellationToken,
        Func<bool>? authorize = null,
        bool persist = false)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        List<InterfaceApplyResult>? interfaceResults = null;
        PersistenceSnapshot? persistenceSnapshot = null;
        ApiApplyRecord? recordToPersist = null;
        var started = false;
        try
        {
            cancellationToken = BeginMutation(authorize, cancellationToken);
            if (persist)
            {
                var digest = DigestManifest(manifest);
                if (_apiJournal.Read(operationId) is { } existing)
                {
                    if (!string.Equals(existing.Actor, actor, StringComparison.Ordinal) ||
                        !string.Equals(existing.RequestDigest, digest, StringComparison.Ordinal))
                    {
                        throw new ApplyException("operation_conflict", "The operation ID belongs to a different request.");
                    }

                    return ResolveApiOutcome(existing);
                }

                recordToPersist = new ApiApplyRecord
                {
                    OperationId = operationId,
                    Actor = actor,
                    RequestDigest = digest,
                    StartedAt = _time.GetUtcNow()
                };
                _apiJournal.Write(recordToPersist);
            }

            LogApplyStarted(_logger, operationId, manifest.NodeName, actor);
            _operations.Create(operationId, OperationState.Queued);
            started = true;
            var current = _state.LoadState();
            ValidateManifest(manifest, current);
            if (_commitConfirm.Pending is not null || current?.Pending is not null)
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
                var unchangedOutcome = _operations.Update(operationId, OperationState.Succeeded, 100, unchanged);
                PersistApiOutcome(recordToPersist, unchangedOutcome);
                LogApplyCompleted(_logger, operationId, false);
                return unchangedOutcome;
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
                _pendingContexts[operationId] = new PendingApplyContext(
                    current,
                    previousBird,
                    persistenceSnapshot,
                    cleanupInactiveBackends: true);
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
                AuthMethod = actor.StartsWith("ssh:", StringComparison.Ordinal) ? "ssh" : "local",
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
            var outcome = _operations.Update(
                operationId,
                pending is null ? OperationState.Succeeded : OperationState.AwaitingConfirmation,
                100,
                result);
            PersistApiOutcome(recordToPersist, outcome);
            if (pending is null)
            {
                await CleanupInactiveBackendsAsync(cancellationToken).ConfigureAwait(false);
            }

            LogApplyCompleted(_logger, operationId, true);
            return outcome;
        }
        catch (Exception exception) when (started)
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
            var outcome = _operations.Update(operationId, OperationState.Failed, 100,
                error: exception is ApplyException ? exception.Message : "The apply operation failed. See daemon logs.");
            PersistApiOutcome(recordToPersist, outcome);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Hashes a serialized request without retaining its secret-bearing bytes.</summary>
    /// <param name="manifest">Manifest to fingerprint for request deduplication.</param>
    /// <returns>Hexadecimal SHA-256 request digest.</returns>
    private static string DigestManifest(ApplyManifest manifest)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, Dn42JsonContext.Default.ApplyManifest);
        try
        {
            return ContentHash.Sha256Hex(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>Persists an API result after the operation has already completed.</summary>
    /// <param name="record">Durable admission record, if this was an API operation.</param>
    /// <param name="outcome">Current terminal or pending result.</param>
    private void PersistApiOutcome(ApiApplyRecord? record, OperationSnapshot outcome)
    {
        if (record is null)
        {
            return;
        }

        try
        {
            _apiJournal.Write(record with { Outcome = outcome });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogApplyOutcomeWriteFailed(_logger, exception, record.OperationId);
        }
    }

    /// <summary>
    /// Loads the applied state and computes drift for managed Bird files.
    /// Drift entries describe missing or changed blocks, assets, and the generated bird.conf.
    /// </summary>
    /// <param name="cancellationToken">Token checked before state files are read.</param>
    /// <returns>State snapshot with drift, or null when no state has been applied.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled before state is read.</exception>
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

    /// <summary>
    /// Regenerates the effective bird.conf from applied state and stored blocks.
    /// An empty response is returned when no state has been applied.
    /// </summary>
    /// <param name="cancellationToken">Token checked before state is read.</param>
    /// <returns>Generated Bird configuration text and its SHA-256 hash.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled before state is read.</exception>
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

    /// <summary>
    /// Reads the live state of interfaces and tunnels declared in the applied configuration.
    /// </summary>
    /// <param name="cancellationToken">Token passed to interface and tunnel readers.</param>
    /// <returns>Response containing live interface and tunnel states.</returns>
    /// <exception cref="OperationCanceledException">A network read is canceled.</exception>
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

    /// <summary>
    /// Creates an apply operation that restores the Bird and resource state of an older generation.
    /// </summary>
    /// <param name="generation">Generation number to restore.</param>
    /// <param name="actor">Authenticated actor recorded in the new operation.</param>
    /// <param name="cancellationToken">Token passed to the resulting apply operation.</param>
    /// <param name="authorize">Optional authorization check before the apply starts.</param>
    /// <returns>Snapshot of the generated rollback operation.</returns>
    /// <exception cref="ApplyException">The requested generation is not found.</exception>
    /// <exception cref="OperationCanceledException">The rollback operation is canceled.</exception>
    public async Task<OperationSnapshot> RollbackToGenerationAsync(
        long generation,
        string actor,
        CancellationToken cancellationToken,
        Func<bool>? authorize = null)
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
        return await ApplyCoreAsync(manifest, actor, Guid.NewGuid().ToString("N"), cancellationToken, authorize)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Confirms or resolves a pending commit-confirm operation and updates its snapshot.
    /// A timed-out confirmation is recorded as rolled back; other failures are recorded as failed.
    /// </summary>
    /// <param name="operationId">Identifier of the pending operation.</param>
    /// <param name="cancellationToken">Token passed to commit-confirm confirmation.</param>
    /// <param name="authorize">Optional authorization check once the mutation gate is acquired.</param>
    /// <returns>Updated operation snapshot.</returns>
    /// <exception cref="ApplyException">The operation is not found.</exception>
    /// <exception cref="OperationCanceledException">Confirmation is canceled.</exception>
    public Task<OperationSnapshot> ConfirmAsync(
        string operationId, CancellationToken cancellationToken, Func<bool>? authorize = null)
    {
        return CompleteCommitAsync(operationId, rollback: false, authorize, cancellationToken);
    }

    /// <summary>Cancels a pending change and restores its saved state.</summary>
    /// <param name="operationId">Identifier of the pending apply.</param>
    /// <param name="cancellationToken">Token for waiting before the operation starts.</param>
    /// <param name="authorize">Optional authorization check once the mutation gate is acquired.</param>
    /// <returns>The operation snapshot after the rollback.</returns>
    /// <exception cref="ApplyException">The operation is unknown or the caller is unauthorized.</exception>
    public Task<OperationSnapshot> RollbackAsync(
        string operationId, CancellationToken cancellationToken, Func<bool>? authorize = null)
    {
        return CompleteCommitAsync(operationId, rollback: true, authorize, cancellationToken);
    }

    /// <summary>Completes a confirmation or rollback for the matching pending operation.</summary>
    /// <param name="operationId">Pending operation requested by the caller.</param>
    /// <param name="rollback">Whether to roll back instead of confirming.</param>
    /// <param name="cancellationToken">Token that cancels waiting for the mutation gate.</param>
    /// <param name="authorize">Optional SSH authorization check before any state change.</param>
    /// <returns>The known or updated operation snapshot.</returns>
    /// <exception cref="ApplyException">The operation is unknown or the SSH account has been revoked.</exception>
    private async Task<OperationSnapshot> CompleteCommitAsync(
        string operationId, bool rollback, Func<bool>? authorize, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(operationId))
        {
            throw new ApplyException("invalid_operation", "The operation ID is required.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken = BeginMutation(authorize, cancellationToken);
            var operation = GetOperation(operationId, string.Empty, isAdmin: true)
                ?? throw new ApplyException("operation_not_found", "The operation was not found.");
            if (_commitConfirm.Pending?.OperationId != operationId)
            {
                return operation;
            }

            var outcome = rollback
                ? await _commitConfirm.CancelAsync(operationId, cancellationToken).ConfigureAwait(false)
                : await _commitConfirm.ConfirmAsync(operationId, cancellationToken).ConfigureAwait(false);
            if (outcome == CommitConfirmOutcome.NotFound)
            {
                return operation;
            }

            await FinishCommitAsync(operationId, outcome, cancellationToken).ConfigureAwait(false);
            return _operations.Get(operationId)!;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Completes state restoration or confirmation while holding the mutation gate.</summary>
    /// <param name="operationId">The operation whose commit ended.</param>
    /// <param name="outcome">Outcome reported by the commit-confirm manager.</param>
    /// <param name="cancellationToken">Token for post-commit work.</param>
    /// <returns>A task that completes after updating the operation and state.</returns>
    private async Task FinishCommitAsync(
        string operationId, CommitConfirmOutcome outcome, CancellationToken cancellationToken)
    {
        _pendingContexts.TryRemove(operationId, out var pending);
        var state = _state.LoadState();
        if (outcome != CommitConfirmOutcome.Confirmed && pending is not null)
        {
            await RestorePendingContextAsync(pending, cancellationToken).ConfigureAwait(false);
        }
        else if (state?.Pending?.OperationId == operationId)
        {
            _state.SaveState(WithPending(state, null));
        }

        if (outcome == CommitConfirmOutcome.Confirmed && pending?.CleanupInactiveBackends == true)
        {
            await CleanupInactiveBackendsAsync(cancellationToken).ConfigureAwait(false);
        }

        UpdateCommitOutcome(operationId, outcome);
    }

    /// <summary>Updates the in-memory and durable status of a completed commit-confirm operation.</summary>
    /// <param name="operationId">Operation whose confirmation or rollback ended.</param>
    /// <param name="outcome">Result reported by the commit-confirm manager.</param>
    private void UpdateCommitOutcome(string operationId, CommitConfirmOutcome outcome)
    {
        var state = outcome switch
        {
            CommitConfirmOutcome.Confirmed => OperationState.Succeeded,
            CommitConfirmOutcome.Cancelled or CommitConfirmOutcome.TimedOut => OperationState.RolledBack,
            _ => OperationState.RollbackFailed
        };

        var record = _apiJournal.Read(operationId);
        var previous = _operations.Get(operationId)?.Result ?? record?.Outcome?.Result;
        var result = previous is null ? null : new ApplyResult
        {
            OperationId = operationId,
            Changed = previous.Changed,
            State = _state.LoadState()
        };
        var snapshot = _operations.Update(
            operationId,
            state,
            100,
            result,
            state == OperationState.RollbackFailed ? "The rollback failed. See daemon logs." : null);
        PersistApiOutcome(record, snapshot);
    }

    /// <summary>
    /// Disposes the commit-confirm manager and the operation gate.
    /// </summary>
    /// <returns>A value task that completes after coordinator resources are released.</returns>
    public async ValueTask DisposeAsync()
    {
        _commitConfirm.Dispose();
        _gate.Dispose();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    /// Applies all desired interfaces from a manifest and collects per-interface results.
    /// </summary>
    /// <param name="current">Previously applied state, or null for a fresh daemon.</param>
    /// <param name="manifest">Manifest containing desired interfaces.</param>
    /// <param name="cancellationToken">Token passed to interface reads and writes.</param>
    /// <returns>Results for every interface that was applied.</returns>
    /// <exception cref="OperationCanceledException">An interface operation is canceled.</exception>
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

    /// <summary>
    /// Applies all desired tunnels from a manifest using their registered providers.
    /// </summary>
    /// <param name="manifest">Manifest containing desired tunnels.</param>
    /// <param name="cancellationToken">Token passed to tunnel providers.</param>
    /// <returns>A task that completes after all desired tunnels have been applied.</returns>
    /// <exception cref="OperationCanceledException">A tunnel operation is canceled.</exception>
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

    /// <summary>
    /// Deletes tunnels that existed in the previous state but are absent from the new manifest.
    /// </summary>
    /// <param name="current">Previously applied state, or null when there is nothing to delete.</param>
    /// <param name="manifest">Manifest containing the desired tunnel names.</param>
    /// <param name="cancellationToken">Token passed to tunnel deletion.</param>
    /// <returns>A task that completes after obsolete tunnels have been deleted.</returns>
    /// <exception cref="OperationCanceledException">A tunnel deletion is canceled.</exception>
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

    /// <summary>
    /// Restores a previous Bird configuration and reloads Bird.
    /// Restore failures are logged so the original apply error can remain the primary failure.
    /// </summary>
    /// <param name="previous">Previously generated Bird files to restore.</param>
    /// <param name="cancellationToken">Token passed to file restore and reload.</param>
    /// <returns>A task that completes after the restore attempt.</returns>
    /// <exception cref="OperationCanceledException">The restore is canceled.</exception>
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

    /// <summary>
    /// Deletes interfaces that existed in the previous state but are absent from the new manifest.
    /// </summary>
    /// <param name="current">Previously applied state, or null when there is nothing to delete.</param>
    /// <param name="manifest">Manifest containing the desired interface names.</param>
    /// <param name="cancellationToken">Token passed to interface reads and writes.</param>
    /// <returns>A task that completes after obsolete interfaces have been deleted.</returns>
    /// <exception cref="OperationCanceledException">An interface deletion is canceled.</exception>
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

    /// <summary>
    /// Stores all secret values supplied with an apply manifest.
    /// </summary>
    /// <param name="manifest">Manifest containing secret identifiers and values.</param>
    private void WriteSecrets(ApplyManifest manifest)
    {
        foreach (var pair in manifest.SecretValues)
        {
            _state.PutSecret(pair.Key, pair.Value);
        }
    }

    /// <summary>
    /// Executes inverse interface commands after an apply failure.
    /// Rollback failures are logged and do not replace the original apply exception.
    /// </summary>
    /// <param name="interfaceResults">Interface results containing inverse commands.</param>
    /// <param name="cancellationToken">Token passed to the rollback executor.</param>
    /// <returns>A task that completes after the best-effort rollback.</returns>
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

    /// <summary>
    /// Waits for a commit-confirm timeout and restores the saved context when rollback occurs.
    /// The operation snapshot is updated to rolled back or rollback failed as appropriate.
    /// </summary>
    /// <param name="operationId">Identifier of the operation awaiting confirmation.</param>
    /// <returns>A task that completes when confirmation, cancellation, or timeout has been observed.</returns>
    private async Task TrackCommitTimeoutAsync(string operationId)
    {
        try
        {
            var outcome = await _commitConfirm.WaitForTimeoutRollbackAsync().ConfigureAwait(false);
            if (outcome is not (CommitConfirmOutcome.TimedOut or CommitConfirmOutcome.Failed))
            {
                return;
            }

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_pendingContexts.ContainsKey(operationId) || _state.LoadState()?.Pending?.OperationId == operationId)
                {
                    await FinishCommitAsync(operationId, outcome, CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            LogApplyFailed(_logger, exception, operationId);
        }
    }

    /// <summary>
    /// Restores the persistence snapshot, Bird files, and state saved before a pending apply.
    /// </summary>
    /// <param name="context">Saved context from the pending apply.</param>
    /// <param name="cancellationToken">Token passed to persistence and Bird restore.</param>
    /// <returns>A task that completes after all saved context has been restored.</returns>
    /// <exception cref="OperationCanceledException">A restore operation is canceled.</exception>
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

    /// <summary>
    /// Copies a state snapshot while replacing only its pending confirmation value.
    /// </summary>
    /// <param name="state">State snapshot to copy.</param>
    /// <param name="pending">Pending confirmation to attach, or null to clear it.</param>
    /// <returns>New state snapshot with the requested pending confirmation.</returns>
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

    /// <summary>
    /// Combines blobs supplied in the manifest with blobs already stored on the node.
    /// Every supplied blob hash is verified before content is accepted.
    /// </summary>
    /// <param name="manifest">Manifest containing supplied blobs and desired content references.</param>
    /// <param name="requireAll">Whether missing block or asset content should throw instead of being skipped.</param>
    /// <returns>Dictionary of verified content blobs keyed by SHA-256 hash.</returns>
    /// <exception cref="ApplyException">A blob hash is invalid or required content is missing.</exception>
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

    /// <summary>
    /// Generates Bird configuration files from a manifest and verified blobs.
    /// </summary>
    /// <param name="manifest">Manifest containing desired blocks, assets, and disabled global block identifiers.</param>
    /// <param name="blobs">Verified content blobs keyed by SHA-256 hash.</param>
    /// <param name="birdRoot">Bird configuration root used to resolve generated file paths.</param>
    /// <returns>Generated Bird files, bird.conf text, and configuration hash.</returns>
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

    /// <summary>
    /// Checks that a manifest matches the node, schema version, base generation, and request identifier requirements.
    /// </summary>
    /// <param name="manifest">Manifest to validate.</param>
    /// <param name="current">Currently applied state, or null when no state exists.</param>
    /// <exception cref="ApplyException">The manifest schema, node, base generation, or request identifier is invalid.</exception>
    /// <param name="allowDeferredSecrets">Whether preflight can defer declared secret values until apply.</param>
    private void ValidateManifest(ApplyManifest manifest, StateSnapshot? current, bool allowDeferredSecrets = false)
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

        if (manifest.Bird is null || manifest.Resources is null || manifest.Options is null ||
            manifest.Blobs is null || manifest.SecretValues is null)
        {
            throw new ApplyException("invalid_manifest", "The manifest has missing settings or collections.");
        }

        ValidateSecretReferences(manifest, allowDeferredSecrets);
    }

    /// <summary>
    /// Rejects manifests whose tunnels reference a secret that is neither declared nor stored on
    /// this node. Running this before interfaces are touched keeps a missing key from turning into
    /// a half-applied operation.
    /// </summary>
    /// <param name="manifest">Manifest whose tunnel secret references are checked.</param>
    /// <param name="allowDeferredSecrets">Whether a valid descriptor can stand in for a value during preflight.</param>
    /// <exception cref="ApplyException">A referenced secret is neither declared with a value nor already stored.</exception>
    private void ValidateSecretReferences(ApplyManifest manifest, bool allowDeferredSecrets)
    {
        var resources = manifest.Resources ?? new DesiredResources();
        var referenced = CollectTunnelSecretReferences(resources.Tunnels);
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var descriptor in resources.Secrets)
        {
            if (descriptor is null ||
                !PathRules.IsValidBlockId(descriptor.Id) ||
                descriptor.Sha256 is null ||
                !ContentHash.IsValidSha256Hex(descriptor.Sha256) ||
                !declared.TryAdd(descriptor.Id, descriptor.Sha256))
            {
                throw new ApplyException("invalid_manifest", "A secret descriptor is invalid or duplicated.");
            }
        }

        foreach (var (id, value) in manifest.SecretValues)
        {
            if (!declared.TryGetValue(id, out var digest) ||
                string.IsNullOrWhiteSpace(value) ||
                (referenced.Contains(id) && !NetworkRules.IsValidWireGuardKey(value)) ||
                !string.Equals(ContentHash.Sha256Hex(value), digest, StringComparison.Ordinal))
            {
                throw new ApplyException("invalid_manifest", "A submitted secret does not match its declared digest.");
            }
        }

        foreach (var id in referenced.OrderBy(static item => item, StringComparer.Ordinal))
        {
            var stored = _state.TryGetSecret(id, out var storedValue) && NetworkRules.IsValidWireGuardKey(storedValue);
            var uploaded = manifest.SecretValues.ContainsKey(id);
            if (declared.TryGetValue(id, out var expected))
            {
                if (allowDeferredSecrets || uploaded ||
                    (stored && string.Equals(ContentHash.Sha256Hex(storedValue), expected, StringComparison.Ordinal)))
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

    /// <summary>
    /// Collects private-key and preshared-key identifiers referenced by tunnel settings.
    /// </summary>
    /// <param name="tunnels">Desired tunnels to inspect, or null when there are none.</param>
    /// <returns>Set of referenced secret identifiers.</returns>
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
    /// <param name="manifest">New manifest whose desired secrets and tunnels are retained.</param>
    /// <param name="previous">Previously applied state, or null when there is nothing to prune.</param>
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

    /// <summary>
    /// Creates a minimal state snapshot for a daemon that has not applied a configuration yet.
    /// </summary>
    /// <returns>Snapshot with the configured node name and generation zero.</returns>
    private StateSnapshot CreateEmptyState()
    {
        return new StateSnapshot
        {
            NodeName = _configuration.NodeName,
            CurrentGeneration = 0,
            CurrentGenerationId = string.Empty
        };
    }

    /// <summary>
    /// Splits external command output into at most twenty trimmed diagnostic lines.
    /// Standard error takes precedence when it contains content.
    /// </summary>
    /// <param name="standardError">Standard error text from the external command.</param>
    /// <param name="standardOutput">Standard output text from the external command.</param>
    /// <returns>Trimmed diagnostic lines suitable for validation messages.</returns>
    private static IEnumerable<string> SplitDiagnostics(string standardError, string standardOutput)
    {
        var text = string.IsNullOrWhiteSpace(standardError) ? standardOutput : standardError;
        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Take(20);
    }

    /// <summary>
    /// Holds the state needed to undo an apply that is awaiting confirmation.
    /// </summary>
    private sealed class PendingApplyContext
    {
        /// <summary>
        /// Initializes a pending apply context with the state captured before the change.
        /// </summary>
        /// <param name="previousState">Applied state before the pending change, when available.</param>
        /// <param name="previousBird">Previously generated Bird files, when available.</param>
        /// <param name="persistence">Network persistence snapshot, when available.</param>
        /// <param name="cleanupInactiveBackends">Whether inactive backend files should be removed after confirmation.</param>
        public PendingApplyContext(
            StateSnapshot? previousState,
            BirdGeneratedConfig? previousBird,
            PersistenceSnapshot? persistence,
            bool cleanupInactiveBackends)
        {
            PreviousState = previousState;
            PreviousBird = previousBird;
            Persistence = persistence;
            CleanupInactiveBackends = cleanupInactiveBackends;
        }

        /// <summary>
        /// Gets the applied state captured before the pending change.
        /// </summary>
        public StateSnapshot? PreviousState { get; }

        /// <summary>
        /// Gets the Bird configuration captured before the pending change.
        /// </summary>
        public BirdGeneratedConfig? PreviousBird { get; }

        /// <summary>
        /// Gets the network persistence snapshot captured before the pending change.
        /// </summary>
        public PersistenceSnapshot? Persistence { get; }

        /// <summary>
        /// Gets a value indicating whether inactive backend files should be removed after a
        /// successful confirmation.
        /// </summary>
        public bool CleanupInactiveBackends { get; }
    }

    /// <summary>
    /// Logs an apply failure with its operation identifier.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception that caused the apply to fail.</param>
    /// <param name="operationId">Identifier of the failed operation.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Error,
        Message = "Apply operation {OperationId} failed.")]
    private static partial void LogApplyFailed(ILogger logger, Exception exception, string operationId);

    /// <summary>
    /// Warns that an interface rollback after a failed apply failed.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception raised by the rollback attempt.</param>
    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "Interface rollback failed.")]
    private static partial void LogRollbackFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Logs a warning returned by the network persistence backend.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="warning">Warning text returned by the persistence backend.</param>
    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Warning,
        Message = "Network persistence warning: {Warning}")]
    private static partial void LogPersistenceWarning(ILogger logger, string warning);

    /// <summary>
    /// Records that a secret file was removed because no desired tunnel references it.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="secretId">Identifier of the removed secret.</param>
    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Information,
        Message = "Removed secret {SecretId} because no desired tunnel references it.")]
    private static partial void LogSecretRemoved(ILogger logger, string secretId);

    /// <summary>
    /// Warns that the network persistence backend could not be rolled back.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception raised by the persistence rollback.</param>
    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Warning,
        Message = "Network persistence rollback failed.")]
    private static partial void LogPersistenceRollbackFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Records the selected network persistence backend at startup.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="backend">Canonical backend name.</param>
    [LoggerMessage(
        EventId = 12,
        Level = LogLevel.Information,
        Message = "Network persistence backend: {Backend}")]
    private static partial void LogPersistenceBackendSelected(ILogger logger, string backend);

    /// <summary>
    /// Warns that the startup persistence refresh failed.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception raised by the refresh.</param>
    [LoggerMessage(
        EventId = 13,
        Level = LogLevel.Warning,
        Message = "Startup network persistence refresh failed.")]
    private static partial void LogPersistenceStartupRefreshFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Records that a file from an inactive backend was removed.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="path">Removed file path.</param>
    [LoggerMessage(
        EventId = 14,
        Level = LogLevel.Information,
        Message = "Removed inactive network backend file {Path}.")]
    private static partial void LogInactiveBackendFileRemoved(ILogger logger, string path);

    /// <summary>
    /// Warns that inactive backend cleanup failed.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception raised by cleanup.</param>
    [LoggerMessage(
        EventId = 15,
        Level = LogLevel.Warning,
        Message = "Inactive network backend cleanup failed.")]
    private static partial void LogInactiveBackendCleanupFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Warns that an automatic reconcile operation failed.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception raised by the reconcile operation.</param>
    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Warning,
        Message = "Autostart reconcile failed.")]
    private static partial void LogReconcileFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Logs a failure to restore the previous Bird configuration after an apply error.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception raised while restoring Bird files.</param>
    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Error,
        Message = "Bird configuration rollback failed.")]
    private static partial void LogBirdRollbackFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Warns that reconciliation failed for one managed resource.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="exception">Exception raised for the resource.</param>
    /// <param name="resource">Name of the resource that failed.</param>
    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Warning,
        Message = "Reconcile failed for resource {Resource}.")]
    private static partial void LogReconcileResourceFailed(ILogger logger, Exception exception, string resource);

    /// <summary>
    /// Logs the start of an apply operation at debug level with locatable context.
    /// </summary>
    /// <param name="logger">Logger used to write the entry.</param>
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
    /// <param name="logger">Logger used to write the entry.</param>
    /// <param name="operationId">The unique identifier of the apply operation.</param>
    /// <param name="changed">Whether the apply modified any resource.</param>
    [LoggerMessage(
        EventId = 9,
        Level = LogLevel.Debug,
        Message = "Apply {OperationId} completed (changed: {Changed}).")]
    private static partial void LogApplyCompleted(ILogger logger, string operationId, bool changed);
    /// <summary>Logs an apply outcome that could not be written to the durable journal.</summary>
    /// <param name="logger">Logger receiving the error.</param>
    /// <param name="exception">Failure reported by the journal.</param>
    /// <param name="operationId">Identifier of the apply operation.</param>
    [LoggerMessage(EventId = 119, Level = LogLevel.Error, Message = "Could not persist the result of apply operation {OperationId}.")]
    private static partial void LogApplyOutcomeWriteFailed(ILogger logger, Exception exception, string operationId);
}
