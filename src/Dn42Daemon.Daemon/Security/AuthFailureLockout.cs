using System.Globalization;
using System.Text;

namespace Dn42Daemon.Daemon.Security
{
    /// <summary>
    /// Tracks authentication failures and temporarily locks keys that exceed the failure threshold.
    /// </summary>
    public sealed class AuthFailureLockout
    {
        /// <summary>
        /// The number of failures required to trigger a lockout.
        /// </summary>
        private const int Threshold = 5;

        /// <summary>
        /// The window in which failures are counted.
        /// </summary>
        private static readonly TimeSpan s_failureWindow = TimeSpan.FromMinutes(15);

        /// <summary>
        /// The duration of a lockout once triggered.
        /// </summary>
        private static readonly TimeSpan s_lockoutDuration = TimeSpan.FromMinutes(15);

        /// <summary>
        /// The optional path of the persisted lockout state file.
        /// </summary>
        private readonly string? _statePath;

        /// <summary>
        /// The optional path of the file used to serialize state access.
        /// </summary>
        private readonly string? _lockPath;

        /// <summary>
        /// The clock used for lockout decisions.
        /// </summary>
        private readonly TimeProvider _timeProvider;

        /// <summary>
        /// The in-memory lockout state used when no state file is configured.
        /// </summary>
        private readonly Dictionary<string, State> _memory = new(StringComparer.Ordinal);

        /// <summary>
        /// Initializes a new instance of the <see cref="AuthFailureLockout"/> class.
        /// </summary>
        /// <param name="statePath">The optional path used to persist lockout state across restarts.</param>
        /// <param name="timeProvider">The optional clock used for lockout decisions.</param>
        public AuthFailureLockout(string? statePath = null, TimeProvider? timeProvider = null)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            if (!string.IsNullOrWhiteSpace(statePath))
            {
                _statePath = Path.GetFullPath(statePath);
                _lockPath = _statePath + ".lock";
            }
        }

        /// <summary>
        /// Determines whether a key is currently locked.
        /// </summary>
        /// <param name="key">The authentication key to check.</param>
        /// <param name="lockedUntil">When this method returns, the time until which the key is locked.</param>
        /// <returns><see langword="true"/> when the key is locked; otherwise <see langword="false"/>.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> is empty or whitespace.</exception>
        public bool IsLocked(string key, out DateTimeOffset lockedUntil)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            lockedUntil = default;
            var now = _timeProvider.GetUtcNow();
            try
            {
                using var fileLock = _statePath is null ? null : AcquireLock();
                var state = Load();
                if (!state.TryGetValue(key, out var value) || value.LockedUntil is null)
                {
                    return false;
                }

                if (value.LockedUntil <= now)
                {
                    state.Remove(key);
                    if (_statePath is not null)
                    {
                        Save(state);
                    }

                    return false;
                }

                lockedUntil = value.LockedUntil.Value;
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        /// <summary>
        /// Records an authentication failure for a key.
        /// </summary>
        /// <param name="key">The authentication key that failed.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> is empty or whitespace.</exception>
        public void RecordFailure(string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            var now = _timeProvider.GetUtcNow();
            try
            {
                using var fileLock = _statePath is null ? null : AcquireLock();
                var state = Load();
                if (!state.TryGetValue(key, out var value))
                {
                    value = new State(0, now, null);
                }

                if (now - value.LastFailureAt > s_failureWindow)
                {
                    value = new State(0, now, null);
                }

                value.Failures++;
                value.LastFailureAt = now;
                if (value.Failures >= Threshold)
                {
                    value.LockedUntil = now + s_lockoutDuration;
                }

                state[key] = value;
                if (_statePath is not null)
                {
                    Save(state);
                }
            }
            catch (IOException)
            {
            }
        }

        /// <summary>
        /// Clears the failure history and lockout for a key after a successful authentication.
        /// </summary>
        /// <param name="key">The authentication key that succeeded.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> is empty or whitespace.</exception>
        public void RecordSuccess(string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            try
            {
                using var fileLock = _statePath is null ? null : AcquireLock();
                var state = Load();
                if (state.Remove(key) && _statePath is not null)
                {
                    Save(state);
                }
            }
            catch (IOException)
            {
            }
        }

        /// <summary>
        /// Loads the lockout state from the configured file or from memory.
        /// </summary>
        /// <returns>The loaded state dictionary.</returns>
        private Dictionary<string, State> Load()
        {
            if (_statePath is null)
            {
                return _memory;
            }

            var state = new Dictionary<string, State>(StringComparer.Ordinal);
            if (!File.Exists(_statePath))
            {
                return state;
            }

            foreach (var line in File.ReadLines(_statePath))
            {
                var fields = line.Split('\t');
                if (fields.Length != 4 ||
                    !int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var failures) ||
                    !long.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lastTicks) ||
                    !long.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lockedTicks))
                {
                    continue;
                }

                state[fields[0]] = new State(
                    failures,
                    new DateTimeOffset(lastTicks, TimeSpan.Zero),
                    lockedTicks == 0 ? null : new DateTimeOffset(lockedTicks, TimeSpan.Zero));
            }

            return state;
        }

        /// <summary>
        /// Persists the lockout state to the configured file.
        /// </summary>
        /// <param name="state">The state to persist.</param>
        private void Save(Dictionary<string, State> state)
        {
            var builder = new StringBuilder();
            foreach (var pair in state)
            {
                builder.Append(pair.Key)
                    .Append('\t')
                    .Append(pair.Value.Failures.ToString(CultureInfo.InvariantCulture))
                    .Append('\t')
                    .Append(pair.Value.LastFailureAt.UtcTicks.ToString(CultureInfo.InvariantCulture))
                    .Append('\t')
                    .Append((pair.Value.LockedUntil?.UtcTicks ?? 0).ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            var temporary = _statePath + ".tmp." + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, builder.ToString(), new UTF8Encoding(false));
            File.Move(temporary, _statePath!, overwrite: true);
        }

        /// <summary>
        /// Acquires the file lock used to serialize state access across processes.
        /// </summary>
        /// <returns>The opened lock stream.</returns>
        /// <exception cref="IOException">Thrown when the lock cannot be acquired.</exception>
        private FileStream AcquireLock()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_statePath!)!);
            for (var attempt = 0; attempt < 100; attempt++)
            {
                try
                {
                    return new FileStream(_lockPath!, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) when (attempt < 99)
                {
                    Thread.Sleep(10);
                }
            }

            throw new IOException("Unable to acquire the authentication lockout file.");
        }

        /// <summary>
        /// Represents the failure count and lockout deadline for a single key.
        /// </summary>
        private sealed class State
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="State"/> class.
            /// </summary>
            /// <param name="failures">The number of recorded failures.</param>
            /// <param name="lastFailureAt">The time of the most recent failure.</param>
            /// <param name="lockedUntil">The lockout deadline, or null when not locked.</param>
            public State(int failures, DateTimeOffset lastFailureAt, DateTimeOffset? lockedUntil)
            {
                Failures = failures;
                LastFailureAt = lastFailureAt;
                LockedUntil = lockedUntil;
            }

            /// <summary>
            /// Gets or sets the number of recorded failures.
            /// </summary>
            public int Failures { get; set; }

            /// <summary>
            /// Gets or sets the time of the most recent failure.
            /// </summary>
            public DateTimeOffset LastFailureAt { get; set; }

            /// <summary>
            /// Gets or sets the lockout deadline, or null when not locked.
            /// </summary>
            public DateTimeOffset? LockedUntil { get; set; }
        }
    }
}
