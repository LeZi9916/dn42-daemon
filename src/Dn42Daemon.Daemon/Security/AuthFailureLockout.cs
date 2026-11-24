using System.Globalization;
using System.Text;

namespace Dn42Daemon.Daemon.Security
{
    public sealed class AuthFailureLockout
    {
        private const int Threshold = 5;
        private static readonly TimeSpan s_failureWindow = TimeSpan.FromMinutes(15);
        private static readonly TimeSpan s_lockoutDuration = TimeSpan.FromMinutes(15);

        private readonly string? _statePath;
        private readonly string? _lockPath;
        private readonly TimeProvider _timeProvider;
        private readonly Dictionary<string, State> _memory = new(StringComparer.Ordinal);

        public AuthFailureLockout(string? statePath = null, TimeProvider? timeProvider = null)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            if (!string.IsNullOrWhiteSpace(statePath))
            {
                _statePath = Path.GetFullPath(statePath);
                _lockPath = _statePath + ".lock";
            }
        }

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

        private sealed class State
        {
            public State(int failures, DateTimeOffset lastFailureAt, DateTimeOffset? lockedUntil)
            {
                Failures = failures;
                LastFailureAt = lastFailureAt;
                LockedUntil = lockedUntil;
            }

            public int Failures { get; set; }

            public DateTimeOffset LastFailureAt { get; set; }

            public DateTimeOffset? LockedUntil { get; set; }
        }
    }
}
