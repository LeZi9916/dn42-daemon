using System;
using System.Collections.Generic;
using System.Linq;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Defines the bird completion kind values.
    /// </summary>
    public enum BirdCompletionKind
    {
        /// <summary>
        /// Represents the keyword value.
        /// </summary>
        Keyword,
        /// <summary>
        /// Represents the type value.
        /// </summary>
        Type,
        /// <summary>
        /// Represents the builtin value.
        /// </summary>
        Builtin,
        /// <summary>
        /// Represents the attribute value.
        /// </summary>
        Attribute,
        /// <summary>
        /// Represents the constant value.
        /// </summary>
        Constant,
        /// <summary>
        /// Represents the snippet value.
        /// </summary>
        Snippet,
        /// <summary>
        /// Represents the symbol value.
        /// </summary>
        Symbol
    }

    /// <summary>
    /// Represents the Bird completion item.
    /// </summary>
    public sealed class BirdCompletionItem
    {
        /// <summary>
        /// Gets or initializes the label.
        /// </summary>
        public required string Label { get; init; }

        /// <summary>
        /// Gets or initializes the insert text.
        /// </summary>
        public required string InsertText { get; init; }

        /// <summary>
        /// Gets or initializes the kind.
        /// </summary>
        public BirdCompletionKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the detail.
        /// </summary>
        public string Detail { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the caret offset.
        /// </summary>
        public int CaretOffset { get; init; } = -1;
    }

    /// <summary>
    /// Bird 2/3 language vocabulary used for highlighting and completion.
    /// </summary>
    public static class BirdKeywordCatalog
    {
        /// <summary>
        /// Defines the s keywords constant.
        /// </summary>
        private static readonly HashSet<string> s_keywords = new(StringComparer.Ordinal)
        {
            "accept", "action", "add", "address", "after", "aggregator", "algorithm", "all", "allow",
            "any", "as", "aspa", "attribute", "before", "bfd", "bgp", "babel", "block", "blackhole",
            "capabilities", "case", "channel", "check", "cluster", "communities", "confederation",
            "connect", "const", "constant", "debug", "default", "define", "delay", "delete",
            "description", "dest", "device", "direct", "disable", "disabled", "drop", "echo",
            "else", "enable", "enforce", "enum", "error", "evpn", "export", "extended", "filter",
            "first", "flow4", "flow6", "from", "function", "gateway", "graceful", "hold", "hop",
            "hostname", "if", "import", "include", "interface", "interpret", "interval", "ipv4",
            "ipv6", "keep", "keepalive", "kernel", "key", "label", "learn", "limit", "link",
            "listen", "local", "log", "long", "lived", "med", "merge", "messages", "metric",
            "mode", "mpls", "mrt", "multihop", "multiplier", "neighbor", "next", "none",
            "off", "on", "onlink", "ospf", "passive", "password", "path", "persist", "pipe",
            "port", "preference", "prepend", "primary", "print", "printn", "prohibit", "protocol", "quad",
            "quitbird", "radv", "rd", "receive", "recursive", "reject", "reload", "restart", "return", "rip", "roa", "roa4",
            "roa6", "route", "router", "rpki", "rx", "scan", "scope", "secondary", "security", "self", "set",
            "source", "stack", "stale", "start", "static", "switch", "table", "template", "then",
            "timeformat", "to", "ttl", "tx", "unicast", "unreachable", "unset", "via", "vpn4",
            "vpn6", "wait", "warn", "weight", "where", "yes", "no"
        };

        /// <summary>
        /// Contains the shared s types value.
        /// </summary>
        private static readonly HashSet<string> s_types = new(StringComparer.Ordinal)
        {
            "bgppath", "bgpmask", "bool", "clist", "eclist", "ec", "enum", "int", "ip",
            "lclist", "pair", "prefix", "quad", "string", "void"
        };

        /// <summary>
        /// Contains the shared s builtins value.
        /// </summary>
        private static readonly HashSet<string> s_builtins = new(StringComparer.Ordinal)
        {
            "aspa_check", "bool", "defined", "dest", "ec", "empty", "filter", "from", "ifname",
            "int", "ip", "is_v4", "is_v6", "len", "lclist", "match", "max", "min", "net",
            "net_type", "pair", "preference", "prefix", "printf", "proto", "quad",
            "roa_check", "scope", "source", "string", "to", "unset", "via"
        };

        /// <summary>
        /// Contains the shared s attributes value.
        /// </summary>
        private static readonly HashSet<string> s_attributes = new(StringComparer.Ordinal)
        {
            "bgp_aggregator", "bgp_atomic_aggr", "bgp_cluster_list", "bgp_community",
            "bgp_ext_community", "bgp_large_community", "bgp_local_pref", "bgp_med",
            "bgp_next_hop", "bgp_origin", "bgp_originator_id", "bgp_otc", "bgp_path", "bgp_role", "cast", "dest", "from",
            "gw", "ifindex", "ifname", "igp_metric", "krt_prefsrc", "krt_source", "net", "onlink",
            "ospf_metric1", "ospf_metric2", "ospf_router_id", "ospf_tag", "preference", "proto",
            "rip_metric", "rip_tag", "scope", "source", "to", "via", "weight"
        };

        /// <summary>
        /// Contains the shared s constants value.
        /// </summary>
        private static readonly HashSet<string> s_constants = new(StringComparer.Ordinal)
        {
            "NET_IP4", "NET_IP6", "NET_VPN4", "NET_VPN6", "NET_ROA4", "NET_ROA6", "NET_FLOW4",
            "NET_FLOW6", "RTS_DUMMY", "RTS_STATIC", "RTS_INHERIT", "RTS_DEVICE", "RTS_STATIC_DEVICE",
            "RTS_REDIRECT", "RTS_RIP", "RTS_OSPF", "RTS_OSPF_IA", "RTS_OSPF_EXT1", "RTS_OSPF_EXT2",
            "RTS_BGP", "RTS_PIPE", "RTS_BABEL", "RTD_UNICAST", "RTD_BLACKHOLE", "RTD_UNREACHABLE",
            "RTD_PROHIBIT", "RTD_ROUTER", "RTD_DEVICE", "RTD_MULTIPATH", "SCOPE_HOST", "SCOPE_LINK",
            "SCOPE_SITE", "SCOPE_ORGANIZATION", "SCOPE_UNIVERSE", "ROA_VALID", "ROA_INVALID",
            "ROA_UNKNOWN", "ROA_UNKNOWN_ASN", "ASPA_VALID", "ASPA_UNKNOWN", "ASPA_INVALID", "NET_ASPA", "RTC_UNICAST", "RTC_BROADCAST", "RTC_MULTICAST",
            "RTC_ANYCAST", "true", "false"
        };

        private static readonly IReadOnlyDictionary<string, string> s_keywordDetails =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["protocol"] = "声明协议实例",
                ["template"] = "声明可复用的协议模板",
                ["filter"] = "声明过滤器或内联 filter 块",
                ["function"] = "声明过滤语言函数",
                ["define"] = "声明常量",
                ["include"] = "包含其他配置文件",
                ["table"] = "声明路由表",
                ["roa"] = "声明 ROA 表",
                ["rpki"] = "声明 RPKI 协议或选项",
                ["if"] = "条件分支",
                ["then"] = "条件成立时执行",
                ["else"] = "条件不成立时执行",
                ["case"] = "多分支匹配",
                ["accept"] = "接受路由",
                ["reject"] = "拒绝路由",
                ["return"] = "从函数返回",
                ["print"] = "输出调试信息",
                ["neighbor"] = "配置 BGP 邻居",
                ["local"] = "配置本地 AS 或地址",
                ["import"] = "导入路由策略",
                ["export"] = "导出路由策略",
                ["where"] = "附加过滤条件",
                ["ipv4"] = "IPv4 通道",
                ["ipv6"] = "IPv6 通道",
                ["interface"] = "指定接口",
                ["passive"] = "被动模式",
                ["multihop"] = "多跳 BGP",
                ["bfd"] = "BFD 快速检测",
                ["preference"] = "路由优先级",
                ["default"] = "默认属性值",
                ["disabled"] = "禁用协议",
                ["bgp"] = "BGP 协议类型",
                ["static"] = "静态路由协议类型",
                ["device"] = "设备协议类型",
                ["direct"] = "直连协议类型",
                ["kernel"] = "内核路由协议类型",
                ["pipe"] = "路由表管道协议类型",
                ["route"] = "静态路由条目",
                ["blackhole"] = "黑洞路由",
                ["unreachable"] = "不可达路由",
                ["prohibit"] = "禁止路由",
                ["on"] = "开启选项",
                ["off"] = "关闭选项",
                ["yes"] = "布尔值：是",
                ["no"] = "布尔值：否"
            };

        /// <summary>
        /// Defines the s top level keywords constant.
        /// </summary>
        private static readonly HashSet<string> s_topLevelKeywords = new(StringComparer.Ordinal)
        {
            "aspa", "attribute", "const", "debug", "define", "enum", "evaluate", "filter", "function",
            "graceful", "hostname", "include", "ipv4", "ipv6", "listen", "log", "mrt", "password",
            "protocol", "roa", "roa4", "roa6", "router", "rpki", "table", "template", "timeformat"
        };

        /// <summary>
        /// Contains the shared s completions value.
        /// </summary>
        private static readonly IReadOnlyList<BirdCompletionItem> s_completions = BuildCompletions();

        /// <summary>
        /// Gets the keywords.
        /// </summary>
        public static IReadOnlySet<string> Keywords => s_keywords;

        /// <summary>
        /// Gets the types.
        /// </summary>
        public static IReadOnlySet<string> Types => s_types;

        /// <summary>
        /// Gets the builtins.
        /// </summary>
        public static IReadOnlySet<string> Builtins => s_builtins;

        /// <summary>
        /// Gets the attributes.
        /// </summary>
        public static IReadOnlySet<string> Attributes => s_attributes;

        /// <summary>
        /// Gets the constants.
        /// </summary>
        public static IReadOnlySet<string> Constants => s_constants;

        /// <summary>
        /// Gets the top level keywords.
        /// </summary>
        public static IReadOnlySet<string> TopLevelKeywords => s_topLevelKeywords;

        /// <summary>
        /// Gets the completions.
        /// </summary>
        public static IReadOnlyList<BirdCompletionItem> Completions => s_completions;

        /// <summary>
        /// Performs the classify identifier operation.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static BirdSyntaxTokenKind ClassifyIdentifier(string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            if (s_keywords.Contains(text))
            {
                return BirdSyntaxTokenKind.Keyword;
            }

            if (s_types.Contains(text))
            {
                return BirdSyntaxTokenKind.Type;
            }

            if (s_builtins.Contains(text))
            {
                return BirdSyntaxTokenKind.Builtin;
            }

            if (s_attributes.Contains(text))
            {
                return BirdSyntaxTokenKind.Attribute;
            }

            if (s_constants.Contains(text) || IsUpperConstant(text))
            {
                return BirdSyntaxTokenKind.Constant;
            }

            return BirdSyntaxTokenKind.Identifier;
        }

        /// <summary>
        /// Finds the completions.
        /// </summary>
        /// <param name="prefix">The prefix.</param>
        /// <param name="limit">The limit.</param>
        /// <returns>The resulting collection.</returns>
        public static IReadOnlyList<BirdCompletionItem> FindCompletions(string? prefix, int limit = 60)
        {
            if (limit <= 0)
            {
                return [];
            }

            var query = prefix?.Trim() ?? string.Empty;
            return s_completions
                .Where(item => query.Length == 0 ||
                    item.Label.StartsWith(query, StringComparison.OrdinalIgnoreCase) ||
                    item.InsertText.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Kind == BirdCompletionKind.Snippet ? 0 : 1)
                .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .ToList();
        }

        /// <summary>
        /// Determines whether upper constant.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsUpperConstant(string text)
        {
            var hasLetter = false;
            foreach (var character in text)
            {
                if (char.IsLetter(character))
                {
                    hasLetter = true;
                    if (!char.IsUpper(character))
                    {
                        return false;
                    }
                }
            }

            return hasLetter;
        }

        /// <summary>
        /// Builds the completions.
        /// </summary>
        /// <returns>The resulting collection.</returns>
        private static List<BirdCompletionItem> BuildCompletions()
        {
            var items = new Dictionary<string, BirdCompletionItem>(StringComparer.Ordinal);

            void Add(string label, string insertText, BirdCompletionKind kind, string detail)
            {
                items.TryAdd(label, new BirdCompletionItem
                {
                    Label = label,
                    InsertText = insertText,
                    Kind = kind,
                    Detail = detail
                });
            }

            foreach (var keyword in s_keywords.OrderBy(static value => value, StringComparer.Ordinal))
            {
                Add(
                    keyword,
                    keyword,
                    BirdCompletionKind.Keyword,
                    s_keywordDetails.GetValueOrDefault(keyword, "BIRD 关键字"));
            }

            foreach (var type in s_types.OrderBy(static value => value, StringComparer.Ordinal))
            {
                Add(type, type, BirdCompletionKind.Type, "过滤语言类型");
            }

            foreach (var builtin in s_builtins.OrderBy(static value => value, StringComparer.Ordinal))
            {
                Add(builtin, builtin, BirdCompletionKind.Builtin, "内置函数");
            }

            foreach (var attribute in s_attributes.OrderBy(static value => value, StringComparer.Ordinal))
            {
                Add(attribute, attribute, BirdCompletionKind.Attribute, "路由属性");
            }

            foreach (var constant in s_constants.OrderBy(static value => value, StringComparer.Ordinal))
            {
                Add(constant, constant, BirdCompletionKind.Constant, "常量");
            }

            AddSnippet(items, "protocol bgp … { }",
                "protocol bgp $0 {\n    local as ASN;\n    neighbor 192.0.2.1 as ASN;\n}\n",
                "BGP 协议实例");
            AddSnippet(items, "protocol static … { }",
                "protocol static $0 {\n    ipv4;\n    route 192.0.2.0/24 blackhole;\n}\n",
                "静态路由协议实例");
            AddSnippet(items, "template bgp … { }",
                "template bgp $0 {\n    local as ASN;\n    neighbor 192.0.2.1 as ASN;\n}\n",
                "BGP 模板");
            AddSnippet(items, "filter … { }",
                "filter $0 {\n    if true then accept;\n    reject;\n}\n",
                "过滤函数");
            AddSnippet(items, "function … { }",
                "function int $0(int value) {\n    return value;\n}\n",
                "自定义函数");
            AddSnippet(items, "define … = …;",
                "define $0 = ;",
                "常量定义");
            AddSnippet(items, "include \"…\";",
                "include \"$0\";",
                "包含配置文件");
            AddSnippet(items, "if … then { }",
                "if $0 then {\n    accept;\n}\n",
                "条件分支");
            AddSnippet(items, "neighbor … as …;",
                "neighbor $0 as ASN;",
                "BGP 邻居");
            AddSnippet(items, "bgp_community.add(…)",
                "bgp_community.add(($0, 0));",
                "添加 BGP 社区");
            AddSnippet(items, "bgp_large_community.add(…)",
                "bgp_large_community.add(($0, 0, 0));",
                "添加 BGP Large Community");
            AddSnippet(items, "roa_check(…)",
                "roa_check($0, net, bgp_path.last)",
                "RPKI ROA 校验");

            return items.Values
                .OrderBy(item => item.Kind == BirdCompletionKind.Snippet ? 0 : 1)
                .ThenBy(item => item.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Adds the snippet.
        /// </summary>
        /// <param name="items">The items.</param>
        /// <param name="label">The label.</param>
        /// <param name="insertText">The insert text.</param>
        /// <param name="detail">The detail.</param>
        private static void AddSnippet(
            IDictionary<string, BirdCompletionItem> items,
            string label,
            string insertText,
            string detail)
        {
            items.TryAdd(label, new BirdCompletionItem
            {
                Label = label,
                InsertText = insertText,
                Kind = BirdCompletionKind.Snippet,
                Detail = detail,
                CaretOffset = insertText.IndexOf("$0", StringComparison.Ordinal)
            });
        }
    }
}
