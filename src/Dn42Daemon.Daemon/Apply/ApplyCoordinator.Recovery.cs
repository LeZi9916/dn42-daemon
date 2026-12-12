using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Networking;
using Dn42Daemon.Core.Networking.Persistence;
using Microsoft.Extensions.Logging;

namespace Dn42Daemon.Daemon.Apply;

/// <summary>Durable mutation recovery and commit confirmation.</summary>
public sealed partial class ApplyCoordinator
{
    /// <summary>Creates an admission receipt before an authenticated request can change the node.</summary>
    /// <param name="id">Operation identifier.</param>
    /// <param name="actor">Verified operator.</param>
    /// <param name="digest">Digest identifying the operation and request.</param>
    /// <returns>The new receipt.</returns>
    private ApiApplyRecord CreateReceipt(string id, string actor, string digest)
    {
        return new ApiApplyRecord { OperationId = id, Actor = actor, RequestDigest = digest, StartedAt = _time.GetUtcNow() };
    }

    /// <summary>Checks the existing receipt before a write can be retried.</summary>
    /// <param name="id">Operation identifier.</param>
    /// <param name="actor">Verified operator.</param>
    /// <param name="digest">Stable digest of the request.</param>
    /// <returns>The known outcome, or null if this is a new operation.</returns>
    /// <exception cref="ApplyException">The ID was used for a different request or actor.</exception>
    private OperationSnapshot? FindDuplicate(string id, string actor, string digest)
    {
        var prior = _apiJournal.Read(id);
        if (prior is null)
        {
            return null;
        }

        if (!string.Equals(prior.Actor, actor, StringComparison.Ordinal) ||
            !string.Equals(prior.RequestDigest, digest, StringComparison.Ordinal))
        {
            throw new ApplyException("operation_conflict", "The operation ID belongs to a different request.");
        }

        return ResolveApiOutcome(prior);
    }

    /// <summary>Rejects a new write while the previous one needs confirmation or recovery.</summary>
    /// <param name="state">Currently published state.</param>
    /// <exception cref="ApplyException">The node cannot safely accept a new mutation.</exception>
    private void EnsureWritesAvailable(StateSnapshot? state)
    {
        if (_legacyPendingId is not null ||
            _currentRecovery is { Phase: not ApplyRecoveryPhase.AwaitingConfirmation })
        {
            throw new ApplyException("recovery_required", "Resolve the interrupted operation before making another change.");
        }

        if (_currentRecovery is not null || state?.Pending is not null)
        {
            throw new ApplyException("pending_confirmation", "Another network change is awaiting confirmation.");
        }
    }

    /// <summary>Creates a private before-image container for a newly admitted mutation.</summary>
    /// <param name="id">The operation identifier.</param>
    /// <param name="state">The current applied state, or null if no generation exists.</param>
    /// <returns>The new recovery record.</returns>
    private ApplyRecoveryRecord CreateRecovery(string id, StateSnapshot? state)
    {
        return new ApplyRecoveryRecord { OperationId = id, Backend = _persistence.Name, PreviousState = state };
    }

    /// <summary>Persists the applied state and synchronizes its containing directory.</summary>
    /// <param name="state">The state to publish, or null to restore an uninitialized node.</param>
    /// <exception cref="IOException">The active state could not be durably changed.</exception>
    private void SaveActiveState(StateSnapshot? state)
    {
        if (state is null)
        {
            _state.ClearState();
        }
        else
        {
            _state.SaveState(state);
        }

        DurableApplyFile.SyncDirectory(_state.Root);
    }

    /// <summary>Verifies or recovers the on-disk checkpoint before bringing the node online.</summary>
    /// <param name="cancellationToken">The startup cancellation token.</param>
    /// <returns>A task completing after recovery or deferral pending confirmation.</returns>
    private async Task RecoverStartupAsync(CancellationToken cancellationToken)
    {
        var state = _state.LoadState();
        ApplyRecoveryRecord? recovery;
        CommitConfirmDocument? legacy;
        try
        {
            recovery = _recovery.Read();
            legacy = recovery is null ? new FileCommitConfirmStore(_legacyCommitPath).Load() : null;
        }
        catch (Exception exception) when (exception is IOException or System.Text.Json.JsonException or NetworkManagementException)
        {
            _legacyPendingId = state?.Pending?.OperationId ?? "recovery-unreadable";
            _operations.Create(_legacyPendingId, OperationState.RecoveryRequired);
            LogApplyFailed(_logger, exception, _legacyPendingId);
            return;
        }

        if (recovery is null)
        {
            if (state?.Pending is not null || legacy is not null)
            {
                _legacyPendingId = state?.Pending?.OperationId ?? legacy?.OperationId ?? "legacy-commit-confirm";
                _operations.Create(_legacyPendingId, OperationState.RecoveryRequired);
                LogLegacyRecoveryRequired(_logger, _legacyPendingId);
            }

            return;
        }

        _currentRecovery = recovery;
        if (recovery.Phase == ApplyRecoveryPhase.Committed)
        {
            await CommitRecoveryAsync(recovery, cancellationToken).ConfigureAwait(false);
        }
        else if (recovery.Phase == ApplyRecoveryPhase.AwaitingConfirmation &&
                 recovery.Pending is { } pending && state?.Pending?.OperationId == recovery.OperationId &&
                 state.CurrentGeneration == recovery.CandidateGeneration && pending.Deadline > _time.GetUtcNow())
        {
            _operations.Create(recovery.OperationId, OperationState.AwaitingConfirmation);
            ScheduleConfirmation(pending);
        }
        else if (recovery.Phase != ApplyRecoveryPhase.RecoveryRequired)
        {
            await RollbackRecoveryAsync(recovery, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _operations.Create(recovery.OperationId, OperationState.RecoveryRequired);
        }
    }

    /// <summary>Attaches a deadline to a provisional operation without running mutations outside the gate.</summary>
    /// <param name="pending">The persisted confirmation information.</param>
    private void ScheduleConfirmation(PendingConfirmation pending)
    {
        StopConfirmation();
        _confirmationCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        _confirmationTimer = ExpireConfirmationAsync(pending, _confirmationCancellation.Token);
    }

    /// <summary>Cancels a deadline that is no longer needed.</summary>
    private void StopConfirmation()
    {
        _confirmationCancellation?.Cancel();
        _confirmationCancellation?.Dispose();
        _confirmationCancellation = null;
    }

    /// <summary>Rolls back only the matching operation when its persisted deadline passes.</summary>
    /// <param name="pending">The confirmation originally scheduled.</param>
    /// <param name="cancellationToken">The coordinator shutdown token.</param>
    /// <returns>A task completing when the timer has expired or shutdown was requested.</returns>
    private async Task ExpireConfirmationAsync(PendingConfirmation pending, CancellationToken cancellationToken)
    {
        try
        {
            var delay = pending.Deadline - _time.GetUtcNow();
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, _time, cancellationToken).ConfigureAwait(false);
            }

            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_currentRecovery is { Phase: ApplyRecoveryPhase.AwaitingConfirmation } recovery &&
                    recovery.OperationId == pending.OperationId)
                {
                    await RollbackRecoveryAsync(recovery, CancellationToken.None).ConfigureAwait(false);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            LogApplyFailed(_logger, exception, pending.OperationId);
        }
    }

    /// <summary>Completes or compensates the matching operation after checking current authorization.</summary>
    /// <param name="operationId">The selected operation identifier.</param>
    /// <param name="rollback">Whether to cancel rather than confirm.</param>
    /// <param name="authorize">Optional current SSH account authorization check.</param>
    /// <param name="cancellationToken">Token for waiting on admission.</param>
    /// <returns>The operation's recorded result.</returns>
    /// <exception cref="ApplyException">The operation does not exist or authorization failed.</exception>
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
            var current = _currentRecovery;
            if (current is null || current.OperationId != operationId)
            {
                return GetOperation(operationId, string.Empty, isAdmin: true)
                    ?? throw new ApplyException("operation_not_found", "The operation was not found.");
            }

            if (current.Phase == ApplyRecoveryPhase.Committed)
            {
                return await CommitRecoveryAsync(current, cancellationToken).ConfigureAwait(false);
            }

            if (rollback || current.Pending is { } pending && pending.Deadline <= _time.GetUtcNow())
            {
                return await RollbackRecoveryAsync(current, cancellationToken).ConfigureAwait(false);
            }

            if (current.Phase != ApplyRecoveryPhase.AwaitingConfirmation)
            {
                return GetOperation(operationId, string.Empty, isAdmin: true)
                    ?? throw new ApplyException("recovery_required", "The operation cannot be confirmed without recovery.");
            }

            return await CommitRecoveryAsync(current, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Durably commits a candidate before removing its recovery and pruning material.</summary>
    /// <param name="recovery">The candidate operation.</param>
    /// <param name="cancellationToken">Token for post-commit cleanup.</param>
    /// <returns>The terminal or recovery-required outcome.</returns>
    private async Task<OperationSnapshot> CommitRecoveryAsync(
        ApplyRecoveryRecord recovery, CancellationToken cancellationToken)
    {
        StateSnapshot? state;
        OperationSnapshot result;
        try
        {
            state = _state.LoadState();
            if (recovery.CandidateGeneration is { } generation &&
                (state?.CurrentGeneration != generation || state.LastApply?.OperationId != recovery.OperationId))
            {
                throw new InvalidDataException("The durable commit does not match the active node state.");
            }

            recovery.Phase = ApplyRecoveryPhase.Committed;
            _recovery.Save(recovery);
            if (state?.Pending?.OperationId == recovery.OperationId)
            {
                state = CompleteStateConfirmation(state);
                SaveActiveState(state);
            }

            result = RecordRecoveryOutcome(recovery, OperationState.Succeeded, state);
            _recovery.Clear();
            _currentRecovery = null;
            StopConfirmation();
        }
        catch (Exception exception)
        {
            LogApplyFailed(_logger, exception, recovery.OperationId);
            return MarkRecoveryRequired(recovery, preserveCommit: true);
        }

        try
        {
            if (state is not null && recovery.CandidateGeneration is not null)
            {
                PruneSecrets(state.Resources, recovery.PreviousState);
                _state.PruneGenerations(_configuration.Storage.KeepGenerations, state.CurrentGeneration);
            }

            await CleanupInactiveBackendsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            LogInactiveBackendCleanupFailed(_logger, exception);
        }

        return result;
    }

    /// <summary>Restores the checkpoints of an interrupted, failed or timed-out mutation.</summary>
    /// <param name="recovery">Private before-images and inverses to restore.</param>
    /// <param name="cancellationToken">Token for compensating the write.</param>
    /// <returns>The terminal outcome or an explicit recovery-required status.</returns>
    private async Task<OperationSnapshot> RollbackRecoveryAsync(
        ApplyRecoveryRecord recovery, CancellationToken cancellationToken)
    {
        var clean = true;
        if (recovery.SecretsTouched)
        {
            await TryRestoreAsync(() =>
            {
                foreach (var (id, value) in recovery.PreviousSecrets)
                {
                    if (value is null)
                    {
                        _state.DeleteSecret(id);
                    }
                    else
                    {
                        _state.PutSecret(id, value);
                    }
                }

                return Task.CompletedTask;
            }).ConfigureAwait(false);
        }

        foreach (var tunnel in recovery.Tunnels.AsEnumerable().Reverse())
        {
            await TryRestoreAsync(async () =>
            {
                var provider = _tunnels.Get(tunnel.Target.Kind);
                if (tunnel.Previous is { } previous)
                {
                    await provider.ApplyAsync(previous, cancellationToken).ConfigureAwait(false);
                    if (!MatchesRecoverableTunnel(await provider.ReadAsync(previous.Name, cancellationToken).ConfigureAwait(false), previous))
                    {
                        throw new InvalidDataException("The tunnel did not return to its saved configuration.");
                    }
                }
                else
                {
                    await provider.DeleteAsync(tunnel.Target.Name, cancellationToken).ConfigureAwait(false);
                    if (await provider.ReadAsync(tunnel.Target.Name, cancellationToken).ConfigureAwait(false) is not null)
                    {
                        throw new InvalidDataException("A provisional tunnel still exists.");
                    }
                }
            }).ConfigureAwait(false);
        }

        if (recovery.PreviousInterfaces.Count != 0)
        {
            await TryRestoreAsync(async () =>
            {
                if (await InterfacesRestoredAsync(recovery, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                var commands = recovery.InterfaceInverse.Select(static command =>
                    NetworkCommand.Create(command.FileName, command.Arguments, command.Description, bestEffort: true)).ToList();
                var executor = new ProcessRollbackExecutor(_processRunner);
                await executor.ExecuteAsync(commands, cancellationToken).ConfigureAwait(false);
                if (!await InterfacesRestoredAsync(recovery, cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidDataException("An interface did not return to its saved state.");
                }
            }).ConfigureAwait(false);
        }

        if (recovery.Persistence is { } persistence)
        {
            await TryRestoreAsync(async () =>
            {
                if (!string.Equals(recovery.Backend, _persistence.Name, StringComparison.Ordinal) ||
                    !(await _persistence.RollbackAsync(persistence, cancellationToken).ConfigureAwait(false)).Succeeded)
                {
                    throw new InvalidDataException("The saved persistence backend could not be restored.");
                }
            }).ConfigureAwait(false);
        }

        if (recovery.PreviousBird is { } bird)
        {
            await TryRestoreAsync(async () =>
            {
                await BirdConfigApplier.RestoreAsync(
                    _configuration.Bird.Root, _configuration.Bird.ConfigFile, bird, cancellationToken,
                    _configuration.Bird.ConfigReadGroup).ConfigureAwait(false);
                // On cold boot the restored files will be read when BIRD starts.
                if (_birdStartupPending && !await _birdService.IsRunningAsync(cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                if (!bird.ContainsKey(_configuration.Bird.ConfigFile))
                {
                    throw new InvalidDataException("The previous live BIRD configuration could not be verified.");
                }

                await _reloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        if (!clean)
        {
            return MarkRecoveryRequired(recovery, preserveCommit: false);
        }

        try
        {
            SaveActiveState(recovery.PreviousState);
            var result = RecordRecoveryOutcome(recovery, OperationState.RolledBack, recovery.PreviousState);
            if (recovery.CandidateGeneration is { } candidate)
            {
                _state.DiscardGeneration(candidate);
            }

            _recovery.Clear();
            _currentRecovery = null;
            StopConfirmation();
            return result;
        }
        catch (Exception exception)
        {
            LogRollbackFailed(_logger, exception);
            return MarkRecoveryRequired(recovery, preserveCommit: false);
        }

        async Task TryRestoreAsync(Func<Task> restore)
        {
            try
            {
                await restore().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                clean = false;
                LogRollbackFailed(_logger, exception);
            }
        }
    }

    /// <summary>Checks each interface against its observed pre-mutation values.</summary>
    /// <param name="recovery">The saved before-images.</param>
    /// <param name="cancellationToken">Token for querying live interfaces.</param>
    /// <returns>Whether all saved states match the node.</returns>
    private async Task<bool> InterfacesRestoredAsync(ApplyRecoveryRecord recovery, CancellationToken cancellationToken)
    {
        foreach (var previous in recovery.PreviousInterfaces.Values)
        {
            var live = await _interfaces.ReadAsync(new InterfaceDesired
            {
                Id = previous.Name,
                Name = previous.Name,
                Kind = previous.Kind
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (live.Exists != previous.Exists || previous.Exists &&
                (live.Up != previous.Up || live.Mtu != previous.Mtu || !SameInterfaceAddresses(live, previous)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Compares restorable addresses, excluding the kernel's link-local addresses.</summary>
    /// <param name="live">Current live interface.</param>
    /// <param name="expected">Original live snapshot.</param>
    /// <returns>Whether the managed comparison confirms restoration.</returns>
    private static bool SameInterfaceAddresses(NetworkInterfaceState live, NetworkInterfaceState expected)
    {
        static IEnumerable<string> Comparable(IEnumerable<string> addresses)
        {
            return addresses.Where(static address =>
                !address.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase) &&
                !address.StartsWith("169.254.", StringComparison.Ordinal));
        }

        return new HashSet<string>(Comparable(live.Addresses), StringComparer.Ordinal).SetEquals(Comparable(expected.Addresses));
    }

    /// <summary>Stops automatic changes while preserving a checkpoint for explicit recovery.</summary>
    /// <param name="recovery">The unresolved operation.</param>
    /// <param name="preserveCommit">Whether the decision to commit must remain irreversible.</param>
    /// <returns>The recovery-required status to report.</returns>
    private OperationSnapshot MarkRecoveryRequired(ApplyRecoveryRecord recovery, bool preserveCommit)
    {
        if (!preserveCommit)
        {
            recovery.Phase = ApplyRecoveryPhase.RecoveryRequired;
            try
            {
                _recovery.Save(recovery);
            }
            catch (Exception exception)
            {
                LogApplyOutcomeWriteFailed(_logger, exception, recovery.OperationId);
            }
        }

        var result = _operations.Update(recovery.OperationId, OperationState.RecoveryRequired, 100,
            error: "The node needs recovery. Automatic changes are suspended.");
        try
        {
            PersistApiOutcome(_apiJournal.Read(recovery.OperationId), result);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            LogApplyOutcomeWriteFailed(_logger, exception, recovery.OperationId);
        }

        return result;
    }

    /// <summary>Records an outcome before the private journal can be cleared.</summary>
    /// <param name="recovery">The operation whose state has been processed.</param>
    /// <param name="state">The operation's new lifecycle state.</param>
    /// <param name="deployed">The associated active node state.</param>
    /// <returns>The durable result.</returns>
    private OperationSnapshot RecordRecoveryOutcome(
        ApplyRecoveryRecord recovery, OperationState state, StateSnapshot? deployed)
    {
        var operation = _operations.Update(recovery.OperationId, state, 100, new ApplyResult
        {
            OperationId = recovery.OperationId,
            Changed = recovery.Changed,
            State = deployed,
            Pending = deployed?.Pending
        });
        if (_apiJournal.Read(recovery.OperationId) is { } receipt)
        {
            _apiJournal.Write(receipt with { Outcome = operation });
            _operations.ReleaseCompleted(operation);
        }

        return operation;
    }

    /// <summary>Persists interface commands and the original state before each live command runs.</summary>
    /// <param name="desired">The requested interface mutation.</param>
    /// <param name="previous">The prior managed interface declaration.</param>
    /// <param name="recovery">The active recovery journal.</param>
    /// <param name="cancellationToken">Token for interacting with the interface.</param>
    /// <returns>The live change result.</returns>
    private async Task<InterfaceApplyResult> ApplyTrackedInterfaceAsync(
        InterfaceDesired desired, InterfaceDesired? previous, ApplyRecoveryRecord recovery,
        CancellationToken cancellationToken)
    {
        NetworkInterfaceState? snapshot = null;
        var context = new InterfaceApplyContext
        {
            PreviouslyManagedAddresses = previous is null
                ? []
                : [.. previous.Addresses.Where(static address => address.Owned).Select(static address => address.Cidr)],
            BeforeCommand = inverse =>
            {
                recovery.PreviousInterfaces.TryAdd(desired.Name, snapshot!);
                recovery.InterfaceInverse.InsertRange(0, inverse);
                _recovery.Save(recovery);
            }
        };
        snapshot = await _interfaces.ReadAsync(desired, context, cancellationToken).ConfigureAwait(false);
        return await _interfaces.ApplyAsync(desired, snapshot, context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Verifies read-only adoptions and plans recoverable mutations for the other tunnels.</summary>
    /// <param name="state">Previously applied state.</param>
    /// <param name="manifest">New desired model.</param>
    /// <param name="cancellationToken">Token for live-state reads.</param>
    /// <returns>Tunnel changes whose prior state can be recovered.</returns>
    /// <exception cref="ApplyException">A tunnel cannot be adopted or does not have recoverable managed settings.</exception>
    private async Task<List<TunnelRecoveryRecord>> PrepareTunnelsAsync(
        StateSnapshot? state, ApplyManifest manifest, CancellationToken cancellationToken)
    {
        var desired = manifest.Resources.Tunnels
            .Where(static tunnel => tunnel.DesiredState != DesiredPresence.Absent)
            .ToDictionary(static tunnel => tunnel.Name, StringComparer.Ordinal);
        var previous = (state?.Resources.Tunnels ?? [])
            .Where(static tunnel => tunnel.DesiredState != DesiredPresence.Absent)
            .ToDictionary(static tunnel => tunnel.Name, StringComparer.Ordinal);
        var result = new List<TunnelRecoveryRecord>();
        HashSet<string>? liveNames = null;
        foreach (var name in desired.Keys.Concat(previous.Keys).Distinct(StringComparer.Ordinal))
        {
            var old = previous.GetValueOrDefault(name);
            var next = desired.GetValueOrDefault(name);
            var target = next ?? new TunnelDesired { Id = old!.Id, Name = name, Kind = old.Kind, DesiredState = DesiredPresence.Absent };
            if (old is not null && old.Kind != target.Kind)
            {
                throw new ApplyException("tunnel_kind_conflict", "Remove a tunnel before changing its protocol.");
            }

            var provider = _tunnels.Get(target.Kind);
            var live = await provider.ReadAsync(name, cancellationToken).ConfigureAwait(false);
            if (old is null && target.AdoptExisting)
            {
                if (live is null && liveNames is null)
                {
                    var inventory = await _interfaces.ReadAllAsync([], new InterfaceApplyContext
                    {
                        IpExecutablePath = _configuration.Tools.IpBinary
                    }, cancellationToken).ConfigureAwait(false);
                    liveNames = inventory.Select(static item => item.Name).ToHashSet(StringComparer.Ordinal);
                }

                if (live is not null || liveNames?.Contains(name) == true)
                {
                    var wasManagedAsInterface = state?.Resources.Interfaces.Any(item =>
                        item.Name == name && item.DesiredState != DesiredPresence.Absent) == true;
                    if (wasManagedAsInterface ||
                        !await provider.MatchesForAdoptionAsync(target, ResolveProposedSecret, cancellationToken).ConfigureAwait(false))
                    {
                        throw new ApplyException("tunnel_adoption_mismatch",
                            $"Tunnel '{name}' could not be verified against the proposed settings and keys.");
                    }

                    // The generation registers ownership. With no live write, rollback only restores the prior generation.
                    continue;
                }
            }

            if (live is not null && (old is null || !MatchesRecoverableTunnel(live, old)))
            {
                throw new ApplyException("tunnel_state_unverifiable", "The existing tunnel does not have a recoverable managed state.");
            }

            if (live is null && next is null)
            {
                continue;
            }

            result.Add(new TunnelRecoveryRecord { Target = target, Previous = live is null ? null : old });
        }

        return result;

        string? ResolveProposedSecret(string id)
        {
            if (manifest.SecretValues.TryGetValue(id, out var proposed))
            {
                return proposed;
            }

            return _state.TryGetSecret(id, out var stored) ? stored : null;
        }
    }

    /// <summary>Checks the observable part of a managed tunnel against its saved configuration.</summary>
    /// <param name="live">The current live tunnel, if present.</param>
    /// <param name="expected">The recorded managed configuration and secret references.</param>
    /// <returns>Whether the link and any WireGuard peers match.</returns>
    private static bool MatchesRecoverableTunnel(TunnelLiveState? live, TunnelDesired expected)
    {
        if (live is null || live.Kind != expected.Kind || !TunnelMatches(live, expected))
        {
            return false;
        }

        if (expected.WireGuard is not { } settings)
        {
            return true;
        }

        if (settings.Peers.Count != live.Peers.Count)
        {
            return false;
        }

        foreach (var peer in settings.Peers)
        {
            var observed = live.Peers.FirstOrDefault(candidate => candidate.PublicKey == peer.PublicKey);
            if (observed is null || !new HashSet<string>(peer.AllowedIps, StringComparer.Ordinal).SetEquals(observed.AllowedIps))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Executes tunnel transitions after recording their before-images.</summary>
    /// <param name="tunnels">The prepared changes.</param>
    /// <param name="recovery">The active recovery journal.</param>
    /// <param name="cancellationToken">The token for live operations.</param>
    /// <returns>A task completing when the transitions finish.</returns>
    private async Task ApplyPreparedTunnelsAsync(
        IEnumerable<TunnelRecoveryRecord> tunnels, ApplyRecoveryRecord recovery, CancellationToken cancellationToken)
    {
        foreach (var tunnel in tunnels)
        {
            recovery.Tunnels.Add(tunnel);
            _recovery.Save(recovery);
            var provider = _tunnels.Get(tunnel.Target.Kind);
            if (tunnel.Target.DesiredState == DesiredPresence.Absent)
            {
                await provider.DeleteAsync(tunnel.Target.Name, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await provider.ApplyAsync(tunnel.Target, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Writes interface persistence after the backend durably supplies its backups.</summary>
    /// <param name="interfaces">The interfaces to persist.</param>
    /// <param name="recovery">The active recovery checkpoint.</param>
    /// <param name="cancellationToken">The token for file operations.</param>
    /// <returns>A task completing when persistence finishes.</returns>
    private async Task ApplyPersistenceAsync(
        IReadOnlyList<InterfaceDesired> interfaces, ApplyRecoveryRecord recovery, CancellationToken cancellationToken)
    {
        var context = new PersistenceApplyContext
        {
            BeforeCommit = snapshot =>
            {
                recovery.Persistence = snapshot;
                _recovery.Save(recovery);
            }
        };
        var result = await _persistence.ApplyAsync(interfaces, context, cancellationToken).ConfigureAwait(false);
        foreach (var warning in result.Warnings)
        {
            LogPersistenceWarning(_logger, warning);
        }
    }

    /// <summary>Captures live BIRD files before publishing validated files and reloading the daemon.</summary>
    /// <param name="candidate">The exact BIRD snapshot that passed validation.</param>
    /// <param name="recovery">The active recovery checkpoint.</param>
    /// <param name="reload">Whether BIRD must reload its configuration.</param>
    /// <param name="cancellationToken">Token for writing and reloading.</param>
    /// <returns>A task completing when BIRD has been updated.</returns>
    private async Task ApplyBirdAsync(
        BirdGeneratedConfig candidate, ApplyRecoveryRecord recovery, bool reload, CancellationToken cancellationToken)
    {
        recovery.PreviousBird = new Dictionary<string, byte[]>(BirdConfigApplier.Capture(
            _configuration.Bird.Root, _configuration.Bird.ConfigFile), StringComparer.Ordinal);
        _recovery.Save(recovery);
        await BirdConfigApplier.ApplyAsync(_configuration.Bird.Root, candidate, cancellationToken, _configuration.Bird.ConfigReadGroup)
            .ConfigureAwait(false);
        if (reload)
        {
            await _reloader.ReloadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Resolves node-local includes into an immutable candidate.</summary>
    /// <param name="candidate">Generated project files.</param>
    /// <param name="recorded">An optional historical generation with already captured includes.</param>
    /// <returns>The prepared candidate used for both validation and deployment.</returns>
    private BirdGeneratedConfig PrepareBirdCandidate(
        BirdGeneratedConfig candidate, IReadOnlyDictionary<string, byte[]>? recorded = null)
    {
        return BirdIncludePolicy.PrepareStandalone(
            candidate, _configuration.NodeName, _configuration.Bird.Root, _configuration.Bird.AllowedNodeIncludes, recorded);
    }

    /// <summary>Checks whether a candidate has the same bytes as the current generation, including node-local inputs.</summary>
    /// <param name="state">Current generation metadata.</param>
    /// <param name="candidate">The prepared files.</param>
    /// <param name="cancellationToken">Token checked while comparing files.</param>
    /// <returns>Whether the generated content is identical.</returns>
    /// <exception cref="IOException">A generation file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">A generation file cannot be accessed.</exception>
    /// <exception cref="OperationCanceledException">The comparison was canceled.</exception>
    private bool CandidateMatchesGeneration(
        StateSnapshot? state, BirdGeneratedConfig candidate, CancellationToken cancellationToken)
    {
        Span<byte> expectedBuffer = stackalloc byte[ComparisonBufferSize];
        Span<byte> candidateBuffer = stackalloc byte[ComparisonBufferSize];
        var count = 0;
        foreach (var (relativePath, storedPath) in _state.EnumerateGenerationFilePaths(state?.CurrentGeneration ?? 0))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!candidate.Files.TryGetValue(relativePath, out var content))
            {
                return false;
            }

            using var expected = File.OpenRead(storedPath);
            using var proposed = new MemoryStream(content, writable: false);
            if (!ContentsMatch(expected, proposed, expectedBuffer, candidateBuffer, cancellationToken))
            {
                return false;
            }

            count++;
        }

        return count == candidate.Files.Count;
    }

    /// <summary>Records an interrupted legacy confirmation that cannot be recovered automatically.</summary>
    /// <param name="logger">The logger receiving the diagnostic.</param>
    /// <param name="operationId">The operation that requires an operator.</param>
    [LoggerMessage(EventId = 120, Level = LogLevel.Error,
        Message = "Legacy pending operation {OperationId} requires local recovery before changes can resume.")]
    private static partial void LogLegacyRecoveryRequired(ILogger logger, string operationId);
}
