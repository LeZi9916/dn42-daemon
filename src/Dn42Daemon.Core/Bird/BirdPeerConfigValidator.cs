using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird
{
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

            peer = resolved;
            var name = peer.Name?.Trim() ?? string.Empty;
            if (name.Length == 0)
            {
                Error(issues, "Name", "Peer 名称不能为空。");
            }
            else if (!Regex.IsMatch(name, IdentifierPattern, RegexOptions.CultureInvariant))
            {
                Error(issues, "Name", "Peer 名称只能包含字母、数字和下划线，且不能以数字开头。");
            }
            else if (context.ExistingNames.Contains(name))
            {
                Error(issues, "Name", $"Peer 名称 '{name}' 已在当前节点使用。");
            }

            var template = peer.Template?.Trim() ?? string.Empty;
            if (template.Length > 0 && !context.TemplateNames.Contains(template))
            {
                Error(issues, "Template", $"模板 '{template}' 不存在或不可用于当前节点。");
            }

            var remoteAddress = peer.RemoteAddress?.Trim() ?? string.Empty;
            if (remoteAddress.Length == 0)
            {
                Error(issues, "RemoteAddress", "远端地址不能为空。");
            }
            else if (!TryParseAddress(remoteAddress, out var remoteIp))
            {
                Error(issues, "RemoteAddress", $"无法解析远端地址 '{remoteAddress}'。");
            }
            else if (context.ExistingRemoteAddresses.Contains(NormalizeAddress(remoteAddress)))
            {
                Warning(issues, "RemoteAddress", $"远端地址 '{remoteAddress}' 已有其他 Peer 使用。");
            }

            ValidateAs(issues, "RemoteAs", peer.RemoteAs, required: true, "远端 AS");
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
            else if (sourceAddress.Length > 0)
            {
                Error(issues, "SourceAddress", $"无法解析源地址 '{sourceAddress}'。");
            }

            if (peer.MultihopHops is int hops && (hops < 1 || hops > 255))
            {
                Error(issues, "Multihop", "多跳跳数必须在 1..255 之间。");
            }

            ValidateTimer(issues, "HoldTime", peer.HoldTime, "Hold time");
            ValidateTimer(issues, "KeepaliveTime", peer.KeepaliveTime, "Keepalive time");
            if (peer.HoldTime is int hold && peer.KeepaliveTime is int keepalive && keepalive > hold)
            {
                Warning(issues, "KeepaliveTime", "Keepalive 时间大于 Hold time，BIRD 可能无法建立稳定会话。");
            }

            if (template.Length == 0 && !peer.Ipv4.Enabled && !peer.Ipv6.Enabled)
            {
                Error(issues, "Channels", "没有模板时至少需要启用 IPv4 或 IPv6 通道。");
            }

            if (name.Length > 0)
            {
                try
                {
                    var generated = BirdPeerConfigWriter.Write(peer);
                    foreach (var diagnostic in BirdConfigSyntaxChecker.Analyze(generated).Diagnostics)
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
            var resolved = new BirdPeerDefinition
            {
                Name = peer.Name,
                Template = peer.Template,
                RemoteAddress = ResolveText(peer.RemoteAddress, "RemoteAddress", context, issues),
                RemoteAs = ResolveText(peer.RemoteAs, "RemoteAs", context, issues),
                LocalAs = ResolveText(peer.LocalAs, "LocalAs", context, issues),
                SourceAddress = ResolveText(peer.SourceAddress, "SourceAddress", context, issues),
                Description = ResolveText(peer.Description, "Description", context, issues),
                Passive = peer.Passive,
                Multihop = peer.Multihop,
                MultihopHops = peer.MultihopHops,
                Bfd = peer.Bfd,
                HoldTime = peer.HoldTime,
                KeepaliveTime = peer.KeepaliveTime,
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
            return peer.RemoteAddress is null ||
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
        /// Attempts to parse address.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="address">The address.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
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
                candidate = candidate[..scope];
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

            if (Regex.IsMatch(candidate, IdentifierPattern, RegexOptions.CultureInvariant))
            {
                return;
            }

            if (!uint.TryParse(candidate, NumberStyles.None, CultureInfo.InvariantCulture, out var asn) ||
                asn == 0)
            {
                Error(issues, field, label + "必须是 1..4294967295 的数字或合法标识符。");
            }
        }

        /// <summary>
        /// Validates the timer.
        /// </summary>
        /// <param name="issues">The issues.</param>
        /// <param name="field">The field.</param>
        /// <param name="value">The value.</param>
        /// <param name="label">The label.</param>
        private static void ValidateTimer(
            List<BirdPeerValidationIssue> issues,
            string field,
            int? value,
            string label)
        {
            if (value is < 0 or > 65535)
            {
                Error(issues, field, label + "必须在 0..65535 之间。");
            }
        }

        /// <summary>
        /// Normalizes the address.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string NormalizeAddress(string value)
        {
            return TryParseAddress(value, out var address)
                ? address!.ToString()
                : value.Trim();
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
}
