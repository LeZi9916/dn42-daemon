namespace Dn42Daemon.Security.Gpg
{
    /// <summary>
    /// Parsed gpg --status-fd output lines.
    /// </summary>
    internal sealed class GpgStatus
    {
        /// <summary>The prefix that marks a machine-readable gpg status line.</summary>
        private const string StatusPrefix = "[GNUPG:] ";

        /// <summary>The tokenized status entries parsed from standard error.</summary>
        private readonly List<string[]> _entries;

        /// <summary>
        /// Initializes a new instance of the <see cref="GpgStatus"/> class.
        /// </summary>
        /// <param name="entries">The tokenized status entries.</param>
        private GpgStatus(List<string[]> entries)
        {
            _entries = entries;
        }

        /// <summary>Parses gpg status lines from captured standard error output.</summary>
        /// <param name="standardError">The raw standard error text emitted by gpg.</param>
        /// <returns>The parsed status entries.</returns>
        public static GpgStatus Parse(string standardError)
        {
            var entries = new List<string[]>();
            if (!string.IsNullOrEmpty(standardError))
            {
                foreach (var rawLine in standardError.Split('\n'))
                {
                    var line = rawLine.TrimEnd('\r');
                    if (!line.StartsWith(StatusPrefix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var tokens = line[StatusPrefix.Length..].Split(
                        ' ',
                        StringSplitOptions.RemoveEmptyEntries);

                    if (tokens.Length > 0)
                    {
                        entries.Add(tokens);
                    }
                }
            }

            return new GpgStatus(entries);
        }

        /// <summary>Checks whether any status entry has the specified keyword.</summary>
        /// <param name="keyword">The status keyword to find.</param>
        /// <returns><see langword="true"/> when the keyword is present; otherwise, <see langword="false"/>.</returns>
        public bool Contains(string keyword)
        {
            return Find(keyword) is not null;
        }

        /// <summary>Reads a token from the first status entry with the specified keyword.</summary>
        /// <param name="keyword">The status keyword to find.</param>
        /// <param name="tokenIndex">The zero-based token index to read.</param>
        /// <returns>The token value, or <see langword="null"/> when it is unavailable.</returns>
        public string? FirstToken(string keyword, int tokenIndex)
        {
            var entry = Find(keyword);
            if (entry is not null && entry.Length > tokenIndex && !string.IsNullOrEmpty(entry[tokenIndex]))
            {
                return entry[tokenIndex];
            }

            return null;
        }

        /// <summary>Reads the last token from the first status entry with the specified keyword.</summary>
        /// <param name="keyword">The status keyword to find.</param>
        /// <returns>The last token, or <see langword="null"/> when it is unavailable.</returns>
        public string? LastToken(string keyword)
        {
            var entry = Find(keyword);
            if (entry is not null && entry.Length > 1 && !string.IsNullOrEmpty(entry[^1]))
            {
                return entry[^1];
            }

            return null;
        }

        /// <summary>Finds the first status entry with the specified keyword.</summary>
        /// <param name="keyword">The status keyword to find.</param>
        /// <returns>The tokenized entry, or <see langword="null"/> when no entry matches.</returns>
        public string[]? Find(string keyword)
        {
            foreach (var entry in _entries)
            {
                if (string.Equals(entry[0], keyword, StringComparison.Ordinal))
                {
                    return entry;
                }
            }

            return null;
        }

        /// <summary>Gets all parsed status entries in the order they were emitted.</summary>
        public IReadOnlyList<string[]> Entries => _entries;
    }
}
