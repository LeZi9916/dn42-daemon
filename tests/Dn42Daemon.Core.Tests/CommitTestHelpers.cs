using Dn42Daemon.Core.Networking;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Minimal deterministic <see cref="TimeProvider"/> used to drive the commit-confirm deadline.
    /// </summary>
    public sealed class CommitFakeTimeProvider : TimeProvider
    {
        /// <summary>
        /// Stores the _gate value used by tests.
        /// </summary>
        private readonly object _gate = new();
        /// <summary>
        /// Stores the _timers value used by tests.
        /// </summary>
        private readonly List<CommitFakeTimer> _timers = [];
        /// <summary>
        /// Stores the _utcNow value used by tests.
        /// </summary>
        private DateTimeOffset _utcNow;

        /// <summary>
        /// Initializes a new instance of the CommitFakeTimeProvider class.
        /// </summary>
        /// <param name="start">The start.</param>
        public CommitFakeTimeProvider(DateTimeOffset start)
        {
            _utcNow = start;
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
            lock (_gate)
            {
                return _utcNow;
            }
        }

        /// <summary>
        /// Moves the clock without firing timers, emulating a wall-clock jump.
        /// </summary>
        /// <param name="value">The value.</param>
        public void SetUtcNow(DateTimeOffset value)
        {
            lock (_gate)
            {
                _utcNow = value;
            }
        }

        /// <summary>
        /// Performs advance.
        /// </summary>
        /// <param name="delta">The delta.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the requested operation cannot be completed.</exception>
        public void Advance(TimeSpan delta)
        {
            if (delta < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(delta));
            }

            DateTimeOffset target;
            lock (_gate)
            {
                target = _utcNow + delta;
            }

            while (true)
            {
                CommitFakeTimer? next = null;
                lock (_gate)
                {
                    foreach (var timer in _timers)
                    {
                        if (timer.DueTime <= target && (next is null || timer.DueTime < next.DueTime))
                        {
                            next = timer;
                        }
                    }

                    if (next is null)
                    {
                        _utcNow = target;
                        return;
                    }

                    _utcNow = next.DueTime;
                }

                next.Fire();
            }
        }

        /// <summary>
        /// Creates timer.
        /// </summary>
        /// <param name="callback">The callback.</param>
        /// <param name="state">The state.</param>
        /// <param name="dueTime">The due time.</param>
        /// <param name="period">The period.</param>
        /// <returns>The computed result.</returns>
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            ArgumentNullException.ThrowIfNull(callback);

            var timer = new CommitFakeTimer(this, callback, state);
            lock (_gate)
            {
                timer.Schedule(dueTime, period);
                _timers.Add(timer);
            }

            return timer;
        }

        /// <summary>
        /// Provides the commit fake timer implementation used by tests.
        /// </summary>
        private sealed class CommitFakeTimer : ITimer
        {
            /// <summary>
            /// Stores the _owner value used by tests.
            /// </summary>
            private readonly CommitFakeTimeProvider _owner;
            /// <summary>
            /// Stores the _callback value used by tests.
            /// </summary>
            private readonly TimerCallback _callback;
            /// <summary>
            /// Stores the _state value used by tests.
            /// </summary>
            private readonly object? _state;
            /// <summary>
            /// Stores the _dueTime value used by tests.
            /// </summary>
            private DateTimeOffset _dueTime = DateTimeOffset.MaxValue;
            /// <summary>
            /// Stores the _period value used by tests.
            /// </summary>
            private TimeSpan _period = Timeout.InfiniteTimeSpan;
            /// <summary>
            /// Stores the _disposed value used by tests.
            /// </summary>
            private bool _disposed;

            /// <summary>
            /// Initializes a new instance of the CommitFakeTimer class.
            /// </summary>
            /// <param name="owner">The owner.</param>
            /// <param name="callback">The callback.</param>
            /// <param name="state">The state.</param>
            public CommitFakeTimer(CommitFakeTimeProvider owner, TimerCallback callback, object? state)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
            }

            /// <summary>
            /// Gets the due time.
            /// </summary>
            public DateTimeOffset DueTime
            {
                get
                {
                    lock (_owner._gate)
                    {
                        return _disposed ? DateTimeOffset.MaxValue : _dueTime;
                    }
                }
            }

            /// <summary>
            /// Performs schedule.
            /// </summary>
            /// <param name="dueTime">The due time.</param>
            /// <param name="period">The period.</param>
            public void Schedule(TimeSpan dueTime, TimeSpan period)
            {
                lock (_owner._gate)
                {
                    _period = period;
                    _dueTime = dueTime < TimeSpan.Zero
                        ? DateTimeOffset.MaxValue
                        : _owner._utcNow + dueTime;
                }
            }

            /// <summary>
            /// Performs fire.
            /// </summary>
            public void Fire()
            {
                TimerCallback callback;
                object? state;
                lock (_owner._gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    if (_period <= TimeSpan.Zero)
                    {
                        _dueTime = DateTimeOffset.MaxValue;
                    }
                    else
                    {
                        _dueTime += _period;
                    }

                    callback = _callback;
                    state = _state;
                }

                callback(state);
            }

            /// <summary>
            /// Performs change.
            /// </summary>
            /// <param name="dueTime">The due time.</param>
            /// <param name="period">The period.</param>
            /// <returns>True if the condition is satisfied; otherwise, false.</returns>
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_owner._gate)
                {
                    if (_disposed)
                    {
                        return false;
                    }

                    Schedule(dueTime, period);
                    return true;
                }
            }

            /// <summary>
            /// Releases the resources used by the object.
            /// </summary>
            public void Dispose()
            {
                lock (_owner._gate)
                {
                    _disposed = true;
                    _dueTime = DateTimeOffset.MaxValue;
                }
            }

            /// <summary>
            /// Performs dispose async.
            /// </summary>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>
    /// Provides the commit recording rollback executor implementation used by tests.
    /// </summary>
    public sealed class CommitRecordingRollbackExecutor : INetworkRollbackExecutor
    {
        /// <summary>
        /// Gets the executed.
        /// </summary>
        public List<NetworkCommand> Executed { get; } = [];

        /// <summary>
        /// Gets or sets the throw on execute.
        /// </summary>
        public bool ThrowOnExecute { get; set; }

        /// <summary>
        /// Performs execute async.
        /// </summary>
        /// <param name="commands">The commands.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the requested operation cannot be completed.</exception>
        public Task<NetworkRollbackResult> ExecuteAsync(
            IReadOnlyList<NetworkCommand> commands,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(commands);

            if (ThrowOnExecute)
            {
                throw new InvalidOperationException("rollback executor failure");
            }

            Executed.AddRange(commands);
            return Task.FromResult(new NetworkRollbackResult { Executed = commands.Count });
        }
    }

    /// <summary>
    /// Provides the commit sample snapshots implementation used by tests.
    /// </summary>
    public static class CommitSampleSnapshots
    {
        /// <summary>
        /// Stores the Start value used by tests.
        /// </summary>
        public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        /// <summary>
        /// Performs create.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="cidrs">The collection of cidrs.</param>
        /// <returns>The computed result.</returns>
        public static NetworkSnapshot Create(string operationId = "op-1", params string[] cidrs)
        {
            var addresses = cidrs.Length == 0 ? new[] { "10.100.0.1/32" } : cidrs;
            var commands = addresses
                .Select(static cidr => NetworkCommand.Ip(
                    IpCommandBuilder.DeleteAddress("dn42-dummy0", cidr),
                    $"remove address {cidr}"))
                .ToList();

            return new NetworkSnapshot
            {
                OperationId = operationId,
                CapturedAt = Start,
                RollbackCommands = commands
            };
        }
    }

    /// <summary>
    /// Provides the commit temp directory implementation used by tests.
    /// </summary>
    public sealed class CommitTempDirectory : IDisposable
    {
        /// <summary>
        /// Initializes a new instance of the CommitTempDirectory class.
        /// </summary>
        public CommitTempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "dn42-commit-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        /// <summary>
        /// Gets the path.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Gets file path.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The resulting string.</returns>
        public string GetFilePath(string name)
        {
            return System.IO.Path.Combine(Path, name);
        }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
