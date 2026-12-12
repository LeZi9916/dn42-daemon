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
using Dn42Daemon.Daemon.Bird;
using Microsoft.Extensions.Logging;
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
    /// <summary>Maximum bytes read from each stream in one BIRD file comparison.</summary>
    private const int ComparisonBufferSize = 8 * 1024;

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
    /// Durable before-images and phase marker for in-progress changes.
    /// </summary>
    private readonly ApplyRecoveryJournal _recovery;

    /// <summary>Stores the legacy commit-confirm path for fail-closed migration.</summary>
    private readonly string _legacyCommitPath;
    /// <summary>
    /// Validator that checks generated Bird configuration before it is applied.
    /// </summary>
    private readonly BirdConfigValidator _validator;
    /// <summary>
    /// Reloader that asks Bird to load the current configuration.
    /// </summary>
    private readonly BirdReloader _reloader;
    /// <summary>Starts the host BIRD service and checks whether it is already running.</summary>
    private readonly BirdService _birdService;

    /// <summary>Whether startup still needs to bring BIRD online after safe reconciliation.</summary>
    private bool _birdStartupPending;

    /// <summary>Whether startup restored files that an already running BIRD must reload.</summary>
    private bool _birdStartupReloadPending;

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
    /// Cancellation for outstanding confirmation timers when the coordinator shuts down.
    /// </summary>
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Tracks the durable node change that owns the mutation gate.</summary>
    private ApplyRecoveryRecord? _currentRecovery;

    /// <summary>Tracks a legacy pending change without a complete recovery snapshot.</summary>
    private string? _legacyPendingId;

    /// <summary>Tracks the timer for the current provisional generation.</summary>
    private Task? _confirmationTimer;

    /// <summary>Cancels the current deadline as soon as its operation reaches a terminal state.</summary>
    private CancellationTokenSource? _confirmationCancellation;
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
            TimeSpan.FromSeconds(configuration.Bird.ValidationTimeoutSeconds),
            configuration.Storage.RuntimeDirectory);
        _reloader = new BirdReloader(
            processRunner,
            configuration.Bird.Ctl,
            TimeSpan.FromSeconds(configuration.Bird.ReloadTimeoutSeconds),
            configuration.Bird.ManageService || !BirdConfigValidator.UsesSystemd
                ? configuration.Bird.QuerySocketPath
                : null);
        _birdService = new BirdService(processRunner, BirdConfigValidator.UsesSystemd);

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

        _legacyCommitPath = Path.Combine(configuration.Storage.Root, "commit-confirm.json");
        _recovery = new ApplyRecoveryJournal(configuration.Storage.Root);
    }

    /// <summary>
    /// Gets the manager that tracks operation snapshots and progress.
    /// </summary>
    public OperationManager Operations => _operations;

    /// <summary>Recovers an interrupted change before startup reconciliation is permitted.</summary>
    /// <param name="cancellationToken">Token that cancels startup recovery and reconciliation.</param>
    /// <returns>A task completing after recovery and, when safe, reconciliation.</returns>
    /// <exception cref="IOException">The node's recovery storage cannot be accessed safely.</exception>
    /// <exception cref="OperationCanceledException">Startup was canceled.</exception>
    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (_configuration.Bird.Enabled)
        {
            BirdConfigApplier.ValidateTree(
                _configuration.Bird.Root, _configuration.Bird.ConfigFile, _configuration.Bird.ConfigReadGroup);
        }

        _birdStartupPending = _configuration.Bird is { Enabled: true, ManageService: true };
        await RecoverStartupAsync(cancellationToken).ConfigureAwait(false);
        if (_currentRecovery is not null || _legacyPendingId is not null)
        {
            return;
        }

        if (_configuration.Bird.Enabled &&
            _state.LoadState() is { CurrentGeneration: > 0, LastBirdReloadAt: not null })
        {
            BirdConfigApplier.RestrictInstalledTree(
                _configuration.Bird.Root, _configuration.Bird.ConfigFile, _configuration.Bird.ConfigReadGroup);
        }

        try
        {
            await ReconcileAsync("startup", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogReconcileFailed(_logger, exception);
        }
    }

    /// <summary>
    /// Refreshes generated network persistence as part of best-effort reconciliation.
    /// </summary>
    /// <param name="interfaces">The interfaces from the applied generation.</param>
    /// <param name="cancellationToken">Token that cancels the persistence refresh.</param>
    /// <returns>A task that completes after the refresh and inactive backend cleanup.</returns>
    /// <exception cref="OperationCanceledException">The refresh was canceled.</exception>
    private async Task RefreshPersistenceAsync(
        IReadOnlyList<InterfaceDesired> interfaces, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _persistence.ApplyAsync(
                interfaces, PersistenceApplyContext.Default, cancellationToken).ConfigureAwait(false);
            foreach (var warning in result.Warnings)
            {
                LogPersistenceWarning(_logger, warning);
            }

            await CleanupInactiveBackendsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogPersistenceRefreshFailed(_logger, exception);
        }
    }

    /// <summary>
    /// Completes BIRD startup after network reconciliation and any BIRD file repairs.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the service operation.</param>
    /// <returns>A task completing after the startup attempt.</returns>
    /// <exception cref="OperationCanceledException">The attempt was canceled.</exception>
    private async Task CompleteBirdStartupAsync(CancellationToken cancellationToken)
    {
        if (!_birdStartupPending)
        {
            return;
        }

        try
        {
            if (!await _birdService.IsRunningAsync(cancellationToken).ConfigureAwait(false))
            {
                await _birdService.StartAsync(cancellationToken).ConfigureAwait(false);
                LogBirdStarted(_logger);
            }
            else if (_birdStartupReloadPending)
            {
                await _reloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
            }

            _birdStartupPending = false;
            _birdStartupReloadPending = false;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogBirdStartupFailed(_logger, exception);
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
    /// <param name="operationId">Optional durable request ID for a remote manual reconcile.</param>
    /// <exception cref="ApplyException">The account was revoked before repair could start.</exception>
    /// <returns>True when at least one resource was repaired; otherwise false.</returns>
    /// <exception cref="OperationCanceledException">The reconcile operation is canceled.</exception>
    public async Task<bool> ReconcileAsync(
        string actor,
        CancellationToken cancellationToken,
        string? requestId = null,
        Func<bool>? authorize = null,
        string? operationId = null)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ApplyRecoveryRecord? recovery = null;
        try
        {
            cancellationToken = BeginMutation(authorize, cancellationToken);
            var state = await GetStateWithDriftAsync(cancellationToken).ConfigureAwait(false);
            if (operationId is not null)
            {
                const string Digest = "reconcile";
                if (FindDuplicate(operationId, actor, Digest) is { } duplicate)
                {
                    return duplicate.Result?.Changed == true;
                }

                EnsureWritesAvailable(state);
                var receipt = CreateReceipt(operationId, actor, Digest);
                _apiJournal.Admit(receipt);
                _operations.Create(operationId, OperationState.Applying);
                recovery = CreateRecovery(operationId, state);
                _recovery.Save(recovery);
                _currentRecovery = recovery;
            }

            if (recovery is null && (state?.Pending is not null || _currentRecovery is not null || _legacyPendingId is not null))
            {
                return false;
            }

            if (state is null)
            {
                if (recovery is not null)
                {
                    await CommitRecoveryAsync(recovery, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await CompleteBirdStartupAsync(cancellationToken).ConfigureAwait(false);
                }

                return false;
            }

            var changed = false;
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
                        var result = recovery is not null
                            ? await ApplyTrackedInterfaceAsync(desired, desired, recovery, cancellationToken).ConfigureAwait(false)
                            : await _interfaces.ApplyAsync(desired, live, context, cancellationToken).ConfigureAwait(false);
                        changed |= result.Changed;
                    }
                }
                catch (Exception exception) when (recovery is null && exception is not OperationCanceledException)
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

                using var timeout = recovery is null && desired.Kind == TunnelKind.WireGuard
                    ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                    : null;
                timeout?.CancelAfter(TimeSpan.FromSeconds(10));
                var tunnelToken = timeout?.Token ?? cancellationToken;
                try
                {
                    var provider = _tunnels.Get(desired.Kind);
                    var live = await provider.ReadAsync(desired.Name, tunnelToken).ConfigureAwait(false);
                    if (!TunnelMatches(live, desired))
                    {
                        if (recovery is not null)
                        {
                            if (live is not null)
                            {
                                throw new ApplyException("tunnel_state_unverifiable",
                                    "An existing drifted tunnel needs local inspection before it can be changed.");
                            }

                            var transition = new TunnelRecoveryRecord { Target = desired };
                            await ApplyPreparedTunnelsAsync([transition], recovery, cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            await provider.ApplyAsync(desired, tunnelToken).ConfigureAwait(false);
                        }

                        changed = true;
                    }
                }
                catch (OperationCanceledException) when (timeout?.IsCancellationRequested == true &&
                    !cancellationToken.IsCancellationRequested)
                {
                    LogReconcileTunnelTimedOut(_logger, desired.Name);
                }
                catch (Exception exception) when (recovery is null && exception is not OperationCanceledException)
                {
                    LogReconcileResourceFailed(_logger, exception, desired.Name);
                }
            }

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
                        ConfigFile = configKey,
                        Files = new Dictionary<string, byte[]>(files, StringComparer.Ordinal),
                        BirdConf = birdConf,
                        BirdConfHash = ContentHash.Sha256Hex(
                            files.TryGetValue(configKey, out var configBytes) ? configBytes : Array.Empty<byte>())
                    };
                    if (recovery is not null)
                    {
                        await ApplyBirdAsync(generated, recovery, reload: true, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await BirdConfigApplier.ApplyAsync(_configuration.Bird.Root, generated, cancellationToken, _configuration.Bird.ConfigReadGroup)
                            .ConfigureAwait(false);
                        if (_birdStartupPending)
                        {
                            _birdStartupReloadPending = true;
                        }
                        else
                        {
                            await _reloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                    changed = true;
                }
            }

            if (recovery is null && (changed || string.Equals(actor, "startup", StringComparison.Ordinal)))
            {
                // Refresh even without live changes so switching backends takes effect on restart.
                await RefreshPersistenceAsync(state.Resources.Interfaces, cancellationToken).ConfigureAwait(false);
            }

            if (changed)
            {
                if (recovery is not null)
                {
                    await ApplyPersistenceAsync(state.Resources.Interfaces, recovery, cancellationToken).ConfigureAwait(false);
                }

                var reconciledAt = _time.GetUtcNow();
                SaveActiveState(CopyState(state, drift: [], reconciledAt: reconciledAt));
                if (recovery is null && !string.Equals(actor, "reconciler", StringComparison.Ordinal))
                {
                    RecordManualReconcile(actor, requestId, state, reconciledAt);
                }
            }

            if (recovery is not null)
            {
                recovery.Changed = changed;
                var outcome = await CommitRecoveryAsync(recovery, cancellationToken).ConfigureAwait(false);
                if (changed && outcome.State == OperationState.Succeeded)
                {
                    RecordManualReconcile(actor, requestId, state, _time.GetUtcNow(), recovery.OperationId);
                }
            }
            else
            {
                await CompleteBirdStartupAsync(cancellationToken).ConfigureAwait(false);
            }

            return changed;
        }
        catch (Exception exception) when (recovery is not null &&
            ReferenceEquals(_currentRecovery, recovery) && recovery.Phase == ApplyRecoveryPhase.Applying)
        {
            LogApplyFailed(_logger, exception, recovery.OperationId);
            await RollbackRecoveryAsync(recovery, CancellationToken.None).ConfigureAwait(false);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Admits or retrieves an idempotent remote reconcile.</summary>
    /// <param name="operationId">Client-selected durable ID.</param>
    /// <param name="actor">Verified SSH account.</param>
    /// <param name="requestId">The transport correlation ID.</param>
    /// <param name="authorize">Latest role check before admission.</param>
    /// <param name="cancellationToken">Token for waiting on admission.</param>
    /// <returns>The reconcile result and its durable operation snapshot.</returns>
    /// <exception cref="ApplyException">The operation was not eligible for admission.</exception>
    public async Task<ReconcileResponse> ReconcileFromApiAsync(
        string operationId, string actor, string requestId, Func<bool> authorize, CancellationToken cancellationToken)
    {
        RequireOperationId(operationId);
        await ReconcileAsync(actor, cancellationToken, requestId, authorize, operationId).ConfigureAwait(false);
        var operation = GetOperation(operationId, actor, isAdmin: true);
        return new ReconcileResponse
        {
            Changed = operation?.Result?.Changed == true,
            State = operation?.Result?.State ?? _state.LoadState(),
            ReconciledAt = operation?.CompletedAt ?? _time.GetUtcNow(),
            Operation = operation
        };
    }

    /// <summary>
    /// Appends history and audit entries for a manual reconciliation that repaired drift.
    /// </summary>
    /// <param name="actor">Authenticated actor that requested reconciliation.</param>
    /// <param name="requestId">Request identifier from the encrypted envelope, or null when unavailable.</param>
    /// <param name="state">State snapshot that was reconciled.</param>
    /// <param name="reconciledAt">Timestamp used for both records.</param>
    /// <param name="operationId">Optional client-selected operation identifier.</param>
    private void RecordManualReconcile(
        string actor,
        string? requestId,
        StateSnapshot state,
        DateTimeOffset reconciledAt,
        string? operationId = null)
    {
        operationId ??= "reconcile-" + reconciledAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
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
    /// Determines whether a live tunnel matches its desired link settings and WireGuard firewall mark.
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

        if (desired.WireGuard is { } wireGuard &&
            (live.WireGuardFwMark ?? 0) != (wireGuard.FwMark ?? 0))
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
        return PlanManifest(current, manifest, resolver, candidate => PrepareBirdCandidate(candidate));
    }

    /// <summary>Builds the plan with the same BIRD candidate preparation used by validate and apply.</summary>
    /// <param name="current">The currently applied state, if any.</param>
    /// <param name="manifest">The desired configuration.</param>
    /// <param name="resolveBlob">Resolves stored and supplied configuration bytes.</param>
    /// <param name="prepare">Prepares the generated BIRD candidate for deployment.</param>
    /// <returns>The plan for the resulting configuration and network resources.</returns>
    private PlanResult PlanManifest(
        StateSnapshot? current,
        ApplyManifest manifest,
        Func<string, byte[]?> resolveBlob,
        Func<BirdGeneratedConfig, BirdGeneratedConfig> prepare)
    {
        return DesiredStatePlanner.Plan(new PlannerContext
        {
            Current = current,
            Manifest = manifest,
            BlobResolver = resolveBlob,
            BirdRoot = _configuration.Bird.Root,
            BirdConfigFile = _configuration.Bird.ConfigFile,
            CurrentDisabledGlobalBlockIds = current is null
                ? null
                : _state.LoadGeneration(current.CurrentGeneration)?.DisabledGlobalBlockIds,
            PrepareBirdConfig = prepare
        });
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
        var production = GenerateStandalone(manifest, blobs);
        if (!_configuration.Bird.Enabled)
        {
            return new ValidateResponse
            {
                Valid = true,
                GeneratedBirdConfHash = production.BirdConfHash,
                Messages = [new ValidationMessage { Severity = "warning", Message = "Bird validation is disabled." }]
            };
        }

        var validation = await _validator.ValidateAsync(production, _configuration.Bird.Root, cancellationToken)
            .ConfigureAwait(false);

        var messages = new List<ValidationMessage>();
        if (!validation.Success)
        {
            var configPath = BirdConfigPaths.ToAbsolutePath(_configuration.Bird.Root, production.ConfigFile);
            foreach (var line in SplitDiagnostics(validation.StandardError, validation.StandardOutput))
            {
                var diagnostic = BirdDiagnosticLocation.Parse(line);
                var location = diagnostic is { } position && position.Path == configPath
                    ? production.FindBlockLocation(position.Line, position.ByteColumn)
                    : null;
                var target = location switch
                {
                    { AdjustedByteColumn: { } column } source =>
                        FormattableString.Invariant($"{source.BlockId}:{source.Line}:{column}"),
                    { } source => FormattableString.Invariant($"{source.BlockId}:{source.Line}"),
                    null => _configuration.Bird.Root
                };
                messages.Add(new ValidationMessage { Severity = "error", Message = line, Target = target });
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
        RequireOperationId(operationId);
        return ApplyCoreAsync(manifest, actor, operationId, cancellationToken, authorize, persist: true);
    }

    /// <summary>Validates the canonical client-generated identifier.</summary>
    /// <param name="operationId">The proposed durable operation ID.</param>
    /// <exception cref="ApplyException">The ID is absent or invalid.</exception>
    internal static void RequireOperationId(string? operationId)
    {
        if (!ApiApplyJournal.IsOperationId(operationId))
        {
            throw new ApplyException("invalid_operation", "A canonical operation ID is required.");
        }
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
        if (_operations.Get(record.OperationId) is { } inMemory &&
            (inMemory.State != OperationState.AwaitingConfirmation || inMemory.Result is not null))
        {
            return inMemory;
        }

        // A query can read the admission before a concurrent completion releases its snapshot.
        if (record.Outcome?.CompletedAt is null)
        {
            record = _apiJournal.Read(record.OperationId) ?? record;
        }

        if (record.Outcome is { } compact && compact.Result?.Changed != true)
        {
            return compact;
        }

        var state = _state.LoadState();
        if (record.Outcome is { } outcome)
        {
            if (state?.LastApply?.OperationId != record.OperationId || outcome.Result is null)
            {
                return outcome;
            }

            return new OperationSnapshot
            {
                Id = outcome.Id,
                State = outcome.State,
                Progress = outcome.Progress,
                StartedAt = outcome.StartedAt,
                CompletedAt = outcome.CompletedAt,
                Error = outcome.Error,
                Result = new ApplyResult
                {
                    OperationId = outcome.Id,
                    Changed = outcome.Result.Changed,
                    State = state,
                    Pending = state.Pending
                }
            };
        }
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
    /// <param name="requestDigest">Stable request digest for operations that resolve an apply manifest.</param>
    /// <param name="recordedBirdFiles">Previous generation files for an exact historical BIRD rollback.</param>
    /// <returns>The operation snapshot.</returns>
    /// <exception cref="ApplyException">The operation was rejected or failed.</exception>
    private async Task<OperationSnapshot> ApplyCoreAsync(
        ApplyManifest manifest,
        string actor,
        string operationId,
        CancellationToken cancellationToken,
        Func<bool>? authorize = null,
        bool persist = false,
        string? requestDigest = null,
        IReadOnlyDictionary<string, byte[]>? recordedBirdFiles = null)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ApplyRecoveryRecord? recovery = null;
        ApiApplyRecord? receipt = null;
        try
        {
            cancellationToken = BeginMutation(authorize, cancellationToken);
            var digest = persist ? requestDigest ?? DigestManifest(manifest) : null;
            if (digest is not null && FindDuplicate(operationId, actor, digest) is { } duplicate)
            {
                return duplicate;
            }

            var current = _state.LoadState();
            EnsureWritesAvailable(current);
            ValidateManifest(manifest, current);
            var blobs = MergeBlobs(manifest, requireAll: true);
            BirdGeneratedConfig? candidate = null;
            var plan = PlanManifest(current, manifest, hash => blobs.GetValueOrDefault(hash),
                input => candidate = PrepareBirdCandidate(input, recordedBirdFiles));
            var birdReloadNeeded = false;
            if (_configuration.Bird.Enabled || plan.Changed)
            {
                candidate ??= GenerateStandalone(manifest, blobs, recordedBirdFiles);
                birdReloadNeeded = _configuration.Bird.Enabled &&
                    (plan.BirdConfChanged || plan.BlocksChanged > 0 ||
                     !CandidateMatchesGeneration(current, candidate, cancellationToken));
                if (_configuration.Bird.Enabled && (plan.Changed || birdReloadNeeded))
                {
                    var validation = await _validator.ValidateAsync(candidate, _configuration.Bird.Root, cancellationToken)
                        .ConfigureAwait(false);
                    if (!validation.Success)
                    {
                        var diagnostic = string.Join(" | ", SplitDiagnostics(validation.StandardError, validation.StandardOutput));
                        throw new ApplyException("validation_failed", "Bird configuration validation failed: " + diagnostic);
                    }
                }
            }

            cancellationToken = BeginMutation(authorize, cancellationToken);
            if (!plan.Changed && !birdReloadNeeded)
            {
                var unchanged = CompleteUnchangedApply(operationId, actor, digest, current);
                LogApplyCompleted(_logger, operationId, false);
                return unchanged;
            }

            if (digest is not null)
            {
                var admission = CreateReceipt(operationId, actor, digest);
                _apiJournal.Admit(admission);
                receipt = admission;
            }

            LogApplyStarted(_logger, operationId, manifest.NodeName, actor);
            _operations.Create(operationId, OperationState.Queued);
            var output = candidate!;
            recovery = CreateRecovery(operationId, current);
            recovery.CandidateGeneration = (current?.CurrentGeneration ?? 0) + 1;
            foreach (var id in manifest.SecretValues.Keys)
            {
                recovery.PreviousSecrets[id] = _state.TryGetSecret(id, out var value) ? value : null;
            }

            var preparedTunnels = await PrepareTunnelsAsync(current, manifest, cancellationToken).ConfigureAwait(false);
            cancellationToken = BeginMutation(authorize, cancellationToken);
            _recovery.Save(recovery);
            _currentRecovery = recovery;

            _operations.Update(operationId, OperationState.Applying, 30);
            foreach (var content in blobs.Values)
            {
                _state.PutBlob(content);
            }

            if (manifest.SecretValues.Count != 0)
            {
                recovery.SecretsTouched = true;
                _recovery.Save(recovery);
                WriteSecrets(manifest);
            }

            var interfaceResults = await ApplyInterfacesAsync(current, manifest, recovery, cancellationToken).ConfigureAwait(false);
            await ApplyPersistenceAsync(manifest.Resources.Interfaces, recovery, cancellationToken).ConfigureAwait(false);
            await ApplyPreparedTunnelsAsync(preparedTunnels, recovery, cancellationToken).ConfigureAwait(false);
            if (_configuration.Bird.Enabled)
            {
                await ApplyBirdAsync(output, recovery, birdReloadNeeded, cancellationToken).ConfigureAwait(false);
            }

            await DeleteObsoleteInterfacesAsync(current, manifest, recovery, cancellationToken).ConfigureAwait(false);
            var now = _time.GetUtcNow();
            var generation = recovery.CandidateGeneration.Value;
            var generationId = Guid.NewGuid().ToString("N");
            _state.SaveGeneration(new GenerationRecord
            {
                Generation = generation,
                GenerationId = generationId,
                CreatedAt = now,
                Actor = actor,
                BirdConfHash = output.BirdConfHash,
                Blocks = [.. manifest.Bird.Blocks],
                Assets = [.. manifest.Bird.Assets],
                DisabledGlobalBlockIds = [.. manifest.Bird.DisabledGlobalBlockIds],
                Resources = manifest.Resources
            }, output.Files, output.IncludeSnapshots);
            DurableApplyFile.SyncDirectory(Path.Combine(_state.Root, "generations"));

            if (plan.RequiresConfirmation && interfaceResults.Exists(static result => result.Changed))
            {
                var seconds = manifest.Options.CommitConfirmSeconds ?? _configuration.Network.CommitConfirmSeconds;
                recovery.Pending = new PendingConfirmation
                {
                    OperationId = operationId,
                    Deadline = now.AddSeconds(seconds),
                    Summary = "network interface changes"
                };
            }

            var newState = new StateSnapshot
            {
                NodeName = _configuration.NodeName,
                CurrentGeneration = generation,
                CurrentGenerationId = generationId,
                Blocks = [.. manifest.Bird.Blocks],
                Assets = [.. manifest.Bird.Assets],
                Resources = manifest.Resources,
                GeneratedBirdConfHash = output.BirdConfHash,
                BirdVersion = current?.BirdVersion,
                LastBirdReloadAt = _configuration.Bird.Enabled && birdReloadNeeded ? now : current?.LastBirdReloadAt,
                Pending = recovery.Pending,
                LastApply = new LastApplySummary
                {
                    OperationId = operationId,
                    Actor = actor,
                    AppliedAt = now,
                    Changed = true,
                    Result = recovery.Pending is null ? "succeeded" : "awaiting_confirmation"
                }
            };
            SaveActiveState(newState);
            recovery.Changed = true;
            if (recovery.Pending is not null)
            {
                recovery.Phase = ApplyRecoveryPhase.AwaitingConfirmation;
                _recovery.Save(recovery);
                ScheduleConfirmation(recovery.Pending);
                var pending = RecordRecoveryOutcome(recovery, OperationState.AwaitingConfirmation, newState);
                RecordApplied(actor, manifest, current, generation, operationId, now, awaitingConfirmation: true);
                return pending;
            }

            var committed = await CommitRecoveryAsync(recovery, cancellationToken).ConfigureAwait(false);
            if (committed.State == OperationState.Succeeded)
            {
                RecordApplied(actor, manifest, current, generation, operationId, now, awaitingConfirmation: false);
                LogApplyCompleted(_logger, operationId, true);
            }

            return committed;
        }
        catch (Exception exception)
        {
            LogApplyFailed(_logger, exception, operationId);
            if (recovery is not null && ReferenceEquals(_currentRecovery, recovery))
            {
                if (recovery.Phase == ApplyRecoveryPhase.Applying)
                {
                    return await RollbackRecoveryAsync(recovery, CancellationToken.None).ConfigureAwait(false);
                }

                return MarkRecoveryRequired(recovery, preserveCommit: recovery.Phase == ApplyRecoveryPhase.Committed);
            }

            if (receipt is not null)
            {
                var outcome = _operations.Update(operationId, OperationState.Failed, 100,
                    error: exception is ApplyException ? exception.Message : "The apply operation failed before modifying the node.");
                PersistApiOutcome(receipt, outcome);
            }

            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Projects a successful or provisional apply into the history and audit logs.</summary>
    /// <param name="actor">Verified operator.</param>
    /// <param name="manifest">Applied manifest describing identifiers and counts.</param>
    /// <param name="current">Previous state.</param>
    /// <param name="generation">Candidate generation number.</param>
    /// <param name="operationId">Stable operation identifier.</param>
    /// <param name="now">Apply timestamp.</param>
    /// <param name="awaitingConfirmation">Whether the apply awaits confirmation.</param>
    private void RecordApplied(
        string actor, ApplyManifest manifest, StateSnapshot? current, long generation, string operationId,
        DateTimeOffset now, bool awaitingConfirmation)
    {
        try
        {
            var result = awaitingConfirmation ? "awaiting_confirmation" : "succeeded";
            _history.Append(new HistoryEntry
            {
                OperationId = operationId,
                Actor = actor,
                Action = "apply",
                Timestamp = now,
                Result = result,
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
                Result = result
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogApplyOutcomeWriteFailed(_logger, exception, operationId);
        }
    }

    /// <summary>Completes an apply that requires no mutation with a single durable admission.</summary>
    /// <param name="operationId">Identifier of the apply operation.</param>
    /// <param name="actor">Authenticated operator.</param>
    /// <param name="digest">Request digest for a remote apply, or null for a local apply.</param>
    /// <param name="current">Applied state at the time of the comparison.</param>
    /// <returns>The completed operation with its current state for the caller.</returns>
    /// <exception cref="ApplyException">The durable receipt budget is exhausted.</exception>
    /// <exception cref="IOException">The completed receipt cannot be saved.</exception>
    /// <exception cref="UnauthorizedAccessException">The receipt directory cannot be accessed.</exception>
    private OperationSnapshot CompleteUnchangedApply(string operationId, string actor, string? digest, StateSnapshot? current)
    {
        var result = new ApplyResult
        {
            OperationId = operationId,
            Changed = false,
            State = current ?? CreateEmptyState()
        };
        if (digest is null)
        {
            _operations.Create(operationId, OperationState.Queued);
            return _operations.Update(operationId, OperationState.Succeeded, 100, result);
        }

        var receipt = CreateReceipt(operationId, actor, digest);
        var operation = new OperationSnapshot
        {
            Id = operationId,
            State = OperationState.Succeeded,
            Progress = 100,
            StartedAt = receipt.StartedAt,
            CompletedAt = _time.GetUtcNow(),
            Result = result
        };
        _apiJournal.Admit(receipt with { Outcome = operation });
        return operation;
    }

    /// <summary>Hashes the manifest's UTF-8 JSON representation as it is serialized.</summary>
    /// <param name="manifest">Manifest to fingerprint for request deduplication.</param>
    /// <returns>Hexadecimal SHA-256 request digest.</returns>
    /// <exception cref="InvalidOperationException">The SHA-256 transform did not produce a digest.</exception>
    private static string DigestManifest(ApplyManifest manifest)
    {
        using var hash = SHA256.Create();
        using var input = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        JsonSerializer.Serialize(input, manifest, Dn42JsonContext.Default.ApplyManifest);
        input.FlushFinalBlock();
        return Convert.ToHexStringLower(hash.Hash ?? throw new InvalidOperationException("No apply request digest was produced."));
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
            _operations.ReleaseCompleted(outcome);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogApplyOutcomeWriteFailed(_logger, exception, record.OperationId);
        }
    }

    /// <summary>Compares two BIRD files using reusable buffers and exact byte equality.</summary>
    /// <param name="expected">Stream containing the recorded bytes.</param>
    /// <param name="actual">Stream containing the bytes being compared.</param>
    /// <param name="expectedBuffer">Scratch buffer for the recorded file.</param>
    /// <param name="actualBuffer">Scratch buffer of the same size for the compared file.</param>
    /// <param name="cancellationToken">Token checked before each read.</param>
    /// <returns>Whether the two streams contain the same bytes.</returns>
    /// <exception cref="IOException">A stream cannot be read.</exception>
    /// <exception cref="OperationCanceledException">The comparison was canceled.</exception>
    private static bool ContentsMatch(
        Stream expected, Stream actual, Span<byte> expectedBuffer, Span<byte> actualBuffer,
        CancellationToken cancellationToken)
    {
        if (expected.Length != actual.Length)
        {
            return false;
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var expectedCount = expected.ReadAtLeast(expectedBuffer, expectedBuffer.Length, throwOnEndOfStream: false);
            var actualCount = actual.ReadAtLeast(actualBuffer, actualBuffer.Length, throwOnEndOfStream: false);
            if (expectedCount != actualCount ||
                !expectedBuffer[..expectedCount].SequenceEqual(actualBuffer[..actualCount]))
            {
                return false;
            }

            if (expectedCount < expectedBuffer.Length)
            {
                return true;
            }
        }
    }

    /// <summary>
    /// Loads the applied state and computes drift for managed Bird files.
    /// Drift entries describe missing or changed blocks, assets, and the generated bird.conf.
    /// </summary>
    /// <param name="cancellationToken">Token checked before state files are read.</param>
    /// <returns>State snapshot with drift, or null when no state has been applied.</returns>
    /// <exception cref="OperationCanceledException">The state read or file comparison was canceled.</exception>
    /// <exception cref="IOException">An applied or deployed file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">An applied or deployed file cannot be accessed.</exception>
    public Task<StateSnapshot?> GetStateWithDriftAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = _state.LoadState();
        if (state is null)
        {
            return Task.FromResult<StateSnapshot?>(null);
        }

        var drift = new List<DriftItem>();
        Span<byte> expectedBuffer = stackalloc byte[ComparisonBufferSize];
        Span<byte> actualBuffer = stackalloc byte[ComparisonBufferSize];
        foreach (var (relative, storedPath) in _state.EnumerateGenerationFilePaths(state.CurrentGeneration))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = BirdConfigPaths.ToAbsolutePath(_configuration.Bird.Root, relative);
            if (!File.Exists(path))
            {
                drift.Add(new DriftItem
                {
                    Kind = "missing_file",
                    Target = relative,
                    Detail = "A file recorded in the applied BIRD generation is missing."
                });
                continue;
            }

            using var expected = File.OpenRead(storedPath);
            using var actual = File.OpenRead(path);
            if (!ContentsMatch(expected, actual, expectedBuffer, actualBuffer, cancellationToken))
            {
                drift.Add(new DriftItem
                {
                    Kind = "changed_file",
                    Target = relative,
                    Detail = "Managed BIRD content differs from the applied generation."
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

    /// <summary>Reads the exact BIRD configuration recorded for the active generation.</summary>
    /// <param name="cancellationToken">Token checked before reading the current state.</param>
    /// <returns>The recorded hash and a displayable copy that omits root-managed inputs.</returns>
    /// <exception cref="ApplyException">The active configuration snapshot is unavailable.</exception>
    /// <exception cref="OperationCanceledException">The read was canceled.</exception>
    public Task<GeneratedBirdConfResponse> GetGeneratedBirdConfigAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var state = _state.LoadState();
        if (state is null)
        {
            return Task.FromResult(new GeneratedBirdConfResponse());
        }

        var content = _state.LoadGenerationFile(state.CurrentGeneration, _configuration.Bird.ConfigFile)
            ?? throw new ApplyException("generation_not_found", "The active generation has no recorded BIRD configuration.");
        var text = System.Text.Encoding.UTF8.GetString(content);
        var firstNewline = text.IndexOf('\n');
        var containsNodeInputs = firstNewline >= 0 &&
            text.AsSpan(firstNewline + 1).StartsWith(BirdIncludePolicy.EmbeddedNodeInputsHeader, StringComparison.Ordinal);
        return Task.FromResult(new GeneratedBirdConfResponse
        {
            Content = containsNodeInputs
                ? "# The installed BIRD configuration embeds node-local inputs. Inspect it on the node."
                : text,
            Sha256 = ContentHash.Sha256Hex(content)
        });
    }

    /// <summary>
    /// Reads all kernel interfaces, along with the state of declared interfaces and tunnels.
    /// </summary>
    /// <param name="cancellationToken">Token passed to interface and tunnel readers.</param>
    /// <param name="includeDetails">Whether to discover unmanaged tunnels and expose extended fields.</param>
    /// <param name="includeWireGuardDetails">Whether the detailed client supports WireGuard firewall marks.</param>
    /// <returns>Response containing live interface and tunnel states.</returns>
    /// <exception cref="NetworkManagementException">The interface inventory cannot be read.</exception>
    /// <exception cref="OperationCanceledException">A network read is canceled.</exception>
    public async Task<NetworkStateResponse> GetNetworkStateAsync(
        CancellationToken cancellationToken,
        bool includeDetails = false,
        bool includeWireGuardDetails = false)
    {
        var state = _state.LoadState();
        var interfaces = await _interfaces.ReadAllAsync(
            state?.Resources.Interfaces ?? [],
            new InterfaceApplyContext { IpExecutablePath = _configuration.Tools.IpBinary },
            cancellationToken).ConfigureAwait(false);

        var declared = state?.Resources.Tunnels
            .Where(static item => item.DesiredState != DesiredPresence.Absent)
            .ToDictionary(static item => item.Name, static item => item.Kind, StringComparer.Ordinal) ??
            new Dictionary<string, TunnelKind>(StringComparer.Ordinal);
        var candidates = includeDetails ? new Dictionary<string, TunnelKind>(StringComparer.Ordinal) : declared;
        if (includeDetails)
        {
            foreach (var device in interfaces)
            {
                if (device.Exists && TunnelRegistry.ResolveLinkKind(device.LinkKind) is { } kind &&
                    PathRules.IsValidInterfaceName(device.Name))
                {
                    candidates.Add(device.Name, kind);
                }
            }
        }

        var tunnels = new List<TunnelLiveState>();
        foreach (var (name, kind) in candidates)
        {
            var provider = _tunnels.Get(kind);
            var live = await provider.ReadAsync(name, cancellationToken).ConfigureAwait(false);
            if (live is null || (includeDetails && live.Kind != kind))
            {
                live = new TunnelLiveState { Name = name, Kind = kind, Exists = false };
            }

            tunnels.Add(FormatTunnelState(live, includeDetails, includeWireGuardDetails));
        }

        if (includeDetails)
        {
            foreach (var (name, kind) in declared)
            {
                if (!candidates.ContainsKey(name))
                {
                    tunnels.Add(new TunnelLiveState { Name = name, Kind = kind, Exists = false });
                }
            }
        }

        LogNetworkInventoryRead(_logger, _configuration.NodeName, interfaces.Count, tunnels.Count);
        return new NetworkStateResponse
        {
            Interfaces = includeDetails ? interfaces : [.. interfaces.Select(static state => new NetworkInterfaceState
            {
                Name = state.Name,
                Kind = state.Kind,
                Exists = state.Exists,
                Up = state.Up,
                Mtu = state.Mtu,
                Addresses = state.Addresses,
                ManagedAddresses = state.ManagedAddresses
            })],
            Tunnels = tunnels
        };
    }

    /// <summary>Formats a tunnel observation with the fields supported by the requesting client.</summary>
    /// <param name="live">The complete tunnel observation.</param>
    /// <param name="includeDetails">Whether to expose the detailed inventory fields.</param>
    /// <param name="includeWireGuardDetails">Whether to expose WireGuard firewall marks.</param>
    /// <returns>The client-compatible tunnel observation.</returns>
    private static TunnelLiveState FormatTunnelState(TunnelLiveState live, bool includeDetails, bool includeWireGuardDetails)
    {
        if (includeDetails && (includeWireGuardDetails || live.WireGuardFwMark is null))
        {
            return live;
        }

        return new TunnelLiveState
        {
            Name = live.Name,
            Kind = live.Kind,
            Exists = live.Exists,
            Up = live.Up,
            Mtu = live.Mtu,
            Addresses = live.Addresses,
            LocalEndpoint = includeDetails ? live.LocalEndpoint : null,
            RemoteEndpoint = includeDetails ? live.RemoteEndpoint : null,
            Ttl = includeDetails ? live.Ttl : null,
            UnderlayInterface = includeDetails ? live.UnderlayInterface : null,
            GreKey = includeDetails ? live.GreKey : null,
            HasUnsupportedOptions = includeDetails && (live.HasUnsupportedOptions || live.WireGuardFwMark is not null),
            WireGuardPublicKey = includeDetails ? live.WireGuardPublicKey : null,
            WireGuardListenPort = includeDetails ? live.WireGuardListenPort : null,
            Peers = includeDetails ? live.Peers : [.. live.Peers.Select(static peer => new WireGuardPeerState
            {
                PublicKey = peer.PublicKey,
                Endpoint = peer.Endpoint,
                LatestHandshake = peer.LatestHandshake,
                TransferRx = peer.TransferRx,
                TransferTx = peer.TransferTx,
                AllowedIps = peer.AllowedIps
            })]
        };
    }

    /// <summary>
    /// Creates an apply operation that restores the Bird and resource state of an older generation.
    /// </summary>
    /// <param name="generation">Generation number to restore.</param>
    /// <param name="actor">Authenticated actor recorded in the new operation.</param>
    /// <param name="cancellationToken">Token passed to the resulting apply operation.</param>
    /// <param name="authorize">Optional authorization check before the apply starts.</param>
    /// <param name="operationId">Optional stable remote request identifier.</param>
    /// <returns>Snapshot of the generated rollback operation.</returns>
    /// <exception cref="ApplyException">The requested generation is not found.</exception>
    /// <exception cref="OperationCanceledException">The rollback operation is canceled.</exception>
    public async Task<OperationSnapshot> RollbackToGenerationAsync(
        long generation,
        string actor,
        CancellationToken cancellationToken,
        Func<bool>? authorize = null,
        string? operationId = null)
    {
        var digest = operationId is not null
            ? "generation-rollback:" + generation.ToString(CultureInfo.InvariantCulture)
            : null;
        if (operationId is not null)
        {
            RequireOperationId(operationId);
            if (authorize is not null && !authorize())
            {
                throw new ApplyException("forbidden", "The SSH account no longer has write access.");
            }

            if (FindDuplicate(operationId, actor, digest!) is { } duplicate)
            {
                return duplicate;
            }
        }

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
            RequestId = operationId ?? Guid.NewGuid().ToString("N"),
            Bird = new BirdDesiredState
            {
                Blocks = [.. record.Blocks],
                Assets = [.. record.Assets],
                DisabledGlobalBlockIds = [.. record.DisabledGlobalBlockIds]
            },
            Resources = record.Resources,
            Blobs = blobs
        };
        return await ApplyCoreAsync(manifest, actor, operationId ?? Guid.NewGuid().ToString("N"),
            cancellationToken, authorize, persist: operationId is not null,
            requestDigest: digest, recordedBirdFiles: _state.LoadGenerationIncludes(generation)).ConfigureAwait(false);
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

    /// <summary>Stops the confirmation timer and releases the coordinator.</summary>
    /// <returns>A task completing when the confirmation timer has returned.</returns>
    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        if (_confirmationTimer is not null)
        {
            await _confirmationTimer.ConfigureAwait(false);
        }

        _confirmationCancellation?.Dispose();
        _stopping.Dispose();
        _gate.Dispose();
    }

    /// <summary>
    /// Applies all desired interfaces from a manifest and collects per-interface results.
    /// </summary>
    /// <param name="current">Previously applied state, or null for a fresh daemon.</param>
    /// <param name="manifest">Manifest containing desired interfaces.</param>
    /// <param name="cancellationToken">Token passed to interface reads and writes.</param>
    /// <param name="recovery">The checkpoint that owns the interface mutations.</param>
    /// <returns>Results for every interface that was applied.</returns>
    /// <exception cref="OperationCanceledException">An interface operation is canceled.</exception>
    private async Task<List<InterfaceApplyResult>> ApplyInterfacesAsync(
        StateSnapshot? current,
        ApplyManifest manifest,
        ApplyRecoveryRecord recovery,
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
            var result = await ApplyTrackedInterfaceAsync(desired, previous, recovery, cancellationToken)
                .ConfigureAwait(false);
            results.Add(result);
        }

        return results;
    }

    /// <summary>
    /// Deletes interfaces that existed in the previous state but are absent from the new manifest.
    /// </summary>
    /// <param name="current">Previously applied state, or null when there is nothing to delete.</param>
    /// <param name="manifest">Manifest containing the desired interface names.</param>
    /// <param name="cancellationToken">Token passed to interface reads and writes.</param>
    /// <param name="recovery">The checkpoint that owns the interface deletions.</param>
    /// <returns>A task that completes after obsolete interfaces have been deleted.</returns>
    /// <exception cref="OperationCanceledException">An interface deletion is canceled.</exception>
    private async Task DeleteObsoleteInterfacesAsync(
        StateSnapshot? current,
        ApplyManifest manifest,
        ApplyRecoveryRecord recovery,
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
            await ApplyTrackedInterfaceAsync(removal, previous, recovery, cancellationToken).ConfigureAwait(false);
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
    /// Completes the active state after its confirmation decision is durable.
    /// </summary>
    /// <param name="state">State snapshot to copy.</param>
    /// <returns>New state snapshot with the requested pending confirmation.</returns>
    private static StateSnapshot CompleteStateConfirmation(StateSnapshot state)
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
            Pending = null,
            Drift = state.Drift,
            LastApply = state.LastApply is { } prior ? new LastApplySummary
            {
                OperationId = prior.OperationId,
                Actor = prior.Actor,
                AppliedAt = prior.AppliedAt,
                Changed = prior.Changed,
                Result = "succeeded"
            } : null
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
    /// Generates the deployable single BIRD configuration from a manifest and verified blobs.
    /// </summary>
    /// <param name="manifest">Manifest with desired blocks, assets and disabled global block identifiers.</param>
    /// <param name="blobs">Verified source bytes keyed by SHA-256 hash.</param>
    /// <param name="recordedIncludes">Archived node inputs for historical replay, when applicable.</param>
    /// <returns>The flattened configuration and its retained node inputs.</returns>
    /// <exception cref="ApplyException">BIRD configuration cannot be assembled.</exception>
    private BirdGeneratedConfig GenerateStandalone(
        ApplyManifest manifest,
        IReadOnlyDictionary<string, byte[]> blobs,
        IReadOnlyDictionary<string, byte[]>? recordedIncludes = null)
    {
        try
        {
            var generated = BirdConfigGenerator.Generate(
                _configuration.NodeName,
                _configuration.Bird.Root,
                _configuration.Bird.ConfigFile,
                manifest.Bird.Blocks,
                manifest.Bird.DisabledGlobalBlockIds,
                manifest.Bird.Assets,
                blobs);
            return PrepareBirdCandidate(generated, recordedIncludes);
        }
        catch (Exception exception) when (exception is BirdConfigurationException or IOException or UnauthorizedAccessException)
        {
            throw new ApplyException("validation_failed", exception.Message, exception);
        }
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

        if ((manifest.Options?.CommitConfirmSeconds ?? _configuration.Network.CommitConfirmSeconds) is < 1 or > 3600)
        {
            throw new ApplyException("invalid_manifest", "Commit-confirm timeout must be between 1 and 3600 seconds.");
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
    /// <param name="resources">New desired secrets and tunnels to retain.</param>
    /// <param name="previous">Previously applied state, or null when there is nothing to prune.</param>
    private void PruneSecrets(DesiredResources resources, StateSnapshot? previous)
    {
        var previousSecrets = previous?.Resources?.Secrets;
        if (previousSecrets is null || previousSecrets.Count == 0)
        {
            return;
        }

        var desired = new HashSet<string>(
            resources.Secrets.Select(static item => item.Id),
            StringComparer.Ordinal);
        var referenced = CollectTunnelSecretReferences(resources.Tunnels);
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
        Message = "Network persistence refresh failed.")]
    private static partial void LogPersistenceRefreshFailed(ILogger logger, Exception exception);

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

    /// <summary>Records that the host BIRD service started after network reconciliation.</summary>
    /// <param name="logger">The coordinator logger.</param>
    [LoggerMessage(EventId = 19, Level = LogLevel.Information, Message = "Started the BIRD service after network reconciliation.")]
    private static partial void LogBirdStarted(ILogger logger);

    /// <summary>Records a failed BIRD startup attempt that the next automatic cycle can retry.</summary>
    /// <param name="logger">The coordinator logger.</param>
    /// <param name="exception">The startup or reload failure.</param>
    [LoggerMessage(EventId = 20, Level = LogLevel.Warning, Message = "Could not bring BIRD online. Automatic reconciliation will retry.")]
    private static partial void LogBirdStartupFailed(ILogger logger, Exception exception);

    /// <summary>Records a WireGuard tunnel skipped after its reconcile deadline.</summary>
    /// <param name="logger">The coordinator logger.</param>
    /// <param name="resource">The tunnel name.</param>
    [LoggerMessage(EventId = 21, Level = LogLevel.Warning, Message = "WireGuard reconcile timed out for {Resource}; skipping until the next cycle.")]
    private static partial void LogReconcileTunnelTimedOut(ILogger logger, string resource);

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

    /// <summary>Logs the size of a node's network inventory at debug level.</summary>
    /// <param name="logger">The logger receiving the inventory summary.</param>
    /// <param name="nodeName">The node that provided the inventory.</param>
    /// <param name="interfaceCount">The number of interface states returned.</param>
    /// <param name="tunnelCount">The number of tunnel states returned.</param>
    [LoggerMessage(EventId = 121, Level = LogLevel.Debug,
        Message = "Read network inventory for {NodeName} ({InterfaceCount} interfaces, {TunnelCount} tunnels).")]
    private static partial void LogNetworkInventoryRead(ILogger logger, string nodeName, int interfaceCount, int tunnelCount);
}
