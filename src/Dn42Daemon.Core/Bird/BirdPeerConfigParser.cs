using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Parses a Bird <c>protocol bgp</c> block into the structured Peer model.
    /// Unsupported constructs are reported instead of being silently rewritten.
    /// </summary>
    public static class BirdPeerConfigParser
    {
        public static BirdPeerParseResult Parse(string content)
        {
            ArgumentNullException.ThrowIfNull(content);

            var warnings = new List<string>();
            var allTokens = BirdConfigLexer.Tokenize(content);
            var tokens = allTokens.Where(static token => !token.IsTrivia).ToList();
            if (tokens.Count == 0)
            {
                return Unsupported("块内容为空。");
            }

            var depths = new int[tokens.Count];
            var depth = 0;
            for (var index = 0; index < tokens.Count; index++)
            {
                if (tokens[index].Text is "}" or ")" or "]")
                {
                    depth = Math.Max(0, depth - 1);
                }

                depths[index] = depth;
                if (tokens[index].Text is "{" or "(" or "[")
                {
                    depth++;
                }
            }

            var topLevelProtocols = Enumerable.Range(0, tokens.Count)
                .Where(index => depths[index] == 0 && tokens[index].Text == "protocol")
                .ToList();
            if (topLevelProtocols.Count == 0)
            {
                return Unsupported("没有找到 protocol 声明。");
            }

            if (topLevelProtocols.Count > 1)
            {
                return Unsupported("一个块里包含多个 protocol 声明；请在 Bird 配置块页按块编辑。");
            }

            var protocolIndex = topLevelProtocols[0];
            if (protocolIndex > 0)
            {
                return Unsupported("protocol bgp 之前还有其他顶层内容；请拆分为独立配置块。");
            }

            if (protocolIndex + 1 >= tokens.Count ||
                !string.Equals(tokens[protocolIndex + 1].Text, "bgp", StringComparison.Ordinal))
            {
                return Unsupported("这不是 protocol bgp 块。");
            }

            var nameIndex = protocolIndex + 2;
            if (nameIndex >= tokens.Count || !IsNameToken(tokens[nameIndex]))
            {
                return Unsupported("protocol bgp 缺少协议名称。");
            }

            var headerIndex = nameIndex + 1;
            var template = string.Empty;
            if (headerIndex < tokens.Count && tokens[headerIndex].Text == "from")
            {
                if (headerIndex + 1 >= tokens.Count || !IsNameToken(tokens[headerIndex + 1]))
                {
                    return Unsupported("protocol bgp from 模板缺少模板名。");
                }

                template = tokens[headerIndex + 1].Text;
                headerIndex += 2;
            }

            if (headerIndex >= tokens.Count || tokens[headerIndex].Text != "{")
            {
                return Unsupported("protocol bgp 头之后缺少 '{'。");
            }

            var closeIndex = FindMatchingClose(tokens, headerIndex);
            if (closeIndex < 0)
            {
                return Unsupported("protocol bgp 块缺少匹配的 '}'。");
            }

            var trailing = tokens.Skip(closeIndex + 1).FirstOrDefault();
            if (trailing is not null)
            {
                return Unsupported("protocol bgp 块之后还有内容；为避免覆盖其他配置，暂不支持结构化编辑。");
            }

            var builder = new PeerBuilder
            {
                Name = tokens[nameIndex].Text,
                Template = template
            };
            ParseBody(tokens, headerIndex + 1, closeIndex, content, builder, warnings);
            if (builder.UnsupportedReason is not null)
            {
                return Unsupported(builder.UnsupportedReason, warnings);
            }

            return new BirdPeerParseResult
            {
                IsSupported = true,
                Peer = builder.Build(),
                Warnings = warnings
            };
        }

        public static bool IsBgppPeerBlock(string content)
        {
            return Parse(content).IsSupported;
        }

        public static bool LooksLikeBgppPeer(string content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var tokens = BirdConfigLexer.Tokenize(content)
                .Where(static token => !token.IsTrivia)
                .ToList();
            var depth = 0;
            for (var index = 0; index < tokens.Count; index++)
            {
                if (tokens[index].Text is "}" or ")" or "]")
                {
                    depth = Math.Max(0, depth - 1);
                }

                if (depth == 0 &&
                    tokens[index].Text == "protocol" &&
                    index + 1 < tokens.Count &&
                    tokens[index + 1].Text == "bgp")
                {
                    return true;
                }

                if (tokens[index].Text is "{" or "(" or "[")
                {
                    depth++;
                }
            }

            return false;
        }

        public static bool TryGetTemplateName(string content, out string templateName)
        {
            templateName = string.Empty;
            ArgumentNullException.ThrowIfNull(content);

            var tokens = BirdConfigLexer.Tokenize(content)
                .Where(static token => !token.IsTrivia)
                .ToList();
            if (tokens.Count < 4 ||
                !string.Equals(tokens[0].Text, "template", StringComparison.Ordinal) ||
                !string.Equals(tokens[1].Text, "bgp", StringComparison.Ordinal) ||
                !IsNameToken(tokens[2]) ||
                tokens[3].Text != "{")
            {
                return false;
            }

            templateName = tokens[2].Text;
            return true;
        }

        private static void ParseBody(
            List<BirdSyntaxToken> tokens,
            int start,
            int end,
            string text,
            PeerBuilder builder,
            List<string> warnings)
        {
            var index = start;
            while (index < end)
            {
                if (tokens[index].Text == ";")
                {
                    index++;
                    continue;
                }

                var statementEnd = FindStatementEnd(tokens, index, end);
                if (statementEnd < 0 || statementEnd > end)
                {
                    builder.UnsupportedReason = "块内存在无法闭合的语句。";
                    return;
                }

                if (statementEnd >= end)
                {
                    builder.UnsupportedReason = "块内存在缺少分号的语句。";
                    return;
                }

                var exclusiveEnd = statementEnd < end && tokens[statementEnd].Text == ";"
                    ? statementEnd
                    : statementEnd < end ? statementEnd + 1 : end;
                var first = tokens[index].Text;
                if (first is "ipv4" or "ipv6")
                {
                    var braceIndex = index + 1;
                    if (braceIndex < exclusiveEnd && tokens[braceIndex].Text == "{")
                    {
                        var close = FindMatchingClose(tokens, braceIndex);
                        if (close < 0 || close >= exclusiveEnd)
                        {
                            builder.UnsupportedReason = $"{first} 通道缺少匹配的 '}}'。";
                            return;
                        }

                        var channel = ParseChannel(tokens, braceIndex + 1, close, text, warnings);
                        if (first == "ipv4")
                        {
                            builder.Ipv4 = channel;
                        }
                        else
                        {
                            builder.Ipv6 = channel;
                        }

                        index = exclusiveEnd;
                        continue;
                    }
                }

                if (first == "bfd" && ContainsToken(tokens, index, exclusiveEnd, "{"))
                {
                    builder.ExtraConfig.Add(SliceStatement(text, tokens, index, exclusiveEnd));
                    warnings.Add("bfd { ... } 参数块已保留在“额外配置”中，结构表单只显示开关状态。");
                    index = exclusiveEnd;
                    continue;
                }

                ParseStatement(tokens, index, exclusiveEnd, text, builder, warnings);
                index = exclusiveEnd;
            }

            builder.CaptureComments(text, tokens, start, end);
        }

        private static BirdPeerChannel ParseChannel(
            List<BirdSyntaxToken> tokens,
            int start,
            int end,
            string text,
            List<string> warnings)
        {
            var enabled = true;
            var table = string.Empty;
            var import = string.Empty;
            var export = string.Empty;
            var extra = new List<string>();
            var index = start;
            while (index < end)
            {
                if (tokens[index].Text == ";")
                {
                    index++;
                    continue;
                }

                var statementEnd = FindStatementEnd(tokens, index, end);
                if (statementEnd < 0 || statementEnd > end)
                {
                    warnings.Add("通道内存在无法闭合的语句，已保留为额外配置。");
                    extra.Add(SliceStatement(text, tokens, index, end));
                    break;
                }

                if (statementEnd >= end)
                {
                    extra.Add(SliceStatement(text, tokens, index, end));
                    warnings.Add("通道内存在缺少分号的语句，已保留为额外配置。");
                    break;
                }

                var exclusiveEnd = statementEnd < end && tokens[statementEnd].Text == ";"
                    ? statementEnd
                    : statementEnd < end ? statementEnd + 1 : end;
                var first = tokens[index].Text;
                if (first == "table")
                {
                    table = Slice(text, tokens, index + 1, exclusiveEnd);
                }
                else if (first == "import")
                {
                    var value = Slice(text, tokens, index + 1, exclusiveEnd);
                    if (import.Length == 0)
                    {
                        import = value;
                    }
                    else
                    {
                        extra.Add(SliceStatement(text, tokens, index, exclusiveEnd));
                    }
                }
                else if (first == "export")
                {
                    var value = Slice(text, tokens, index + 1, exclusiveEnd);
                    if (export.Length == 0)
                    {
                        export = value;
                    }
                    else
                    {
                        extra.Add(SliceStatement(text, tokens, index, exclusiveEnd));
                    }
                }
                else
                {
                    extra.Add(SliceStatement(text, tokens, index, exclusiveEnd));
                }

                index = exclusiveEnd;
            }

            return new BirdPeerChannel
            {
                Enabled = enabled,
                Table = table,
                Import = import,
                Export = export,
                Extra = string.Join("\n", extra)
            };
        }

        private static void ParseStatement(
            List<BirdSyntaxToken> tokens,
            int start,
            int end,
            string text,
            PeerBuilder builder,
            List<string> warnings)
        {
            var first = tokens[start].Text;
            switch (first)
            {
                case "local" when start + 2 < end && tokens[start + 1].Text == "as":
                    builder.LocalAs = Slice(text, tokens, start + 2, end);
                    return;
                case "neighbor":
                    {
                        var asIndex = FindToken(tokens, start + 1, end, "as");
                        if (asIndex < 0 || asIndex == start + 1)
                        {
                            builder.UnsupportedReason = "neighbor 语句缺少 'as' 或地址。";
                            return;
                        }

                        builder.RemoteAddress = Slice(text, tokens, start + 1, asIndex);
                        builder.RemoteAs = Slice(text, tokens, asIndex + 1, end);
                        if (builder.RemoteAddress.Length == 0)
                        {
                            builder.UnsupportedReason = "neighbor 语句缺少远端地址。";
                        }
                        else if (builder.RemoteAs.Length == 0)
                        {
                            builder.UnsupportedReason = "neighbor 语句缺少远端 AS。";
                        }

                        return;
                    }
                case "source" when start + 2 < end && tokens[start + 1].Text == "address":
                    builder.SourceAddress = Slice(text, tokens, start + 2, end);
                    return;
                case "description":
                    builder.Description = Unquote(Slice(text, tokens, start + 1, end));
                    return;
                case "passive":
                    builder.Passive = ParseOptionalBoolean(tokens, start + 1, end, defaultValue: true);
                    return;
                case "multihop":
                    {
                        builder.Multihop = true;
                        if (start + 1 < end &&
                            int.TryParse(tokens[start + 1].Text, NumberStyles.None, CultureInfo.InvariantCulture, out var hops))
                        {
                            builder.MultihopHops = hops;
                        }

                        return;
                    }
                case "bfd":
                    builder.Bfd = ParseOptionalBoolean(tokens, start + 1, end, defaultValue: true);
                    return;
                case "hold" when start + 2 < end && tokens[start + 1].Text == "time":
                    if (TryParseInt(tokens, start + 2, end, out var hold))
                    {
                        builder.HoldTime = hold;
                    }

                    return;
                case "keepalive" when start + 2 < end && tokens[start + 1].Text == "time":
                    if (TryParseInt(tokens, start + 2, end, out var keepalive))
                    {
                        builder.KeepaliveTime = keepalive;
                    }

                    return;
                default:
                    builder.ExtraConfig.Add(SliceStatement(text, tokens, start, end));
                    return;
            }
        }

        private static bool ParseOptionalBoolean(
            List<BirdSyntaxToken> tokens,
            int start,
            int end,
            bool defaultValue)
        {
            if (start >= end)
            {
                return defaultValue;
            }

            return tokens[start].Text switch
            {
                "on" or "yes" or "true" => true,
                "off" or "no" or "false" => false,
                _ => defaultValue
            };
        }

        private static bool TryParseInt(
            List<BirdSyntaxToken> tokens,
            int start,
            int end,
            out int value)
        {
            value = 0;
            return start < end &&
                int.TryParse(tokens[start].Text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static int FindStatementEnd(List<BirdSyntaxToken> tokens, int start, int end)
        {
            var depth = 0;
            for (var index = start; index < end; index++)
            {
                var text = tokens[index].Text;
                if (text is "{" or "(" or "[")
                {
                    depth++;
                }
                else if (text is "}" or ")" or "]")
                {
                    if (depth == 0)
                    {
                        return index;
                    }

                    depth--;
                }
                else if (text == ";" && depth == 0)
                {
                    return index;
                }
            }

            return end;
        }

        private static int FindMatchingClose(List<BirdSyntaxToken> tokens, int openIndex)
        {
            var depth = 0;
            for (var index = openIndex; index < tokens.Count; index++)
            {
                if (tokens[index].Text == "{")
                {
                    depth++;
                }
                else if (tokens[index].Text == "}")
                {
                    depth--;
                    if (depth == 0)
                    {
                        return index;
                    }
                }
            }

            return -1;
        }

        private static int FindToken(
            List<BirdSyntaxToken> tokens,
            int start,
            int end,
            string value)
        {
            for (var index = start; index < end; index++)
            {
                if (tokens[index].Text == value)
                {
                    return index;
                }
            }

            return -1;
        }

        private static bool ContainsToken(
            List<BirdSyntaxToken> tokens,
            int start,
            int end,
            string value)
        {
            return FindToken(tokens, start, end, value) >= 0;
        }

        private static string Slice(
            string text,
            List<BirdSyntaxToken> tokens,
            int start,
            int end)
        {
            if (start >= end)
            {
                return string.Empty;
            }

            var startOffset = tokens[start].Start;
            var endOffset = tokens[end - 1].End;
            return text.Substring(startOffset, endOffset - startOffset).Trim();
        }

        private static string SliceStatement(
            string text,
            List<BirdSyntaxToken> tokens,
            int start,
            int end)
        {
            var value = Slice(text, tokens, start, end);
            return value.EndsWith(';') ? value : value + ";";
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            {
                return value[1..^1]
                    .Replace("\\\"", "\"", StringComparison.Ordinal)
                    .Replace("\\\\", "\\", StringComparison.Ordinal);
            }

            return value;
        }

        private static bool IsNameToken(BirdSyntaxToken token)
        {
            return token.Kind is BirdSyntaxTokenKind.Identifier or
                BirdSyntaxTokenKind.Constant or
                BirdSyntaxTokenKind.Keyword or
                BirdSyntaxTokenKind.Type;
        }

        private static BirdPeerParseResult Unsupported(string message, IReadOnlyList<string>? warnings = null)
        {
            return new BirdPeerParseResult
            {
                IsSupported = false,
                Warnings = warnings is null ? [message] : [.. warnings, message]
            };
        }

        private sealed class PeerBuilder
        {
            private readonly List<string> _comments = [];

            public string Name { get; init; } = string.Empty;

            public string Template { get; init; } = string.Empty;

            public string RemoteAddress { get; set; } = string.Empty;

            public string RemoteAs { get; set; } = string.Empty;

            public string LocalAs { get; set; } = string.Empty;

            public string SourceAddress { get; set; } = string.Empty;

            public string Description { get; set; } = string.Empty;

            public bool Passive { get; set; }

            public bool Multihop { get; set; }

            public int? MultihopHops { get; set; }

            public bool Bfd { get; set; }

            public int? HoldTime { get; set; }

            public int? KeepaliveTime { get; set; }

            public BirdPeerChannel Ipv4 { get; set; } = new();

            public BirdPeerChannel Ipv6 { get; set; } = new();

            public List<string> ExtraConfig { get; } = [];

            public string? UnsupportedReason { get; set; }

            public void CaptureComments(
                string text,
                List<BirdSyntaxToken> tokens,
                int start,
                int end)
            {
                // Comments are not part of the statement stream. Keep them in the
                // extra section so hand-written notes survive a structured save.
                var bodyStart = tokens[start].Start;
                var bodyEnd = end > start ? tokens[end - 1].End : bodyStart;
                foreach (var token in BirdConfigLexer.Tokenize(text))
                {
                    if (token.Kind == BirdSyntaxTokenKind.Comment &&
                        token.Start >= bodyStart &&
                        token.End <= bodyEnd)
                    {
                        _comments.Add(token.Text);
                    }
                }
            }

            public BirdPeerDefinition Build()
            {
                var extra = new List<string>(ExtraConfig);
                if (_comments.Count > 0)
                {
                    extra.AddRange(_comments);
                }

                return new BirdPeerDefinition
                {
                    Name = Name,
                    Template = Template,
                    RemoteAddress = RemoteAddress,
                    RemoteAs = RemoteAs,
                    LocalAs = LocalAs,
                    SourceAddress = SourceAddress,
                    Description = Description,
                    Passive = Passive,
                    Multihop = Multihop,
                    MultihopHops = MultihopHops,
                    Bfd = Bfd,
                    HoldTime = HoldTime,
                    KeepaliveTime = KeepaliveTime,
                    Ipv4 = Ipv4,
                    Ipv6 = Ipv6,
                    ExtraConfig = string.Join("\n", extra)
                };
            }
        }
    }
}
