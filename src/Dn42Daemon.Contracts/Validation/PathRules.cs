using System.Text.RegularExpressions;

namespace Dn42Daemon.Contracts.Validation
{

    /// <summary>
    /// Validation helpers for relative paths and identifiers.
    /// </summary>
    public static partial class PathRules
    {
        /// <summary>
        /// Contains the Windows reserved device names rejected in relative path segments.
        /// </summary>
        private static readonly HashSet<string> s_reservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        /// <summary>
        /// Validates and normalizes a forward-slash relative path, rejecting unsafe segments.
        /// </summary>
        /// <param name="path">The relative path to validate.</param>
        /// <param name="normalized">When this method returns true, contains the normalized path; otherwise, an empty string.</param>
        /// <returns>True if the path is safe and was normalized; otherwise, false.</returns>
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

        /// <summary>
        /// Checks whether a normalized path is inside a directory.
        /// </summary>
        /// <param name="normalizedPath">The normalized relative path to check.</param>
        /// <param name="directory">The directory path to check against.</param>
        /// <returns>True if the path is the directory or lies beneath it; otherwise, false.</returns>
        public static bool IsUnderDirectory(string normalizedPath, string directory)
        {
            return normalizedPath.StartsWith(directory + "/", StringComparison.Ordinal) ||
                   string.Equals(normalizedPath, directory, StringComparison.Ordinal);
        }

        /// <summary>
        /// Checks whether a string is a valid BIRD block identifier.
        /// </summary>
        /// <param name="id">The identifier to validate.</param>
        /// <returns>True if the identifier is valid; otherwise, false.</returns>
        public static bool IsValidBlockId(string? id)
        {
            return !string.IsNullOrEmpty(id) && BlockIdRegex().IsMatch(id);
        }

        /// <summary>
        /// Checks whether a string is a valid network interface name.
        /// </summary>
        /// <param name="name">The interface name to validate.</param>
        /// <returns>True if the name is valid; otherwise, false.</returns>
        public static bool IsValidInterfaceName(string? name)
        {
            return !string.IsNullOrEmpty(name) && InterfaceNameRegex().IsMatch(name);
        }

        /// <summary>
        /// Checks whether a string is a valid node name.
        /// </summary>
        /// <param name="name">The node name to validate.</param>
        /// <returns>True if the name is valid; otherwise, false.</returns>
        public static bool IsValidNodeName(string? name)
        {
            return !string.IsNullOrEmpty(name) && NodeNameRegex().IsMatch(name);
        }

        /// <summary>
        /// Checks whether a string is a valid relative asset path under the assets directory.
        /// </summary>
        /// <param name="path">The asset path to validate.</param>
        /// <returns>True if the path is a valid asset path; otherwise, false.</returns>
        public static bool IsValidAssetPath(string? path)
        {
            if (!TryNormalizeRelativePath(path, out var normalized))
            {
                return false;
            }

            return normalized.StartsWith("assets/", StringComparison.Ordinal) &&
                   normalized.Length > "assets/".Length;
        }

        /// <summary>
        /// Checks whether a string is a valid DNS name.
        /// </summary>
        /// <param name="value">The DNS name to validate.</param>
        /// <returns>True if the name is valid; otherwise, false.</returns>
        public static bool IsValidDnsName(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 253)
            {
                return false;
            }

            return DnsNameRegex().IsMatch(value);
        }

        /// <summary>
        /// Provides the compiled regular expression that validates BIRD block identifiers.
        /// </summary>
        /// <returns>The regular expression used to validate block identifiers.</returns>
        [GeneratedRegex("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.CultureInvariant)]
        private static partial Regex BlockIdRegex();

        /// <summary>
        /// Provides the compiled regular expression that validates network interface names.
        /// </summary>
        /// <returns>The regular expression used to validate interface names.</returns>
        [GeneratedRegex("^[A-Za-z0-9_.-]{1,15}$", RegexOptions.CultureInvariant)]
        private static partial Regex InterfaceNameRegex();

        /// <summary>
        /// Provides the compiled regular expression that validates node names.
        /// </summary>
        /// <returns>The regular expression used to validate node names.</returns>
        [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,31}$", RegexOptions.CultureInvariant)]
        private static partial Regex NodeNameRegex();

        /// <summary>
        /// Provides the compiled regular expression that validates DNS names.
        /// </summary>
        /// <returns>The regular expression used to validate DNS names.</returns>
        [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9.-]*[A-Za-z0-9])?$", RegexOptions.CultureInvariant)]
        private static partial Regex DnsNameRegex();
    }
}
