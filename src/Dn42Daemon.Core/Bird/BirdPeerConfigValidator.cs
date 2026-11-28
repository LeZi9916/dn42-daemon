using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird;

/// <summary>
/// Provides helper methods for bird peer config validator.
/// </summary>
public static partial class BirdPeerConfigValidator
{
    /// <summary>
    /// Defines the identifier pattern constant.
    /// </summary>
    private const string IdentifierPattern = "^[A-Za-z_][A-Za-z0-9_]*$";

    /// <summary>
    /// Validates the bird peer config validator.
    /// </summary>
    /// <param name="peer">The peer.</param>
    /// <param name="context">The context.</param>
    /// <returns>The resulting collection.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public static IReadOnlyList<BirdPeerValidationIssue> Validate(
        BirdPeerDefinition peer,
        BirdPeerValidationContext context)
    {
        ArgumentNullException.ThrowIfNull(peer);
        ArgumentNullException.ThrowIfNull(context);

        var issues = new List<BirdPeerValidationIssue>();
        if (BirdVariableRenderer.ContainsVariable(peer.Name) ||
            BirdVariableRenderer.ContainsVariable(peer.Template))
        {
            Error(issues, "Name", "Peer 名称和模板不支持变量；请在地址、AS、通道或额外配置中使用变量。");
            return issues;
        }

        var resolved = ResolvePeer(peer, context, issues);
        if (resolved is null)
        {
            return issues
                .OrderBy(static issue => issue.Severity)
                .ToList();
        }

        if (BirdPeerDefinition.IsNeighborType(resolved.RemoteAs.Trim()) &&
            BirdVariableRenderer.ContainsVariable(peer.RemoteAs))
        {
            Error(issues, "RemoteAs", "用 internal 或 external 指定邻居类型时，请直接填写关键字。");
        }

        var original = peer;
        peer = resolved;
        var name = peer.Name?.Trim() ?? string.Empty;
        if (name.Length == 0 && original.Source is null)
        {
            Error(issues, "Name", "Peer 名称不能为空。");
        }
        else if (name.Length > 0 && !IsSymbol(name))
        {
            Error(issues, "Name", "请输入合法的 BIRD 标识符或单引号名称。");
        }
        else if (name.Length > 0 && context.ExistingNames.Any(existing => SameSymbol(existing, name)))
        {
            Error(issues, "Name", $"Peer 名称 '{name}' 已在当前节点使用。");
        }

        var template = peer.Template?.Trim() ?? string.Empty;
        if (template.Length > 0 && !IsSymbol(template))
        {
            Error(issues, "Template", "请输入合法的 BIRD 模板或协议名称。");
        }
        else if (template.Length > 0 && !context.TemplateNames.Any(existing => SameSymbol(existing, template)))
        {
            Warning(issues, "Template", $"未在当前配置块列表中找到 '{template}'，由节点 BIRD 检查继承关系。");
        }

        var remoteAddress = peer.RemoteAddress?.Trim() ?? string.Empty;
        if (remoteAddress.Length == 0 && template.Length == 0)
        {
            Error(issues, "RemoteAddress", "远端地址不能为空。");
        }
        else if (remoteAddress.Length > 0 && !IsEndpoint(remoteAddress, allowRange: true))
        {
            Error(issues, "RemoteAddress", $"无法解析远端地址 '{remoteAddress}'。");
        }
        else if (context.ExistingRemoteAddresses.Contains(NormalizeAddress(remoteAddress)))
        {
            Warning(issues, "RemoteAddress", $"远端地址 '{remoteAddress}' 已有其他 Peer 使用。");
        }

        ValidateAs(issues, "RemoteAs", peer.RemoteAs,
            required: template.Length == 0 && peer.NeighborType.Length == 0, "远端 AS");
        ValidateAs(issues, "LocalAs", peer.LocalAs, required: template.Length == 0, "本地 AS");

        var sourceAddress = peer.SourceAddress?.Trim() ?? string.Empty;
        if (sourceAddress.Length > 0 && TryParseAddress(sourceAddress, out var sourceIp))
        {
            if (TryParseAddress(remoteAddress, out var remote) &&
                sourceIp!.AddressFamily != remote!.AddressFamily)
            {
                Error(issues, "SourceAddress", "源地址与远端地址的地址族不一致。");
            }
        }
        else if (sourceAddress.Length > 0 && !IsEndpoint(sourceAddress))
        {
            Error(issues, "SourceAddress", $"无法解析源地址 '{sourceAddress}'。");
        }

        if (peer.LocalAddress.Length > 0 && !IsEndpoint(peer.LocalAddress))
        {
            Error(issues, "LocalAddress", "无法解析本地地址。");
        }

        if (peer.MultihopHops is int hops && (hops < 1 || hops > 255))
        {
            Error(issues, "Multihop", "多跳跳数必须在 1..255 之间。");
        }

        ValidateTimer(issues, "HoldTime", peer.HoldTime, "Hold time", allowZero: true);
        ValidateTimer(issues, "KeepaliveTime", peer.KeepaliveTime, "Keepalive time", allowZero: false);
        if (peer.HoldTime is int hold && peer.KeepaliveTime is int keepalive && keepalive > hold)
        {
            Warning(issues, "KeepaliveTime", "Keepalive 时间大于 Hold time，BIRD 可能无法建立稳定会话。");
        }

        if (template.Length == 0 && !peer.Ipv4.Enabled && !peer.Ipv6.Enabled && !HasAdditionalChannel(peer.ExtraConfig))
        {
            Error(issues, "Channels", "没有模板时至少需要启用一个 BIRD 通道。");
        }

        if (name.Length > 0 || original.Source is not null)
        {
            try
            {
                var source = BirdPeerConfigWriter.Write(original);
                var reparsed = BirdPeerConfigParser.Parse(source);
                if (!reparsed.IsSupported)
                {
                    foreach (var warning in reparsed.Warnings)
                    {
                        Error(issues, "Config", warning);
                    }
                }

                var generated = BirdVariableRenderer.Render(source, context.Variables);
                if (!generated.Success)
                {
                    foreach (var issue in generated.Issues)
                    {
                        Error(issues, "Config", issue.Message);
                    }
                }

                foreach (var diagnostic in BirdConfigSyntaxChecker.Analyze(generated.Text).Diagnostics)
                {
                    var message = "生成配置：" + diagnostic.Message;
                    if (diagnostic.Severity == BirdSyntaxSeverity.Error)
                    {
                        Error(issues, "Config", message);
                    }
                    else
                    {
                        Warning(issues, "Config", message);
                    }
                }
            }
            catch (ArgumentException ex)
            {
                Error(issues, "Config", ex.Message);
            }
        }

        return issues
            .OrderBy(static issue => issue.Severity)
            .ToList();
    }

    /// <summary>
    /// Resolves the peer.
    /// </summary>
    /// <param name="peer">The peer.</param>
    /// <param name="context">The context.</param>
    /// <param name="issues">The issues.</param>
    /// <returns>The result of the operation.</returns>
    private static BirdPeerDefinition? ResolvePeer(
        BirdPeerDefinition peer,
        BirdPeerValidationContext context,
        List<BirdPeerValidationIssue> issues)
    {
        var resolved = peer with
        {
            LocalAddress = ResolveText(peer.LocalAddress, "LocalAddress", context, issues),
            LocalPort = ResolveText(peer.LocalPort, "LocalPort", context, issues),
            RemotePort = ResolveText(peer.RemotePort, "RemotePort", context, issues),
            MultihopExpression = ResolveText(peer.MultihopExpression, "Multihop", context, issues),
            HoldTimeExpression = ResolveText(peer.HoldTimeExpression, "HoldTime", context, issues),
            KeepaliveTimeExpression = ResolveText(peer.KeepaliveTimeExpression, "KeepaliveTime", context, issues),
            RemoteAddress = ResolveText(peer.RemoteAddress, "RemoteAddress", context, issues),
            RemoteAs = ResolveText(peer.RemoteAs, "RemoteAs", context, issues),
            LocalAs = ResolveText(peer.LocalAs, "LocalAs", context, issues),
            SourceAddress = ResolveText(peer.SourceAddress, "SourceAddress", context, issues),
            Description = ResolveText(peer.Description, "Description", context, issues),
            Ipv4 = ResolveChannel(peer.Ipv4, "Ipv4", context, issues),
            Ipv6 = ResolveChannel(peer.Ipv6, "Ipv6", context, issues),
            ExtraConfig = ResolveText(peer.ExtraConfig, "ExtraConfig", context, issues)
        };

        return HasNullResolvedFields(resolved) ? null : resolved;
    }

    /// <summary>
    /// Resolves the channel.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="prefix">The prefix.</param>
    /// <param name="context">The context.</param>
    /// <param name="issues">The issues.</param>
    /// <returns>The result of the operation.</returns>
    private static BirdPeerChannel ResolveChannel(
        BirdPeerChannel channel,
        string prefix,
        BirdPeerValidationContext context,
        List<BirdPeerValidationIssue> issues)
    {
        return new BirdPeerChannel
        {
            Enabled = channel.Enabled,
            Table = ResolveText(channel.Table, prefix + ".Table", context, issues),
            Import = ResolveText(channel.Import, prefix + ".Import", context, issues),
            Export = ResolveText(channel.Export, prefix + ".Export", context, issues),
            Extra = ResolveText(channel.Extra, prefix + ".Extra", context, issues)
        };
    }

    /// <summary>
    /// Resolves the text.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="field">The field.</param>
    /// <param name="context">The context.</param>
    /// <param name="issues">The issues.</param>
    /// <returns>The resulting string.</returns>
    private static string ResolveText(
        string value,
        string field,
        BirdPeerValidationContext context,
        List<BirdPeerValidationIssue> issues)
    {
        var result = BirdVariableRenderer.Render(value ?? string.Empty, context.Variables);
        if (result.Success)
        {
            return result.Text;
        }

        foreach (var issue in result.Issues)
        {
            Error(issues, field, issue.Message);
        }

        return null!;
    }

    /// <summary>
    /// Determines whether null resolved fields is present.
    /// </summary>
    /// <param name="peer">The peer.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool HasNullResolvedFields(BirdPeerDefinition peer)
    {
        return peer.LocalAddress is null || peer.LocalPort is null || peer.RemotePort is null ||
            peer.MultihopExpression is null || peer.HoldTimeExpression is null || peer.KeepaliveTimeExpression is null ||
            peer.RemoteAddress is null ||
            peer.RemoteAs is null ||
            peer.LocalAs is null ||
            peer.SourceAddress is null ||
            peer.Description is null ||
            peer.ExtraConfig is null ||
            HasNullResolvedChannel(peer.Ipv4) ||
            HasNullResolvedChannel(peer.Ipv6);
    }

    /// <summary>
    /// Determines whether null resolved channel is present.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool HasNullResolvedChannel(BirdPeerChannel channel)
    {
        return channel.Table is null ||
            channel.Import is null ||
            channel.Export is null ||
            channel.Extra is null;
    }

    /// <summary>
    /// Parses a BIRD IP literal with an optional interface symbol after the percent sign.
    /// </summary>
    /// <param name="value">The IP literal and optional interface symbol.</param>
    /// <param name="address">The IP address without the interface name.</param>
    /// <returns>True when the address and optional interface symbol are syntactically valid.</returns>
    public static bool TryParseAddress(string value, out IPAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var candidate = value.Trim();
        var scope = candidate.IndexOf('%', StringComparison.Ordinal);
        if (scope >= 0)
        {
            var interfaceTokens = BirdConfigLexer.Tokenize(candidate[(scope + 1)..].Trim());
            if (interfaceTokens.Count != 1 ||
                interfaceTokens[0].Kind is not (BirdSyntaxTokenKind.Identifier or BirdSyntaxTokenKind.Constant))
            {
                return false;
            }

            candidate = candidate[..scope].TrimEnd();
        }

        return IPAddress.TryParse(candidate, out address);
    }

    /// <summary>
    /// Validates the as.
    /// </summary>
    /// <param name="issues">The issues.</param>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <param name="required">The required.</param>
    /// <param name="label">The label.</param>
    private static void ValidateAs(
        List<BirdPeerValidationIssue> issues,
        string field,
        string value,
        bool required,
        string label)
    {
        var candidate = value?.Trim() ?? string.Empty;
        if (candidate.Length == 0)
        {
            if (required)
            {
                Error(issues, field, label + "不能为空。");
            }

            return;
        }

        if (IsSymbol(candidate) || IsExpression(candidate))
        {
            return;
        }

        var hexadecimal = candidate.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!uint.TryParse(hexadecimal ? candidate.AsSpan(2) : candidate.AsSpan(),
                hexadecimal ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture, out var asn) || asn == 0)
        {
            Error(issues, field, label + "必须是有效的 AS 数字、标识符或括号表达式。");
        }
    }

    /// <summary>
    /// Validates the timer.
    /// </summary>
    /// <param name="issues">The issues.</param>
    /// <param name="field">The field.</param>
    /// <param name="value">The value.</param>
    /// <param name="label">The label.</param>
    /// <param name="allowZero">Whether zero disables the timer.</param>
    private static void ValidateTimer(
        List<BirdPeerValidationIssue> issues,
        string field,
        int? value,
        string label,
        bool allowZero)
    {
        var minimum = allowZero ? 3 : 1;
        if (value is int seconds && (seconds < minimum || seconds > 65535) && !(allowZero && seconds == 0))
        {
            Error(issues, field, allowZero ? label + "必须为 0 或 3..65535。" : label + "必须为 1..65535。");
        }
    }

    /// <summary>Checks a BIRD symbol, including an apostrophed symbol.</summary>
    /// <param name="value">The symbol text.</param>
    /// <returns>Whether the text is syntactically a symbol.</returns>
    private static bool IsSymbol(string value)
    {
        return Regex.IsMatch(value, IdentifierPattern, RegexOptions.CultureInvariant) ||
               (value.StartsWith('\'') && BirdConfigLexer.Tokenize(value) is [{ Kind: BirdSyntaxTokenKind.Identifier }]);
    }

    /// <summary>Compares spellings of the same BIRD symbol.</summary>
    /// <param name="left">The first spelling.</param>
    /// <param name="right">The second spelling.</param>
    /// <returns>Whether they denote the same name.</returns>
    private static bool SameSymbol(string left, string right)
    {
        return string.Equals(left.Trim('\''), right.Trim('\''), StringComparison.Ordinal);
    }

    /// <summary>Recognizes a parenthesized BIRD constant expression.</summary>
    /// <param name="value">The expression text.</param>
    /// <returns>Whether it is enclosed in parentheses.</returns>
    private static bool IsExpression(string value)
    {
        return value.Length > 2 && value[0] == '(' && value[^1] == ')';
    }

    /// <summary>Checks the spelling of a BIRD endpoint or a dynamic neighbor range.</summary>
    /// <param name="value">The endpoint text.</param>
    /// <param name="allowRange">Whether dynamic neighbor prefixes are allowed.</param>
    /// <returns>Whether the endpoint has a supported BIRD form.</returns>
    private static bool IsEndpoint(string value, bool allowRange = false)
    {
        if (allowRange && value.Length > 5 && value.StartsWith("range", StringComparison.Ordinal) && char.IsWhiteSpace(value[5]))
        {
            var range = value[6..].Trim();
            return IsSymbol(range) || IsExpression(range) ||
                   BirdConfigLexer.TryParseNetworkLiteral(range, out _, out var length) && length >= 0;
        }

        return TryParseAddress(value, out _) || IsSymbol(value) || IsExpression(value);
    }

    /// <summary>Checks the top-level extra settings for a channel outside the dedicated form.</summary>
    /// <param name="extra">The raw extra settings.</param>
    /// <returns>Whether the source declares another BIRD channel.</returns>
    private static bool HasAdditionalChannel(string extra)
    {
        return BirdPeerConfigParser.GetStatements(extra).Any(statement =>
        {
            var token = BirdConfigLexer.Tokenize(statement).FirstOrDefault(static item => !item.IsTrivia);
            return token?.Text is "ipv4" or "ipv6" or "vpn4" or "vpn6" or "flow4" or "flow6" or
                "mpls" or "evpn" or "neighbors";
        });
    }

    /// <summary>
    /// Normalizes the address.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>The resulting string.</returns>
    public static string NormalizeAddress(string value)
    {
        if (!TryParseAddress(value, out var address))
        {
            return value.Trim();
        }

        var scope = value.IndexOf('%');
        return scope < 0 ? address!.ToString() : address + "%" + value[(scope + 1)..].Trim().Trim('\'');
    }

    /// <summary>
    /// Performs the error operation.
    /// </summary>
    /// <param name="issues">The issues.</param>
    /// <param name="field">The field.</param>
    /// <param name="message">The message.</param>
    private static void Error(
        List<BirdPeerValidationIssue> issues,
        string field,
        string message)
    {
        issues.Add(new BirdPeerValidationIssue
        {
            Severity = BirdPeerValidationSeverity.Error,
            Field = field,
            Message = message
        });
    }

    /// <summary>
    /// Performs the warning operation.
    /// </summary>
    /// <param name="issues">The issues.</param>
    /// <param name="field">The field.</param>
    /// <param name="message">The message.</param>
    private static void Warning(
        List<BirdPeerValidationIssue> issues,
        string field,
        string message)
    {
        issues.Add(new BirdPeerValidationIssue
        {
            Severity = BirdPeerValidationSeverity.Warning,
            Field = field,
            Message = message
        });
    }
}
