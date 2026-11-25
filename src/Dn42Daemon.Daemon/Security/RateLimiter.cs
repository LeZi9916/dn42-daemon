using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Daemon.Security
{
    /// <summary>
    /// Enforces per-key rate limits with optional cross-process state persistence.
    /// </summary>
    public sealed class RateLimiter
    {
        /// <summary>
        /// The in-memory rate-limit windows.
        /// </summary>
        private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);

        /// <summary>
        /// The clock used for window calculations.
        /// </summary>
        private readonly TimeProvider _timeProvider;

        /// <summary>
        /// The optional path of the persisted rate-limit state file.
        /// </summary>
        private readonly string? _statePath;

        /// <summary>
        /// The optional path of the file used to serialize state access.
        /// </summary>
        private readonly string? _lockPath;

        /// <summary>
        /// Initializes a new in-memory instance of the <see cref="RateLimiter"/> class.
        /// </summary>
        /// <param name="timeProvider">The optional clock used for window calculations.</param>
        public RateLimiter(TimeProvider? timeProvider = null)
            : this(null, timeProvider)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RateLimiter"/> class with optional persistence.
        /// </summary>
        /// <param name="statePath">The optional path used to persist rate-limit state across restarts.</param>
        /// <param name="timeProvider">The optional clock used for window calculations.</param>
        public RateLimiter(string? statePath, TimeProvider? timeProvider = null)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
            if (!string.IsNullOrWhiteSpace(statePath))
            {
                _statePath = Path.GetFullPath(statePath);
                _lockPath = _statePath + ".lock";
            }
        }

        /// <summary>
        /// Attempts to consume one request from a key's rate-limit window.
        /// </summary>
        /// <param name="key">The key to rate limit.</param>
        /// <param name="limit">The maximum number of requests per window.</param>
        /// <param name="window">The length of the rate-limit window.</param>
        /// <param name="retryAfter">When this method returns, the time until another request is allowed.</param>
        /// <returns><see langword="true"/> when the request is allowed; otherwise <see langword="false"/>.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="key"/> is empty or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="limit"/> is less than one.</exception>
        public bool TryAcquire(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
            return _statePath is null
                ? TryAcquireMemory(key, limit, window, out retryAfter)
                : TryAcquireFile(key, limit, window, out retryAfter);
        }

        /// <summary>
        /// Clears the rate-limit window for a key.
        /// </summary>
        /// <param name="key">The key whose window should be cleared.</param>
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

        /// <summary>
        /// Attempts to consume a request using in-memory state.
        /// </summary>
        /// <param name="key">The key to rate limit.</param>
        /// <param name="limit">The maximum number of requests per window.</param>
        /// <param name="window">The length of the rate-limit window.</param>
        /// <param name="retryAfter">When this method returns, the time until another request is allowed.</param>
        /// <returns><see langword="true"/> when the request is allowed; otherwise <see langword="false"/>.</returns>
        private bool TryAcquireMemory(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
        {
            var now = _timeProvider.GetUtcNow();
            var current = _windows.GetOrAdd(key, _ => new Window(now, 0));
            lock (current)
            {
                return Apply(current, now, limit, window, out retryAfter);
            }
        }

        /// <summary>
        /// Attempts to consume a request using persisted state, falling back to memory on I/O failure.
        /// </summary>
        /// <param name="key">The key to rate limit.</param>
        /// <param name="limit">The maximum number of requests per window.</param>
        /// <param name="window">The length of the rate-limit window.</param>
        /// <param name="retryAfter">When this method returns, the time until another request is allowed.</param>
        /// <returns><see langword="true"/> when the request is allowed; otherwise <see langword="false"/>.</returns>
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

        /// <summary>
        /// Applies the rate-limit rule to a window and returns whether the request is allowed.
        /// </summary>
        /// <param name="current">The window to update.</param>
        /// <param name="now">The current time.</param>
        /// <param name="limit">The maximum number of requests per window.</param>
        /// <param name="window">The length of the rate-limit window.</param>
        /// <param name="retryAfter">When this method returns, the time until another request is allowed.</param>
        /// <returns><see langword="true"/> when the request is allowed; otherwise <see langword="false"/>.</returns>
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

        /// <summary>
        /// Acquires the file lock used to serialize state access across processes.
        /// </summary>
        /// <returns>The opened lock stream.</returns>
        /// <exception cref="IOException">Thrown when the lock cannot be acquired.</exception>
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

        /// <summary>
        /// Reads the rate-limit state from the configured file.
        /// </summary>
        /// <returns>The state dictionary read from disk.</returns>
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

        /// <summary>
        /// Persists the rate-limit state to the configured file.
        /// </summary>
        /// <param name="state">The state to persist.</param>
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

        /// <summary>
        /// Removes windows older than one day from the persisted state.
        /// </summary>
        /// <param name="state">The state to prune.</param>
        /// <param name="now">The current time.</param>
        private static void Prune(Dictionary<string, Window> state, DateTimeOffset now)
        {
            var cutoff = now.AddDays(-1);
            foreach (var key in state.Where(pair => pair.Value.Start < cutoff).Select(static pair => pair.Key).ToList())
            {
                state.Remove(key);
            }
        }

        /// <summary>
        /// Represents a single rate-limit window for a key.
        /// </summary>
        private sealed class Window
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="Window"/> class.
            /// </summary>
            /// <param name="start">The start time of the window.</param>
            /// <param name="count">The number of requests already consumed.</param>
            public Window(DateTimeOffset start, int count)
            {
                Start = start;
                Count = count;
            }

            /// <summary>
            /// Gets or sets the start time of the window.
            /// </summary>
            public DateTimeOffset Start { get; set; }

            /// <summary>
            /// Gets or sets the number of requests already consumed.
            /// </summary>
            public int Count { get; set; }
        }
    }
}
