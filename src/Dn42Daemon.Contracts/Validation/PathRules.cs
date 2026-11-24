using System.Text.RegularExpressions;

namespace Dn42Daemon.Contracts.Validation
{

    public static partial class PathRules
    {
        private static readonly HashSet<string> s_reservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        public static bool TryNormalizeRelativePath(string? path, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(path) || path.Length > 512)
            {
                return false;
            }

            if (path.Contains('\\', StringComparison.Ordinal) ||
                path.Contains('\0', StringComparison.Ordinal) ||
                path.StartsWith('/') ||
                path.EndsWith('/') ||
                path.Contains("//", StringComparison.Ordinal))
            {
                return false;
            }

            var segments = path.Split('/');
            foreach (var segment in segments)
            {
                if (segment.Length == 0 || segment is "." or "..")
                {
                    return false;
                }

                if (segment.EndsWith('.') || segment.EndsWith(' '))
                {
                    return false;
                }

                var baseName = segment.Split('.')[0];
                if (s_reservedWindowsNames.Contains(baseName))
                {
                    return false;
                }

                if (segment.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0)
                {
                    return false;
                }
            }

            normalized = string.Join('/', segments);
            return true;
        }

        public static bool IsUnderDirectory(string normalizedPath, string directory)
        {
            return normalizedPath.StartsWith(directory + "/", StringComparison.Ordinal) ||
                   string.Equals(normalizedPath, directory, StringComparison.Ordinal);
        }

        public static bool IsValidBlockId(string? id)
        {
            return !string.IsNullOrEmpty(id) && BlockIdRegex().IsMatch(id);
        }

        public static bool IsValidInterfaceName(string? name)
        {
            return !string.IsNullOrEmpty(name) && InterfaceNameRegex().IsMatch(name);
        }

        public static bool IsValidNodeName(string? name)
        {
            return !string.IsNullOrEmpty(name) && NodeNameRegex().IsMatch(name);
        }

        public static bool IsValidAssetPath(string? path)
        {
            if (!TryNormalizeRelativePath(path, out var normalized))
            {
                return false;
            }

            return normalized.StartsWith("assets/", StringComparison.Ordinal) &&
                   normalized.Length > "assets/".Length;
        }

        public static bool IsValidDnsName(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 253)
            {
                return false;
            }

            return DnsNameRegex().IsMatch(value);
        }

        [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
        private static partial Regex BlockIdRegex();

        [GeneratedRegex("^[A-Za-z0-9_.-]{1,15}$", RegexOptions.CultureInvariant)]
        private static partial Regex InterfaceNameRegex();

        [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,31}$", RegexOptions.CultureInvariant)]
        private static partial Regex NodeNameRegex();

        [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?$", RegexOptions.CultureInvariant)]
        private static partial Regex DnsNameRegex();
    }
}
