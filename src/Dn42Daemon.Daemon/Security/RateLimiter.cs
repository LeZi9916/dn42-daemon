using System.Collections.Concurrent;

namespace Dn42Daemon.Daemon.Security
{
    public sealed class RateLimiter
    {
        private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
        private readonly TimeProvider _timeProvider;

        public RateLimiter(TimeProvider? timeProvider = null)
        {
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public bool TryAcquire(string key, int limit, TimeSpan window, out TimeSpan retryAfter)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);

            var now = _timeProvider.GetUtcNow();
            var current = _windows.GetOrAdd(key, _ => new Window(now, 0));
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

        public void Reset(string key)
        {
            _windows.TryRemove(key, out _);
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
