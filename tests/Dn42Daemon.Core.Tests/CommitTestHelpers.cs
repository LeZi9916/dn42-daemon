using Dn42Daemon.Core.Networking;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Minimal deterministic <see cref="TimeProvider"/> used to drive the commit-confirm deadline.
    /// </summary>
    public sealed class CommitFakeTimeProvider : TimeProvider
    {
        private readonly object _gate = new();
        private readonly List<CommitFakeTimer> _timers = [];
        private DateTimeOffset _utcNow;

        public CommitFakeTimeProvider(DateTimeOffset start)
        {
            _utcNow = start;
        }

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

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
        public void SetUtcNow(DateTimeOffset value)
        {
            lock (_gate)
            {
                _utcNow = value;
            }
        }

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

        private sealed class CommitFakeTimer : ITimer
        {
            private readonly CommitFakeTimeProvider _owner;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private DateTimeOffset _dueTime = DateTimeOffset.MaxValue;
            private TimeSpan _period = Timeout.InfiniteTimeSpan;
            private bool _disposed;

            public CommitFakeTimer(CommitFakeTimeProvider owner, TimerCallback callback, object? state)
            {
                _owner = owner;
                _callback = callback;
                _state = state;
            }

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

            public void Dispose()
            {
                lock (_owner._gate)
                {
                    _disposed = true;
                    _dueTime = DateTimeOffset.MaxValue;
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    public sealed class CommitRecordingRollbackExecutor : INetworkRollbackExecutor
    {
        public List<NetworkCommand> Executed { get; } = [];

        public bool ThrowOnExecute { get; set; }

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

    public static class CommitSampleSnapshots
    {
        public static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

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

    public sealed class CommitTempDirectory : IDisposable
    {
        public CommitTempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "dn42-commit-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string GetFilePath(string name)
        {
            return System.IO.Path.Combine(Path, name);
        }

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
