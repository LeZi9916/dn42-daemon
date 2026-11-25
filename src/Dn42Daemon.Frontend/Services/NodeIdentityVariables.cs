using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Defines the supported node Identity Variable Kind values.
    /// </summary>
    public enum NodeIdentityVariableKind
    {
        /// <summary>Editable variable; the value is written back into the node identity.</summary>
        Editable,

        /// <summary>Identity variable that is derived from another setting and shown read-only.</summary>
        Derived
    }

    /// <summary>
    /// Represents node Identity Variable Definition.
    /// </summary>
    public sealed class NodeIdentityVariableDefinition
    {
        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or sets the label.
        /// </summary>
        public required string Label { get; init; }

        /// <summary>
        /// Gets or sets the hint.
        /// </summary>
        public required string Hint { get; init; }

        /// <summary>
        /// Gets or sets the kind.
        /// </summary>
        public NodeIdentityVariableKind Kind { get; init; }

        /// <summary>
        /// Gets a value indicating whether read Only is active.
        /// </summary>
        public bool IsReadOnly => Kind == NodeIdentityVariableKind.Derived;
    }

    /// <summary>
    /// Maps the identity-defining built-in node variables (OWNIP, INTAS, NODE_ID, ...) to
    /// <see cref="NodeIdentity"/> fields. The node editor no longer edits the identity directly:
    /// the node variables page owns these values, and saving them refreshes the <c>node.id</c>
    /// block through <see cref="Core.Project.ProjectStore"/>.
    /// </summary>
    public static class NodeIdentityVariables
    {
        /// <summary>
        /// Defines the router Id Own Ip constant.
        /// </summary>
        private const string RouterIdOwnIp = "OWNIP";

        /// <summary>
        /// Gets or sets the definitions.
        /// </summary>
        public static IReadOnlyList<NodeIdentityVariableDefinition> Definitions { get; } =
        [
            new()
            {
                Name = "OWNIP",
                Label = "节点 IPv4",
                Hint = "必填，节点自身的 IPv4 地址"
            },
            new()
            {
                Name = "OWNIPv6",
                Label = "节点 IPv6",
                Hint = "可选，节点自身的 IPv6 地址"
            },
            new()
            {
                Name = "INTAS",
                Label = "内部 ASN",
                Hint = "必填，1-4294967295"
            },
            new()
            {
                Name = "INET_OWNIP",
                Label = "INET IPv4",
                Hint = "可选，dn42 INET 资源地址"
            },
            new()
            {
                Name = "INET_OWNIPv6",
                Label = "INET IPv6",
                Hint = "可选，dn42 INET 资源地址"
            },
            new()
            {
                Name = "IS_INET_MEMBER",
                Label = "INET 成员",
                Hint = "true / false"
            },
            new()
            {
                Name = "NODE_ID",
                Label = "节点 ID",
                Hint = "可选，非负整数；路由起源社区默认引用该值"
            },
            new()
            {
                Name = "NODE_REGION",
                Label = "节点区域",
                Hint = "可选，非负整数"
            },
            new()
            {
                Name = "NODE_COUNTRY",
                Label = "节点国家",
                Hint = "可选，非负整数"
            },
            new()
            {
                Name = "NODE_MIN_BANDWIDTH",
                Label = "最小带宽",
                Hint = "可选，非负整数"
            },
            new()
            {
                Name = "ROUTER_ID",
                Label = "Router ID",
                Hint = "OWNIP 或点分 IPv4；留空使用 OWNIP"
            },
            new()
            {
                Name = "ROUTE_ORIGIN_LARGE_COMM",
                Label = "路由起源 Large Community",
                Hint = "留空使用默认值"
            },
            new()
            {
                Name = "ROUTE_REGION_LARGE_COMM",
                Label = "路由区域 Large Community",
                Hint = "留空使用默认值"
            },
            new()
            {
                Name = "NODE_OWN_IP_LARGE_COMM",
                Label = "节点自身 IP Large Community",
                Hint = "留空使用默认值"
            },
            new()
            {
                Name = "NODE_NAME",
                Label = "节点名称",
                Hint = "由项目节点名决定，不可在此修改",
                Kind = NodeIdentityVariableKind.Derived
            }
        ];

        /// <summary>
        /// Gets or sets the names.
        /// </summary>
        public static IReadOnlyList<string> Names { get; } = [.. Definitions.Select(static item => item.Name)];

        /// <summary>
        /// Determines whether identity Variable.
        /// </summary>
        /// <param name="name">The name to use.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        public static bool IsIdentityVariable(string? name)
        {
            return !string.IsNullOrEmpty(name) && Names.Contains(name, StringComparer.Ordinal);
        }

        /// <summary>
        /// Current raw text values of every identity variable, including the read-only node name.
        /// Empty numeric fields are returned as an empty string so they can round-trip through the
        /// text boxes without showing a meaningless zero.
        /// </summary>
        public static Dictionary<string, string> CreateValues(NodeIdentity identity, string nodeName)
        {
            ArgumentNullException.ThrowIfNull(identity);
            var inet = identity.Inet ?? new InetIdentity();
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["OWNIP"] = identity.OwnIpv4 ?? string.Empty,
                ["OWNIPv6"] = identity.OwnIpv6 ?? string.Empty,
                ["INTAS"] = FormatNumber(identity.InternalAsn),
                ["INET_OWNIP"] = inet.OwnIpv4 ?? string.Empty,
                ["INET_OWNIPv6"] = inet.OwnIpv6 ?? string.Empty,
                ["IS_INET_MEMBER"] = inet.Member ? "true" : "false",
                ["NODE_ID"] = FormatNumber(identity.NodeId),
                ["NODE_REGION"] = FormatNumber(identity.Region),
                ["NODE_COUNTRY"] = FormatNumber(identity.Country),
                ["NODE_MIN_BANDWIDTH"] = FormatNumber(identity.MinBandwidth),
                ["ROUTER_ID"] = string.IsNullOrWhiteSpace(identity.RouterId) ? RouterIdOwnIp : identity.RouterId,
                ["ROUTE_ORIGIN_LARGE_COMM"] = identity.RouteOriginLargeCommunity ?? string.Empty,
                ["ROUTE_REGION_LARGE_COMM"] = identity.RouteRegionLargeCommunity ?? string.Empty,
                ["NODE_OWN_IP_LARGE_COMM"] = identity.NodeOwnIpLargeCommunity ?? string.Empty,
                ["NODE_NAME"] = nodeName ?? string.Empty
            };
        }

        /// <summary>
        /// Builds a form-sourced identity from the editable variable values. Every problem is
        /// reported in <paramref name="errors"/>; the identity is still returned with the values
        /// that could be parsed so callers can keep the form populated.
        /// </summary>
        public static bool TryBuild(
            string nodeName,
            IReadOnlyDictionary<string, string> values,
            IReadOnlyDictionary<string, string>? extraDefines,
            out NodeIdentity identity,
            out IReadOnlyList<string> errors)
        {
            ArgumentNullException.ThrowIfNull(values);
            var problems = new List<string>();
            var defaults = new NodeIdentity();

            var ownIpv4 = Read(values, "OWNIP");
            if (ownIpv4.Length == 0)
            {
                problems.Add("节点 IPv4（OWNIP）不能为空。");
            }
            else if (!IsIpv4(ownIpv4))
            {
                problems.Add("节点 IPv4（OWNIP）不是有效的 IPv4 地址。");
            }

            var ownIpv6 = Read(values, "OWNIPv6");
            if (ownIpv6.Length > 0 && !IsIpv6(ownIpv6))
            {
                problems.Add("节点 IPv6（OWNIPv6）不是有效的 IPv6 地址。");
            }

            var inetOwnIpv4 = Read(values, "INET_OWNIP");
            if (inetOwnIpv4.Length > 0 && !IsIpv4(inetOwnIpv4))
            {
                problems.Add("INET IPv4 不是有效的 IPv4 地址。");
            }

            var inetOwnIpv6 = Read(values, "INET_OWNIPv6");
            if (inetOwnIpv6.Length > 0 && !IsIpv6(inetOwnIpv6))
            {
                problems.Add("INET IPv6 不是有效的 IPv6 地址。");
            }

            var internalAsn = 0u;
            var asnText = Read(values, "INTAS");
            if (asnText.Length == 0)
            {
                problems.Add("内部 ASN（INTAS）不能为空。");
            }
            else if (!uint.TryParse(asnText, NumberStyles.Integer, CultureInfo.InvariantCulture, out internalAsn))
            {
                problems.Add("内部 ASN（INTAS）必须是 0-4294967295 之间的整数。");
            }
            else if (internalAsn == 0)
            {
                problems.Add("内部 ASN（INTAS）必须大于 0。");
            }

            var nodeId = ParseNonNegativeInt(Read(values, "NODE_ID"), "节点 ID（NODE_ID）", problems);
            var region = ParseNonNegativeInt(Read(values, "NODE_REGION"), "节点区域（NODE_REGION）", problems);
            var country = ParseNonNegativeInt(Read(values, "NODE_COUNTRY"), "节点国家（NODE_COUNTRY）", problems);
            var minBandwidth = ParseNonNegativeInt(
                Read(values, "NODE_MIN_BANDWIDTH"),
                "最小带宽（NODE_MIN_BANDWIDTH）",
                problems);

            var routerId = Read(values, "ROUTER_ID");
            if (routerId.Length == 0)
            {
                routerId = RouterIdOwnIp;
            }
            else if (!string.Equals(routerId, RouterIdOwnIp, StringComparison.Ordinal) && !IsIpv4(routerId))
            {
                problems.Add("Router ID 必须是 OWNIP 或点分 IPv4 地址。");
            }

            var routeOrigin = NormalizeCommunity(
                Read(values, "ROUTE_ORIGIN_LARGE_COMM"),
                defaults.RouteOriginLargeCommunity,
                "路由起源 Large Community",
                problems);
            var routeRegion = NormalizeCommunity(
                Read(values, "ROUTE_REGION_LARGE_COMM"),
                defaults.RouteRegionLargeCommunity,
                "路由区域 Large Community",
                problems);
            var nodeOwnIp = NormalizeCommunity(
                Read(values, "NODE_OWN_IP_LARGE_COMM"),
                defaults.NodeOwnIpLargeCommunity,
                "节点自身 IP Large Community",
                problems);

            var inetMember = ReadBool(values, "IS_INET_MEMBER", problems);

            var extra = extraDefines is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(extraDefines, StringComparer.Ordinal);

            identity = new NodeIdentity
            {
                Source = IdentitySource.Form,
                OwnIpv4 = ownIpv4,
                OwnIpv6 = ownIpv6,
                InternalAsn = internalAsn,
                Inet = new InetIdentity
                {
                    Member = inetMember,
                    OwnIpv4 = inetOwnIpv4,
                    OwnIpv6 = inetOwnIpv6
                },
                NodeId = nodeId,
                Region = region,
                Country = country,
                MinBandwidth = minBandwidth,
                RouteOriginLargeCommunity = routeOrigin,
                RouteRegionLargeCommunity = routeRegion,
                NodeOwnIpLargeCommunity = nodeOwnIp,
                ExtraDefines = extra,
                RouterId = routerId
            };
            errors = problems;
            return problems.Count == 0;
        }

        /// <summary>
        /// Performs read.
        /// </summary>
        /// <param name="values">The values.</param>
        /// <param name="name">The name to use.</param>
        /// <returns>The string.</returns>
        private static string Read(IReadOnlyDictionary<string, string> values, string name)
        {
            return values.TryGetValue(name, out var value) ? value?.Trim() ?? string.Empty : string.Empty;
        }

        /// <summary>
        /// Performs read Bool.
        /// </summary>
        /// <param name="values">The values.</param>
        /// <param name="name">The name to use.</param>
        /// <param name="problems">The problems.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private static bool ReadBool(
            IReadOnlyDictionary<string, string> values,
            string name,
            List<string> problems)
        {
            var text = Read(values, name);
            if (text.Length == 0)
            {
                return false;
            }

            if (bool.TryParse(text, out var parsed))
            {
                return parsed;
            }

            if (text is "1" ||
                text.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("是", StringComparison.Ordinal))
            {
                return true;
            }

            if (text is "0" ||
                text.Equals("no", StringComparison.OrdinalIgnoreCase) ||
                text.Equals("否", StringComparison.Ordinal))
            {
                return false;
            }

            problems.Add("INET 成员（IS_INET_MEMBER）须是 true 或 false。");
            return false;
        }

        /// <summary>
        /// Performs parse Non Negative Int.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="label">The label.</param>
        /// <param name="problems">The problems.</param>
        /// <returns>The int.</returns>
        private static int ParseNonNegativeInt(string text, string label, List<string> problems)
        {
            if (text.Length == 0)
            {
                return 0;
            }

            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0)
            {
                return value;
            }

            problems.Add(label + "必须是非负整数。");
            return 0;
        }

        /// <summary>
        /// Performs normalize Community.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <param name="fallback">The fallback.</param>
        /// <param name="label">The label.</param>
        /// <param name="problems">The problems.</param>
        /// <returns>The string.</returns>
        private static string NormalizeCommunity(
            string value,
            string fallback,
            string label,
            List<string> problems)
        {
            if (value.Length == 0)
            {
                return fallback;
            }

            if (value.Length > 128 ||
                value.Contains(';') ||
                value.Contains('#') ||
                value.Contains('\\') ||
                value.Contains('\n') ||
                value.Contains('\r') ||
                value.Contains('\0'))
            {
                problems.Add(label + "包含无效字符或过长。");
            }

            return value;
        }

        /// <summary>
        /// Determines whether ipv4.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private static bool IsIpv4(string value)
        {
            return IPAddress.TryParse(value, out var address) &&
                   address.AddressFamily == AddressFamily.InterNetwork;
        }

        /// <summary>
        /// Determines whether ipv6.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private static bool IsIpv6(string value)
        {
            return IPAddress.TryParse(value, out var address) &&
                   address.AddressFamily == AddressFamily.InterNetworkV6;
        }

        /// <summary>
        /// Performs format Number.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The string.</returns>
        private static string FormatNumber(uint value)
        {
            return value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Performs format Number.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The string.</returns>
        private static string FormatNumber(int value)
        {
            return value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
