using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Dn42Daemon.Core.Bird;

/// <summary>
/// Parses a Bird <c>protocol bgp</c> block into the structured Peer model.
/// Unsupported constructs are reported instead of being silently rewritten.
/// </summary>
public static class BirdPeerConfigParser
{
    /// <summary>
    /// Parses the bird peer config parser.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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
        var headerIndex = nameIndex;
        var name = string.Empty;
        if (headerIndex < tokens.Count && tokens[headerIndex].Text is not ("{" or "from") && IsNameToken(tokens[headerIndex]))
        {
            name = tokens[headerIndex++].Text;
        }

        var templateStart = headerIndex;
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

        if (tokens.Any(static token => token.Text == "include"))
        {
            return Unsupported("Peer 或通道内的 include 可引入配置字段，请在 Bird 配置块中编辑。");
        }

        var source = new BirdPeerSource(content, tokens[closeIndex].Start, "    ");
        var nameToken = tokens[nameIndex];
        source.Add(nameof(BirdPeerDefinition.Name), nameToken.Start, name.Length == 0 ? nameToken.Start : nameToken.End);
        source.Add(nameof(BirdPeerDefinition.Template), tokens[templateStart].Start,
            template.Length == 0 ? tokens[templateStart].Start : tokens[templateStart + 1].End);
        var builder = new PeerBuilder { Name = name, Template = template };
        ParseBody(tokens, headerIndex + 1, closeIndex, content, builder, source);
        if (builder.UnsupportedReason is not null)
        {
            return Unsupported(builder.UnsupportedReason, warnings);
        }

        if (template.Length == 0 && (builder.RemoteAddress.Length == 0 ||
            builder.RemoteAs.Length == 0 && builder.NeighborType.Length == 0))
        {
            return Unsupported("neighbor 缺少地址、远端 AS 或邻居类型。", warnings);
        }

        var peer = builder.Build();
        source.OriginalFields = BirdPeerConfigWriter.GetFields(peer);
        return new BirdPeerParseResult
        {
            IsSupported = true,
            Peer = peer with { Source = source },
            Warnings = warnings
        };
    }

    /// <summary>
    /// Determines whether bgpp peer block.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    public static bool IsBgppPeerBlock(string content)
    {
        return Parse(content).IsSupported;
    }

    /// <summary>
    /// Performs the looks like bgpp peer operation.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

    /// <summary>
    /// Attempts to get template name.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <param name="templateName">The template name.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public static bool TryGetTemplateName(string content, out string templateName)
    {
        templateName = string.Empty;
        ArgumentNullException.ThrowIfNull(content);

        var names = GetInheritanceNames(content, includeProtocols: false);
        templateName = names.Count == 0 ? string.Empty : names[0];
        return templateName.Length > 0;
    }

    /// <summary>Finds named top-level BGP declarations that can be inherited.</summary>
    /// <param name="content">The BIRD configuration fragment.</param>
    /// <param name="includeProtocols">Whether to include named protocol instances.</param>
    /// <returns>The names with their original apostrophes.</returns>
    /// <exception cref="ArgumentNullException">The configuration is null.</exception>
    public static IReadOnlyList<string> GetInheritanceNames(string content, bool includeProtocols = true)
    {
        var tokens = BirdConfigLexer.Tokenize(content).Where(static token => !token.IsTrivia).ToList();
        var names = new List<string>();
        var depth = 0;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (depth == 0 && (token.Text == "template" || includeProtocols && token.Text == "protocol") &&
                index + 3 < tokens.Count && tokens[index + 1].Text == "bgp" &&
                tokens[index + 2].Text != "from" && IsNameToken(tokens[index + 2]) &&
                tokens[index + 3].Text is "{" or "from")
            {
                names.Add(tokens[index + 2].Text);
            }

            depth += token.Text switch { "{" => 1, "}" => -1, _ => 0 };
        }

        return names;
    }

    /// <summary>Parses declaration bodies from the root template to the edited protocol.</summary>
    /// <param name="peer">The explicitly configured peer.</param>
    /// <param name="declarations">Active declarations indexed by their unquoted name.</param>
    /// <returns>The effective peer, or the explicit peer if a declaration is unavailable or ambiguous.</returns>
    internal static BirdPeerDefinition ResolveInheritance(BirdPeerDefinition peer, IReadOnlyDictionary<string, string?> declarations)
    {
        if (string.IsNullOrWhiteSpace(peer.Template))
        {
            return peer;
        }

        var layers = new Stack<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { peer.Name.Trim('\'') };
        var parent = peer.Template;
        while (parent.Length > 0)
        {
            var symbol = parent.Trim('\'');
            if (!visited.Add(symbol) || !declarations.TryGetValue(symbol, out var declaration) || declaration is null)
            {
                return peer;
            }

            var tokens = BirdConfigLexer.Tokenize(declaration).Where(static token => !token.IsTrivia).ToList();
            parent = tokens.Count > 4 && tokens[3].Text == "from" ? tokens[4].Text : string.Empty;
            layers.Push(declaration);
        }

        string source;
        try
        {
            source = BirdPeerConfigWriter.Write(peer);
        }
        catch (ArgumentException)
        {
            return peer;
        }

        var builder = new PeerBuilder { Name = peer.Name, Template = peer.Template };
        foreach (var layer in layers.Append(source))
        {
            var tokens = BirdConfigLexer.Tokenize(layer).Where(static token => !token.IsTrivia).ToList();
            var open = tokens.FindIndex(static token => token.Text == "{");
            var close = open < 0 ? -1 : FindMatchingClose(tokens, open);
            if (close < 0 ||
                tokens.Any(static token => token.Text == "include"))
            {
                return peer;
            }

            ParseBody(tokens, open + 1, close, layer, builder, source: null);
            if (builder.UnsupportedReason is not null)
            {
                return peer;
            }
        }

        return builder.Build();
    }

    /// <summary>
    /// Parses the body.
    /// </summary>
    /// <param name="tokens">The tokens.</param>
    /// <param name="start">The start.</param>
    /// <param name="end">The end.</param>
    /// <param name="text">The text.</param>
    /// <param name="builder">The builder.</param>
    /// <param name="source">Optional source ranges for editing a standalone declaration.</param>
    private static void ParseBody(
        List<BirdSyntaxToken> tokens,
        int start,
        int end,
        string text,
        PeerBuilder builder,
        BirdPeerSource? source)
    {
        var hasIpv4 = false;
        var hasIpv6 = false;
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

            if (statementEnd >= end || tokens[statementEnd].Text != ";")
            {
                builder.UnsupportedReason = "块内存在缺少分号的语句。";
                return;
            }

            var first = tokens[index].Text;
            var endOffset = tokens[statementEnd].End;
            if (first is "ipv4" or "ipv6" &&
                (index + 1 == statementEnd || tokens[index + 1].Text == "{"))
            {
                var maybePresent = first == "ipv4" ? hasIpv4 : hasIpv6;
                if (maybePresent)
                {
                    builder.UnsupportedReason = "配置块包含重复的 IP 通道，请在 Bird 配置块中编辑。";
                    return;
                }

                var inherited = first == "ipv4" ? builder.Ipv4 : builder.Ipv6;
                var channel = inherited with { Enabled = true };
                if (index + 1 < statementEnd)
                {
                    var close = FindMatchingClose(tokens, index + 1);
                    if (close != statementEnd - 1)
                    {
                        builder.UnsupportedReason = $"无法安全拆分 {first} 通道。";
                        return;
                    }

                    channel = ParseChannel(tokens, index, close, statementEnd, text, channel);
                }

                if (first == "ipv4")
                {
                    builder.Ipv4 = channel;
                    hasIpv4 = true;
                }
                else
                {
                    builder.Ipv6 = channel;
                    hasIpv6 = true;
                }

                source?.Add(first == "ipv4" ? nameof(BirdPeerDefinition.Ipv4) : nameof(BirdPeerDefinition.Ipv6),
                    tokens[index].Start, endOffset);
            }
            else
            {
                var field = ParseStatement(tokens, index, statementEnd, text, builder);
                if (field == BirdPeerConfigWriter.ExtraField)
                {
                    builder.ExtraConfig.Add(text[tokens[index].Start..endOffset]);
                }

                source?.Add(field, tokens[index].Start, endOffset);
            }

            index = statementEnd + 1;
        }
    }

    /// <summary>Parses an IPv4 or IPv6 channel and retains its statement locations.</summary>
    /// <param name="tokens">The complete Peer's tokens.</param>
    /// <param name="first">The channel keyword index.</param>
    /// <param name="close">The closing brace index.</param>
    /// <param name="terminator">The channel semicolon index.</param>
    /// <param name="text">The complete peer text.</param>
    /// <param name="channel">The channel settings inherited from earlier declarations.</param>
    /// <returns>The channel fields and their original source.</returns>
    private static BirdPeerChannel ParseChannel(
        List<BirdSyntaxToken> tokens, int first, int close, int terminator, string text, BirdPeerChannel channel)
    {
        var source = new BirdPeerSource(text, tokens[close].Start, "        ");
        var extra = new List<string>();
        if (channel.Extra.Length > 0)
        {
            extra.Add(channel.Extra);
        }
        for (var index = first + 2; index < close;)
        {
            var end = FindStatementEnd(tokens, index, close);
            var field = BirdPeerConfigWriter.ExtraField;
            if (end >= close)
            {
                extra.Add(text[tokens[index].Start..tokens[close].Start].TrimEnd());
                source.Add(field, tokens[index].Start, tokens[close].Start);
                break;
            }

            var value = Slice(text, tokens, index + 1, end);
            var keyword = tokens[index].Text;
            if (keyword == "table")
            {
                channel = channel with { Table = value };
                field = nameof(BirdPeerChannel.Table);
            }
            else if (keyword is "import" or "export" && index + 1 < end &&
                     tokens[index + 1].Text is not ("table" or "limit" or "keep" or "settle"))
            {
                if (keyword == "import")
                {
                    channel = channel with { Import = value };
                    field = nameof(BirdPeerChannel.Import);
                }
                else
                {
                    channel = channel with { Export = value };
                    field = nameof(BirdPeerChannel.Export);
                }
            }
            else
            {
                extra.Add(text[tokens[index].Start..tokens[end].End]);
            }

            source.Add(field, tokens[index].Start, tokens[end].End);
            index = end + 1;
        }

        channel = channel with { Extra = string.Join("\n", extra) };
        source = source.Slice(tokens[first].Start, tokens[terminator].End);
        source.OriginalFields = BirdPeerConfigWriter.GetChannelFields(channel);
        return channel with { Source = source };
    }

    /// <summary>Populates the field controlled by a source statement.</summary>
    /// <param name="tokens">The complete Peer's tokens.</param>
    /// <param name="start">The statement keyword index.</param>
    /// <param name="end">The terminating semicolon index.</param>
    /// <param name="text">The complete Peer text.</param>
    /// <param name="builder">The model being parsed.</param>
    /// <returns>The controlling field name.</returns>
    private static string ParseStatement(List<BirdSyntaxToken> tokens, int start, int end, string text, PeerBuilder builder)
    {
        var value = Slice(text, tokens, start + 1, end);
        switch (tokens[start].Text)
        {
            case "local" when start + 1 < end && tokens[start + 1].Text != "role":
                ParseEndpoint(tokens, start + 1, end, text, builder, local: true);
                return nameof(BirdPeerDefinition.LocalAs);
            case "neighbor":
                ParseEndpoint(tokens, start + 1, end, text, builder, local: false);
                return nameof(BirdPeerDefinition.RemoteAddress);
            case "source" when start + 2 < end && tokens[start + 1].Text == "address":
                builder.SourceAddress = Slice(text, tokens, start + 2, end);
                return nameof(BirdPeerDefinition.SourceAddress);
            case "description":
                builder.Description = Unquote(value);
                return nameof(BirdPeerDefinition.Description);
            case "passive":
                builder.Passive = value is not ("off" or "no" or "false" or "0");
                return nameof(BirdPeerDefinition.Passive);
            case "direct":
                builder.Multihop = false;
                builder.MultihopHops = null;
                builder.MultihopExpression = string.Empty;
                return nameof(BirdPeerDefinition.Multihop);
            case "multihop":
                builder.Multihop = true;
                builder.MultihopHops = ParseInteger(value);
                builder.MultihopExpression = builder.MultihopHops is null ? value : string.Empty;
                return nameof(BirdPeerDefinition.Multihop);
            case "bfd":
                builder.Bfd = value is not ("off" or "no" or "false" or "0");
                return nameof(BirdPeerDefinition.Bfd);
            case "hold" when start + 2 < end && tokens[start + 1].Text == "time":
                value = Slice(text, tokens, start + 2, end);
                builder.HoldTime = ParseInteger(value);
                builder.HoldTimeExpression = builder.HoldTime is null ? value : string.Empty;
                return nameof(BirdPeerDefinition.HoldTime);
            case "keepalive" when start + 2 < end && tokens[start + 1].Text == "time":
                value = Slice(text, tokens, start + 2, end);
                builder.KeepaliveTime = ParseInteger(value);
                builder.KeepaliveTimeExpression = builder.KeepaliveTime is null ? value : string.Empty;
                return nameof(BirdPeerDefinition.KeepaliveTime);
            default:
                return BirdPeerConfigWriter.ExtraField;
        }
    }

    /// <summary>Combines local or remote endpoint fields supplied across one or more clauses.</summary>
    /// <param name="tokens">The source tokens.</param>
    /// <param name="start">The first argument index.</param>
    /// <param name="end">The terminating semicolon index.</param>
    /// <param name="text">The source configuration.</param>
    /// <param name="builder">The model being parsed.</param>
    /// <param name="local">Whether the clause describes the local endpoint.</param>
    private static void ParseEndpoint(List<BirdSyntaxToken> tokens, int start, int end, string text, PeerBuilder builder, bool local)
    {
        var index = FindEndpointOption(tokens, start, end);
        if (index > start)
        {
            if (local)
            {
                builder.LocalAddress = Slice(text, tokens, start, index);
            }
            else
            {
                builder.RemoteAddress = Slice(text, tokens, start, index);
            }
        }

        while (index < end)
        {
            var name = tokens[index].Text;
            var next = FindEndpointOption(tokens, index + 1, end);
            var value = Slice(text, tokens, index + 1, next);
            switch (name)
            {
                case "as" when value.Length > 0:
                    if (local)
                    {
                        builder.LocalAs = value;
                    }
                    else
                    {
                        builder.RemoteAs = value;
                    }

                    break;
                case "port" when value.Length > 0:
                    if (local)
                    {
                        builder.LocalPort = value;
                    }
                    else
                    {
                        builder.RemotePort = value;
                    }

                    break;
                case "internal" or "external" when !local && value.Length == 0:
                    builder.NeighborType = name;
                    break;
                case "onlink" when !local && value.Length == 0:
                    builder.NeighborOnlink = true;
                    break;
                default:
                    builder.UnsupportedReason = "local 或 neighbor 子选项无法安全解析，请在 Bird 配置块中编辑。";
                    return;
            }

            index = next;
        }
    }

    /// <summary>Finds endpoint option keywords outside expressions and interface names.</summary>
    /// <param name="tokens">The source tokens.</param>
    /// <param name="start">The search start index.</param>
    /// <param name="end">The search end index.</param>
    /// <returns>The next option index or the end.</returns>
    private static int FindEndpointOption(List<BirdSyntaxToken> tokens, int start, int end)
    {
        var depth = 0;
        for (var index = start; index < end; index++)
        {
            var word = tokens[index].Text;
            if (depth == 0 && word is ("as" or "port" or "internal" or "external" or "onlink") &&
                tokens[index - 1].Text != "%")
            {
                return index;
            }

            depth += word switch { "(" or "[" or "{" => 1, ")" or "]" or "}" => -1, _ => 0 };
        }

        return end;
    }

    /// <summary>Parses an option when it is a decimal literal.</summary>
    /// <param name="value">The option's source text.</param>
    /// <returns>The literal value or null for an expression.</returns>
    private static int? ParseInteger(string value)
    {
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result) ? result : null;
    }

    /// <summary>Splits raw text into statements while respecting nested blocks.</summary>
    /// <param name="text">The raw BIRD settings.</param>
    /// <returns>The source of each setting.</returns>
    internal static List<string> GetStatements(string text)
    {
        var tokens = BirdConfigLexer.Tokenize(text).Where(static token => !token.IsTrivia).ToList();
        var result = new List<string>();
        var start = 0;
        for (var index = 0; index < tokens.Count;)
        {
            var end = FindStatementEnd(tokens, index, tokens.Count);
            if (end >= tokens.Count)
            {
                break;
            }

            result.Add(text[start..tokens[end].End].Trim());
            start = tokens[end].End;
            index = end + 1;
        }

        if (!string.IsNullOrWhiteSpace(text[start..]))
        {
            result.Add(text[start..].Trim());
        }

        return result;
    }

    /// <summary>
    /// Finds the statement end.
    /// </summary>
    /// <param name="tokens">The tokens.</param>
    /// <param name="start">The start.</param>
    /// <param name="end">The end.</param>
    /// <returns>The resulting numeric value.</returns>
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

    /// <summary>
    /// Finds the matching close.
    /// </summary>
    /// <param name="tokens">The tokens.</param>
    /// <param name="openIndex">The open index.</param>
    /// <returns>The resulting numeric value.</returns>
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

    /// <summary>
    /// Performs the slice operation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="tokens">The tokens.</param>
    /// <param name="start">The start.</param>
    /// <param name="end">The end.</param>
    /// <returns>The resulting string.</returns>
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

    /// <summary>
    /// Performs the unquote operation.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The resulting string.</returns>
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

    /// <summary>
    /// Determines whether name token.
    /// </summary>
    /// <param name="token">The token.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool IsNameToken(BirdSyntaxToken token)
    {
        return token.Kind is BirdSyntaxTokenKind.Identifier or
            BirdSyntaxTokenKind.Constant or
            BirdSyntaxTokenKind.Keyword or
            BirdSyntaxTokenKind.Type;
    }

    /// <summary>
    /// Performs the unsupported operation.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="warnings">The warnings.</param>
    /// <returns>The result of the operation.</returns>
    private static BirdPeerParseResult Unsupported(string message, IReadOnlyList<string>? warnings = null)
    {
        return new BirdPeerParseResult
        {
            IsSupported = false,
            Warnings = warnings is null ? [message] : [.. warnings, message]
        };
    }

    /// <summary>
    /// Represents the Peer builder.
    /// </summary>
    private sealed class PeerBuilder
    {
        /// <summary>The local endpoint IP.</summary>
        public string LocalAddress { get; set; } = string.Empty;

        /// <summary>The optional local port.</summary>
        public string LocalPort { get; set; } = string.Empty;

        /// <summary>The optional remote port.</summary>
        public string RemotePort { get; set; } = string.Empty;

        /// <summary>The explicit neighbor type.</summary>
        public string NeighborType { get; set; } = string.Empty;

        /// <summary>Whether the neighbor is onlink.</summary>
        public bool NeighborOnlink { get; set; }

        /// <summary>The non-literal multihop expression.</summary>
        public string MultihopExpression { get; set; } = string.Empty;

        /// <summary>The non-literal hold time expression.</summary>
        public string HoldTimeExpression { get; set; } = string.Empty;

        /// <summary>The non-literal keepalive time expression.</summary>
        public string KeepaliveTimeExpression { get; set; } = string.Empty;

        /// <summary>
        /// Gets or initializes the peer name.
        /// </summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the peer template.
        /// </summary>
        public string Template { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the remote address.
        /// </summary>
        public string RemoteAddress { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the remote ASN.
        /// </summary>
        public string RemoteAs { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the local ASN.
        /// </summary>
        public string LocalAs { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the source address.
        /// </summary>
        public string SourceAddress { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the peer description.
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the peer is passive.
        /// </summary>
        public bool Passive { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether multihop is enabled.
        /// </summary>
        public bool Multihop { get; set; }

        /// <summary>
        /// Gets or sets the multihop hop count.
        /// </summary>
        public int? MultihopHops { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether BFD is enabled.
        /// </summary>
        public bool Bfd { get; set; }

        /// <summary>
        /// Gets or sets the BGP hold time.
        /// </summary>
        public int? HoldTime { get; set; }

        /// <summary>
        /// Gets or sets the BGP keepalive time.
        /// </summary>
        public int? KeepaliveTime { get; set; }

        /// <summary>
        /// Gets or sets the IPv4 channel settings.
        /// </summary>
        public BirdPeerChannel Ipv4 { get; set; } = new();

        /// <summary>
        /// Gets or sets the IPv6 channel settings.
        /// </summary>
        public BirdPeerChannel Ipv6 { get; set; } = new();

        /// <summary>
        /// Gets the extra configuration lines.
        /// </summary>
        public List<string> ExtraConfig { get; } = [];

        /// <summary>
        /// Gets or sets the reason why the peer is unsupported.
        /// </summary>
        public string? UnsupportedReason { get; set; }

        /// <summary>Builds a Peer from the extracted values.</summary>
        /// <returns>The structured Peer fields.</returns>
        public BirdPeerDefinition Build()
        {
            var hasAs = RemoteAs.Length > 0;
            return new BirdPeerDefinition
            {
                Name = Name,
                Template = Template,
                RemoteAddress = RemoteAddress,
                RemoteAs = hasAs ? RemoteAs : NeighborType,
                NeighborType = hasAs ? NeighborType : string.Empty,
                RemotePort = RemotePort,
                NeighborOnlink = NeighborOnlink,
                LocalAs = LocalAs,
                LocalAddress = LocalAddress,
                LocalPort = LocalPort,
                SourceAddress = SourceAddress,
                Description = Description,
                Passive = Passive,
                Multihop = Multihop,
                MultihopHops = MultihopHops,
                MultihopExpression = MultihopExpression,
                Bfd = Bfd,
                HoldTime = HoldTime,
                HoldTimeExpression = HoldTimeExpression,
                KeepaliveTime = KeepaliveTime,
                KeepaliveTimeExpression = KeepaliveTimeExpression,
                Ipv4 = Ipv4,
                Ipv6 = Ipv6,
                ExtraConfig = string.Join("\n", ExtraConfig)
            };
        }
    }
}
