namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Arm / confirm / timeout-rollback supervisor for destructive network changes.
    /// </summary>
    /// <remarks>
    /// The pending operation is persisted through <see cref="ICommitConfirmStore"/> so that a
    /// daemon restart can either restore the remaining window or roll the change back immediately
    /// when the deadline passed while the daemon was down. Disposing the manager keeps the persisted
    /// document (the pending operation must survive a restart) but stops the timeout timer.
    /// </remarks>
    public sealed class CommitConfirmManager : IDisposable
    {
        private readonly object _gate = new();
        private readonly TimeProvider _timeProvider;
        private readonly CommitConfirmOptions _options;
        private readonly ICommitConfirmStore _store;
        private readonly INetworkRollbackExecutor _rollbackExecutor;
        private PendingCommit? _pending;
        private CancellationTokenSource? _pendingSource;
        private TaskCompletionSource<CommitConfirmOutcome>? _expiryCompletion;
        private bool _disposed;

        public CommitConfirmManager(
            TimeProvider timeProvider,
            INetworkRollbackExecutor rollbackExecutor,
            CommitConfirmOptions? options = null,
            ICommitConfirmStore? store = null)
        {
            ArgumentNullException.ThrowIfNull(timeProvider);
            ArgumentNullException.ThrowIfNull(rollbackExecutor);
            _timeProvider = timeProvider;
            _rollbackExecutor = rollbackExecutor;
            _options = options ?? CommitConfirmOptions.Default;
            _store = store ?? new InMemoryCommitConfirmStore();
        }

        public TimeSpan DefaultTimeout => _options.Timeout;

        public string? LastError { get; private set; }

        public PendingCommit? Pending
        {
            get
            {
                lock (_gate)
                {
                    return _pending;
                }
            }
        }

        public Task<PendingCommit> ArmAsync(
            string operationId,
            NetworkSnapshot snapshot,
            TimeSpan? timeout = null,
            string summary = "",
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
            ArgumentNullException.ThrowIfNull(snapshot);
            cancellationToken.ThrowIfCancellationRequested();

            var effectiveTimeout = timeout ?? _options.Timeout;
            if (effectiveTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), "The commit-confirm timeout must be positive.");
            }

            if (effectiveTimeout > _options.MaxTimeout)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(timeout),
                    "The commit-confirm timeout exceeds the configured maximum.");
            }

            lock (_gate)
            {
                ThrowIfDisposed();
                if (_pending is not null)
                {
                    throw new InvalidOperationException(
                        $"Commit-confirm operation '{_pending.OperationId}' is already armed; confirm or cancel it first.");
                }

                var now = _timeProvider.GetUtcNow();
                var pending = new PendingCommit
                {
                    OperationId = operationId,
                    ArmedAt = now,
                    Deadline = now + effectiveTimeout,
                    Summary = summary,
                    Snapshot = snapshot
                };

                StartExpiryLocked(pending, effectiveTimeout);
                _pending = pending;
                _store.Save(CreateDocument(pending));
                return Task.FromResult(pending);
            }
        }

        public Task<CommitConfirmOutcome> WaitForTimeoutRollbackAsync(
            CancellationToken cancellationToken = default)
        {
            lock (_gate)
            {
                return _expiryCompletion is null
                    ? Task.FromResult(CommitConfirmOutcome.NotFound)
                    : _expiryCompletion.Task.WaitAsync(cancellationToken);
            }
        }

        public async Task<CommitConfirmOutcome> ConfirmAsync(
            string operationId,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(operationId);

            var confirmed = false;
            CancellationTokenSource? source = null;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_pending is null ||
                    !string.Equals(_pending.OperationId, operationId, StringComparison.Ordinal))
                {
                    return CommitConfirmOutcome.NotFound;
                }

                if (_timeProvider.GetUtcNow() < _pending.Deadline)
                {
                    _ = TryTakePendingLocked(operationId, out _, out source);
                    confirmed = true;
                }
            }

            if (!confirmed)
            {
                return await ExpireAsync(operationId, CommitConfirmOutcome.TimedOut, cancellationToken)
                    .ConfigureAwait(false);
            }

            DisposePendingSource(source);
            _store.Clear();
            LastError = null;
            return CommitConfirmOutcome.Confirmed;
        }

        public Task<CommitConfirmOutcome> CancelAsync(
            string operationId,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
            return ExpireAsync(operationId, CommitConfirmOutcome.Cancelled, cancellationToken);
        }

        public async Task<CommitConfirmOutcome> RollbackExpiredAsync(
            CancellationToken cancellationToken = default)
        {
            string? operationId = null;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_pending is null)
                {
                    return CommitConfirmOutcome.NotFound;
                }

                if (_timeProvider.GetUtcNow() < _pending.Deadline)
                {
                    return CommitConfirmOutcome.StillPending;
                }

                operationId = _pending.OperationId;
            }

            return await ExpireAsync(operationId, CommitConfirmOutcome.TimedOut, cancellationToken)
                .ConfigureAwait(false);
        }

        public async Task<CommitConfirmRestoreResult> RestoreAsync(
            CancellationToken cancellationToken = default)
        {
            var document = _store.Load();
            if (document is null ||
                string.IsNullOrWhiteSpace(document.OperationId) ||
                document.Snapshot is null)
            {
                if (document is not null)
                {
                    _store.Clear();
                }

                return new CommitConfirmRestoreResult();
            }

            var operationId = document.OperationId;
            var snapshot = document.Snapshot;
            var now = _timeProvider.GetUtcNow();
            if (now >= document.Deadline)
            {
                _store.Clear();
                var expired = await RollbackAsync(snapshot, CommitConfirmOutcome.TimedOut, cancellationToken)
                    .ConfigureAwait(false);
                return new CommitConfirmRestoreResult
                {
                    RolledBackImmediately = true,
                    Outcome = expired
                };
            }

            PendingCommit pending;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_pending is not null)
                {
                    throw new InvalidOperationException(
                        $"Commit-confirm operation '{_pending.OperationId}' is already armed; confirm or cancel it first.");
                }

                pending = new PendingCommit
                {
                    OperationId = operationId,
                    ArmedAt = document.ArmedAt,
                    Deadline = document.Deadline,
                    Summary = document.Summary,
                    Snapshot = snapshot
                };

                StartExpiryLocked(pending, document.Deadline - now);
                _pending = pending;
            }

            return new CommitConfirmRestoreResult { Pending = pending };
        }

        public void Dispose()
        {
            CancellationTokenSource? source;
            TaskCompletionSource<CommitConfirmOutcome>? completion;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                source = _pendingSource;
                _pendingSource = null;
                completion = _expiryCompletion;
                _expiryCompletion = null;

                // The persisted document is intentionally left in place: a restart restores it.
            }

            DisposePendingSource(source);
            completion?.TrySetCanceled();
        }

        private void StartExpiryLocked(PendingCommit pending, TimeSpan delay)
        {
            var completion = new TaskCompletionSource<CommitConfirmOutcome>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new CancellationTokenSource();
            _expiryCompletion = completion;
            _pendingSource = source;
            _ = RunExpiryAsync(pending, completion, delay, source.Token);
        }

        private async Task RunExpiryAsync(
            PendingCommit pending,
            TaskCompletionSource<CommitConfirmOutcome> completion,
            TimeSpan delay,
            CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                completion.TrySetCanceled(cancellationToken);
                return;
            }

            try
            {
                var outcome = await ExpireAsync(
                    pending.OperationId,
                    CommitConfirmOutcome.TimedOut,
                    CancellationToken.None).ConfigureAwait(false);
                completion.TrySetResult(outcome);
            }
            catch (OperationCanceledException)
            {
                completion.TrySetCanceled(cancellationToken);
            }
        }

        private async Task<CommitConfirmOutcome> ExpireAsync(
            string operationId,
            CommitConfirmOutcome successOutcome,
            CancellationToken cancellationToken)
        {
            PendingCommit pending;
            CancellationTokenSource? source;
            lock (_gate)
            {
                if (!TryTakePendingLocked(operationId, out var taken, out var takenSource))
                {
                    return CommitConfirmOutcome.NotFound;
                }

                pending = taken;
                source = takenSource;
            }

            DisposePendingSource(source);
            return await RollbackAsync(pending.Snapshot, successOutcome, cancellationToken).ConfigureAwait(false);
        }

        private async Task<CommitConfirmOutcome> RollbackAsync(
            NetworkSnapshot snapshot,
            CommitConfirmOutcome successOutcome,
            CancellationToken cancellationToken)
        {
            try
            {
                var commands = snapshot.GetRollbackCommands();
                var result = await _rollbackExecutor.ExecuteAsync(commands, cancellationToken).ConfigureAwait(false);
                LastError = result.Succeeded ? null : string.Join("; ", result.Failures);
                return result.Succeeded ? successOutcome : CommitConfirmOutcome.Failed;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                LastError = exception.Message;
                return CommitConfirmOutcome.Failed;
            }
            finally
            {
                _store.Clear();
            }
        }

        private bool TryTakePendingLocked(
            string operationId,
            out PendingCommit pending,
            out CancellationTokenSource? source)
        {
            pending = null!;
            source = null;
            if (_pending is null ||
                !string.Equals(_pending.OperationId, operationId, StringComparison.Ordinal))
            {
                return false;
            }

            pending = _pending;
            source = _pendingSource;
            _pending = null;
            _pendingSource = null;
            return true;
        }

        private static void DisposePendingSource(CancellationTokenSource? source)
        {
            if (source is null)
            {
                return;
            }

            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            source.Dispose();
        }

        private static CommitConfirmDocument CreateDocument(PendingCommit pending)
        {
            return new CommitConfirmDocument
            {
                OperationId = pending.OperationId,
                ArmedAt = pending.ArmedAt,
                Deadline = pending.Deadline,
                Summary = pending.Summary,
                Snapshot = pending.Snapshot
            };
        }

        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }
    }
}
