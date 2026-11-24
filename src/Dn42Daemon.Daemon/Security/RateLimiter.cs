using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Daemon.Security
{
    public sealed class RateLimiter
    {
        private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
        private readonly TimeProvider _timeProvider;
        private readonly string? _statePath;
        private readonly string? _lockPath;

        public RateLimiter(TimeProvider? timeProvider = null)
            : this(null, timeProvider)
        {
        }

        public RateLimiter(string? statePath, TimeProvider? timeProvider = null)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            if (!string.IsNullOrWhiteSpace(statePath))
            {
                _statePath = Path.GetFullPath(statePath);
                _lockPath = _statePath + ".lock";
            }
        }

        public bool TryAcquire(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            return _statePath is null
                ? TryAcquireMemory(key, limit, window, out retryAfter)
                : TryAcquireFile(key, limit, window, out retryAfter);
        }

        public void Reset(string key)
        {
            _windows.TryRemove(key, out _);
            if (_statePath is null)
            {
                return;
            }

            try
            {
                using var stateLock = AcquireFileLock();
                var state = ReadFileState();
                if (state.Remove(key))
                {
                    WriteFileState(state);
                }
            }
            catch (IOException)
            {
            }
        }

        private bool TryAcquireMemory(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
        {
            var now = _timeProvider.GetUtcNow();
            var current = _windows.GetOrAdd(key, _ => new Window(now, 0));
            lock (current)
            {
                return Apply(current, now, limit, window, out retryAfter);
            }
        }

        private bool TryAcquireFile(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
        {
            var now = _timeProvider.GetUtcNow();
            try
            {
                using var stateLock = AcquireFileLock();
                var state = ReadFileState();
                Prune(state, now);
                var current = state.TryGetValue(key, out var existing)
                    ? existing
                    : new Window(now, 0);
                var allowed = Apply(current, now, limit, window, out retryAfter);
                state[key] = current;
                WriteFileState(state);
                return allowed;
            }
            catch (IOException)
            {
                // A locked or unwritable limiter file must not take the daemon down.
                return TryAcquireMemory(key, limit, window, out retryAfter);
            }
        }

        private static bool Apply(
            Window current,
            DateTimeOffset now,
            int limit,
            TimeSpan window,
            out TimeSpan retryAfter)
        {
            lock (current)
            {
                if (now - current.Start >= window)
                {
                    current.Start = now;
                    current.Count = 0;
                }

                if (current.Count >= limit)
                {
                    retryAfter = window - (now - current.Start);
                    return false;
                }

                current.Count++;
                retryAfter = TimeSpan.Zero;
                return true;
            }
        }

        private FileStream AcquireFileLock()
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

            throw new IOException("Unable to acquire the rate limiter lock.");
        }

        private Dictionary<string, Window> ReadFileState()
        {
            var state = new Dictionary<string, Window>(StringComparer.Ordinal);
            if (!File.Exists(_statePath))
            {
                return state;
            }

            foreach (var line in File.ReadLines(_statePath))
            {
                var fields = line.Split('\t');
                if (fields.Length != 3 ||
                    !long.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks) ||
                    !int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
                {
                    continue;
                }

                state[fields[0]] = new Window(new DateTimeOffset(ticks, TimeSpan.Zero), count);
            }

            return state;
        }

        private void WriteFileState(Dictionary<string, Window> state)
        {
            var builder = new StringBuilder();
            foreach (var pair in state)
            {
                builder.Append(pair.Key)
                    .Append('\t')
                    .Append(pair.Value.Start.UtcTicks.ToString(CultureInfo.InvariantCulture))
                    .Append('\t')
                    .Append(pair.Value.Count.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            var temporary = _statePath + ".tmp." + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, builder.ToString(), new UTF8Encoding(false));
            File.Move(temporary, _statePath!, overwrite: true);
        }

        private static void Prune(Dictionary<string, Window> state, DateTimeOffset now)
        {
            var cutoff = now.AddDays(-1);
            foreach (var key in state.Where(pair => pair.Value.Start < cutoff).Select(static pair => pair.Key).ToList())
            {
                state.Remove(key);
            }
        }

        private sealed class Window
        {
            public Window(DateTimeOffset start, int count)
            {
                Start = start;
                Count = count;
            }

            public DateTimeOffset Start { get; set; }

            public int Count { get; set; }
        }
    }
}
