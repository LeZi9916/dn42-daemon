namespace Dn42Daemon.Security.Gpg
{
    /// <summary>
    /// Parsed gpg --status-fd output lines.
    /// </summary>
    internal sealed class GpgStatus
    {
        private const string StatusPrefix = "[GNUPG:] ";

        private readonly List<string[]> _entries;

        private GpgStatus(List<string[]> entries)
        {
            _entries = entries;
        }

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

        public bool Contains(string keyword)
        {
            return Find(keyword) is not null;
        }

        public string? FirstToken(string keyword, int tokenIndex)
        {
            var entry = Find(keyword);
            if (entry is not null && entry.Length > tokenIndex && !string.IsNullOrEmpty(entry[tokenIndex]))
            {
                return entry[tokenIndex];
            }

            return null;
        }

        public string? LastToken(string keyword)
        {
            var entry = Find(keyword);
            if (entry is not null && entry.Length > 1 && !string.IsNullOrEmpty(entry[^1]))
            {
                return entry[^1];
            }

            return null;
        }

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

        public IReadOnlyList<string[]> Entries => _entries;
    }
}
