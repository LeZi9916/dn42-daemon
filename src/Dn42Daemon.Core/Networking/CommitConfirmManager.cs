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
        /// <summary>
        /// Stores the  gate.
        /// </summary>
        private readonly object _gate = new();
        /// <summary>
        /// Stores the  time provider.
        /// </summary>
        private readonly TimeProvider _timeProvider;
        /// <summary>
        /// Stores the  options.
        /// </summary>
        private readonly CommitConfirmOptions _options;
        /// <summary>
        /// Stores the  store.
        /// </summary>
        private readonly ICommitConfirmStore _store;
        /// <summary>
        /// Stores the  rollback executor.
        /// </summary>
        private readonly INetworkRollbackExecutor _rollbackExecutor;
        /// <summary>
        /// Stores the  pending.
        /// </summary>
        private PendingCommit? _pending;
        /// <summary>
        /// Stores the  pending source.
        /// </summary>
        private CancellationTokenSource? _pendingSource;
        /// <summary>
        /// Stores the  expiry completion.
        /// </summary>
        private TaskCompletionSource<CommitConfirmOutcome>? _expiryCompletion;
        /// <summary>
        /// Stores the  disposed.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the CommitConfirmManager class.
        /// </summary>
        /// <param name="timeProvider">The time provider.</param>
        /// <param name="rollbackExecutor">The rollback executor.</param>
        /// <param name="options">The options.</param>
        /// <param name="store">The store.</param>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Gets the default timeout.
        /// </summary>
        public TimeSpan DefaultTimeout => _options.Timeout;

        /// <summary>
        /// Gets or sets the last error.
        /// </summary>
        public string? LastError { get; private set; }

        /// <summary>
        /// Gets the pending.
        /// </summary>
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

        /// <summary>
        /// Performs the arm operation.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="summary">The summary.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Performs the wait for timeout rollback operation.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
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

        /// <summary>
        /// Performs the confirm operation.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Performs the cancel operation.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public Task<CommitConfirmOutcome> CancelAsync(
            string operationId,
            CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(operationId);
            return ExpireAsync(operationId, CommitConfirmOutcome.Cancelled, cancellationToken);
        }

        /// <summary>
        /// Rolls back the expired.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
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

        /// <summary>
        /// Restores the commit confirm manager.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Releases the resources used by the instance.
        /// </summary>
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

        /// <summary>
        /// Starts the expiry locked.
        /// </summary>
        /// <param name="pending">The pending.</param>
        /// <param name="delay">The delay.</param>
        private void StartExpiryLocked(PendingCommit pending, TimeSpan delay)
        {
            var completion = new TaskCompletionSource<CommitConfirmOutcome>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var source = new CancellationTokenSource();
            _expiryCompletion = completion;
            _pendingSource = source;
            _ = RunExpiryAsync(pending, completion, delay, source.Token);
        }

        /// <summary>
        /// Runs the expiry.
        /// </summary>
        /// <param name="pending">The pending.</param>
        /// <param name="completion">The completion.</param>
        /// <param name="delay">The delay.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Performs the expire operation.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="successOutcome">The success outcome.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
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

        /// <summary>
        /// Rolls back the commit confirm manager.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="successOutcome">The success outcome.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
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

        /// <summary>
        /// Attempts to take pending locked.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="pending">The pending.</param>
        /// <param name="source">The source.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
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

        /// <summary>
        /// Disposes the pending source.
        /// </summary>
        /// <param name="source">The source.</param>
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

        /// <summary>
        /// Creates the document.
        /// </summary>
        /// <param name="pending">The pending.</param>
        /// <returns>The result of the operation.</returns>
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

        /// <summary>
        /// Performs the throw if disposed operation.
        /// </summary>
        /// <exception cref="ObjectDisposedException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private void ThrowIfDisposed()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }
    }
}
