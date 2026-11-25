using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Id conf parse result.
    /// </summary>
    public sealed class IdConfParseResult
    {
        /// <summary>
        /// Gets or initializes the identity.
        /// </summary>
        public NodeIdentity Identity { get; init; } = new();

        /// <summary>
        /// Gets or initializes the warnings.
        /// </summary>
        public List<string> Warnings { get; init; } = [];
    }

    /// <summary>
    /// Provides helper methods for id conf parser.
    /// </summary>
    public static partial class IdConfParser
    {
        /// <summary>
        /// Parses the id conf parser.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static IdConfParseResult Parse(string content)
        {
            ArgumentNullException.ThrowIfNull(content);

            var warnings = new List<string>();
            var extra = new Dictionary<string, string>(StringComparer.Ordinal);
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match match in DefineRegex().Matches(content))
            {
                values[match.Groups["name"].Value] = match.Groups["value"].Value.Trim();
            }

            string Value(string name) => values.TryGetValue(name, out var value) ? value : string.Empty;

            uint ParseUInt(string name, uint fallback)
            {
                var value = Value(name);
                if (string.IsNullOrEmpty(value))
                {
                    return fallback;
                }

                if (uint.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }

                warnings.Add($"Unable to parse {name}='{value}' as an unsigned integer.");
                return fallback;
            }

            int ParseInt(string name, int fallback)
            {
                var value = Value(name);
                if (string.IsNullOrEmpty(value))
                {
                    return fallback;
                }

                if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                {
                    return parsed;
                }

                warnings.Add($"Unable to parse {name}='{value}' as an integer.");
                return fallback;
            }

            bool ParseBool(string name, bool fallback)
            {
                var value = Value(name);
                if (string.IsNullOrEmpty(value))
                {
                    return fallback;
                }

                if (bool.TryParse(value, out var parsed))
                {
                    return parsed;
                }

                warnings.Add($"Unable to parse {name}='{value}' as a boolean.");
                return fallback;
            }

            var ownIpv4 = Value("OWNIP");
            var ownIpv6 = Value("OWNIPv6");
            var inetMember = ParseBool("IS_INET_MEMBER", false);
            var routeOrigin = Value("ROUTE_ORIGIN_LARGE_COMM");
            var routeRegion = Value("ROUTE_REGION_LARGE_COMM");
            var nodeOwnIp = Value("NODE_OWN_IP_LARGE_COMM");

            var routerId = RouterIdRegex().Match(content) is { Success: true } routerMatch
                ? routerMatch.Groups["value"].Value.Trim()
                : "OWNIP";

            var identity = new NodeIdentity
            {
                Source = IdentitySource.File,
                OwnIpv4 = ownIpv4,
                OwnIpv6 = ownIpv6,
                InternalAsn = ParseUInt("INTAS", 0),
                Inet = new InetIdentity
                {
                    Member = inetMember,
                    OwnIpv4 = Value("INET_OWNIP"),
                    OwnIpv6 = Value("INET_OWNIPv6")
                },
                NodeId = ParseInt("NODE_ID", 0),
                Region = ParseInt("NODE_REGION", 0),
                Country = ParseInt("NODE_COUNTRY", 0),
                MinBandwidth = ParseInt("NODE_MIN_BANDWIDTH", 0),
                RouteOriginLargeCommunity = string.IsNullOrEmpty(routeOrigin) ? "(4242423377, 1, NODE_ID)" : routeOrigin,
                RouteRegionLargeCommunity = string.IsNullOrEmpty(routeRegion) ? "(4242423377, 644, 145)" : routeRegion,
                NodeOwnIpLargeCommunity = string.IsNullOrEmpty(nodeOwnIp) ? "(4242423377, 2, 1)" : nodeOwnIp,
                ExtraDefines = extra,
                RouterId = string.IsNullOrEmpty(routerId) ? "OWNIP" : routerId
            };

            foreach (var pair in values)
            {
                if (!s_knownDefines.Contains(pair.Key))
                {
                    extra[pair.Key] = pair.Value;
                }
            }

            return new IdConfParseResult
            {
                Identity = identity,
                Warnings = warnings
            };
        }

        /// <summary>
        /// Contains the shared s known defines value.
        /// </summary>
        private static readonly HashSet<string> s_knownDefines = new(StringComparer.Ordinal)
        {
            "OWNIP",
            "OWNIPv6",
            "INTAS",
            "INET_OWNIP",
            "INET_OWNIPv6",
            "IS_INET_MEMBER",
            "NODE_ID",
            "NODE_REGION",
            "NODE_COUNTRY",
            "NODE_MIN_BANDWIDTH",
            "ROUTE_ORIGIN_LARGE_COMM",
            "ROUTE_REGION_LARGE_COMM",
            "NODE_OWN_IP_LARGE_COMM"
        };

        /// <summary>
        /// Gets the generated regular expression that matches define statements.
        /// </summary>
        /// <returns>The compiled regular expression.</returns>
        [GeneratedRegex(
            "^\\s*define\\s+(?<name>[A-Za-z_][A-Za-z0-9_]*)\\s*=\\s*(?<value>.*?);\\s*$",
            RegexOptions.Multiline | RegexOptions.CultureInvariant)]
        private static partial Regex DefineRegex();

        /// <summary>
        /// Gets the generated regular expression that matches router id statements.
        /// </summary>
        /// <returns>The compiled regular expression.</returns>
        [GeneratedRegex(
            "^\\s*router\\s+id\\s+(?<value>[^;]+);\\s*$",
            RegexOptions.Multiline | RegexOptions.CultureInvariant)]
        private static partial Regex RouterIdRegex();
    }
}
