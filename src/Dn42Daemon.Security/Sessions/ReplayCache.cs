namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Tracks recently used session identifiers and request signatures for the replay window.
    /// </summary>
    internal sealed class ReplayCache
    {
        /// <summary>Session identifiers recorded within the replay window.</summary>
        private readonly Dictionary<string, DateTimeOffset> _sessionIds = new(StringComparer.Ordinal);
        /// <summary>Signature hashes recorded within the replay window.</summary>
        private readonly Dictionary<string, DateTimeOffset> _signatures = new(StringComparer.Ordinal);
        /// <summary>Lock object that protects the replay dictionaries.</summary>
        private readonly object _sync = new();
        /// <summary>The duration for which entries remain in the replay window.</summary>
        private readonly TimeSpan _window;

        /// <summary>
        /// Initializes a new instance of the <see cref="ReplayCache"/> class.
        /// </summary>
        /// <param name="window">The duration for which entries are retained.</param>
        public ReplayCache(TimeSpan window)
        {
            _window = window;
        }

        /// <summary>Checks whether a session identifier was recorded in the replay window.</summary>
        /// <param name="sessionId">The session identifier to check.</param>
        /// <param name="now">The current timestamp used for pruning.</param>
        /// <returns><see langword="true"/> when the identifier is present; otherwise, <see langword="false"/>.</returns>
        public bool ContainsSessionId(string sessionId, DateTimeOffset now)
        {
            lock (_sync)
            {
                Prune(now);
                return _sessionIds.ContainsKey(sessionId);
            }
        }

        /// <summary>Checks whether a signature hash was recorded in the replay window.</summary>
        /// <param name="signatureHash">The signature hash to check.</param>
        /// <param name="now">The current timestamp used for pruning.</param>
        /// <returns><see langword="true"/> when the hash is present; otherwise, <see langword="false"/>.</returns>
        public bool ContainsSignature(string signatureHash, DateTimeOffset now)
        {
            lock (_sync)
            {
                Prune(now);
                return _signatures.ContainsKey(signatureHash);
            }
        }

        /// <summary>Records a session identifier and signature hash in the replay window.</summary>
        /// <param name="sessionId">The session identifier to record.</param>
        /// <param name="signatureHash">The signature hash to record.</param>
        /// <param name="now">The current timestamp to associate with the entries.</param>
        public void Add(string sessionId, string signatureHash, DateTimeOffset now)
        {
            lock (_sync)
            {
                Prune(now);
                _sessionIds[sessionId] = now;
                _signatures[signatureHash] = now;
            }
        }

        /// <summary>Removes expired entries from both replay dictionaries.</summary>
        /// <param name="now">The current timestamp used to compute the cutoff.</param>
        private void Prune(DateTimeOffset now)
        {
            if (_window <= TimeSpan.Zero)
            {
                return;
            }

            Prune(_sessionIds, now);
            Prune(_signatures, now);
        }

        /// <summary>Removes expired entries from one replay dictionary.</summary>
        /// <param name="entries">The dictionary to prune.</param>
        /// <param name="now">The current timestamp used to compute the cutoff.</param>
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
