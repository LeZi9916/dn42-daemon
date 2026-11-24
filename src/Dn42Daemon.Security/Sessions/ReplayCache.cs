namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Tracks recently used session identifiers and request signatures for the replay window.
    /// </summary>
    internal sealed class ReplayCache
    {
        private readonly Dictionary<string, DateTimeOffset> _sessionIds = new(StringComparer.Ordinal);
        private readonly Dictionary<string, DateTimeOffset> _signatures = new(StringComparer.Ordinal);
        private readonly object _sync = new();
        private readonly TimeSpan _window;

        public ReplayCache(TimeSpan window)
        {
            _window = window;
        }

        public bool ContainsSessionId(string sessionId, DateTimeOffset now)
        {
            lock (_sync)
            {
                Prune(now);
                return _sessionIds.ContainsKey(sessionId);
            }
        }

        public bool ContainsSignature(string signatureHash, DateTimeOffset now)
        {
            lock (_sync)
            {
                Prune(now);
                return _signatures.ContainsKey(signatureHash);
            }
        }

        public void Add(string sessionId, string signatureHash, DateTimeOffset now)
        {
            lock (_sync)
            {
                Prune(now);
                _sessionIds[sessionId] = now;
                _signatures[signatureHash] = now;
            }
        }

        private void Prune(DateTimeOffset now)
        {
            if (_window <= TimeSpan.Zero)
            {
                return;
            }

            Prune(_sessionIds, now);
            Prune(_signatures, now);
        }

        private void Prune(Dictionary<string, DateTimeOffset> entries, DateTimeOffset now)
        {
            if (entries.Count == 0)
            {
                return;
            }

            var cutoff = now - _window;
            var expired = new List<string>();
            foreach (var pair in entries)
            {
                if (pair.Value <= cutoff)
                {
                    expired.Add(pair.Key);
                }
            }

            foreach (var key in expired)
            {
                entries.Remove(key);
            }
        }
    }
}
