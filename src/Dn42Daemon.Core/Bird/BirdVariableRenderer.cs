using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Bird variable issue.
    /// </summary>
    public sealed class BirdVariableIssue
    {
        /// <summary>
        /// Gets or initializes the name.
        /// </summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the message.
        /// </summary>
        public string Message { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the line.
        /// </summary>
        public int Line { get; init; }

        /// <summary>
        /// Gets or initializes the column.
        /// </summary>
        public int Column { get; init; }
    }

    /// <summary>
    /// Represents the Bird variable render result.
    /// </summary>
    public sealed class BirdVariableRenderResult
    {
        /// <summary>
        /// Gets or initializes the success.
        /// </summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets or initializes the text.
        /// </summary>
        public string Text { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the issues.
        /// </summary>
        public IReadOnlyList<BirdVariableIssue> Issues { get; init; } = [];
    }

    /// <summary>
    /// Resolves <c>{{NAME}}</c> placeholders in Bird configuration fragments. Rendering is a
    /// single non-recursive pass over the input; substituted values are never scanned again.
    /// </summary>
    public static class BirdVariableRenderer
    {
        /// <summary>
        /// Gets the syntax example.
        /// </summary>
        public const string SyntaxExample = "{{NODE_ID}}";

        /// <summary>Maximum length of a variable name, matching the placeholder grammar.</summary>
        public const int MaxNameLength = 64;

        /// <summary>Maximum length of a substituted value.</summary>
        public const int MaxValueLength = 512;

        /// <summary>
        /// Identity-derived variable names. Values are generated from the node identity and
        /// cannot be edited directly, although a node variable with the same name overrides
        /// the built-in value.
        /// </summary>
        public static IReadOnlyList<string> BuiltInVariableNames { get; } =
        [
            "NODE_ID",
            "NODE_NAME",
            "INTAS",
            "OWNIP",
            "OWNIPv6",
            "INET_OWNIP",
            "INET_OWNIPv6",
            "IS_INET_MEMBER",
            "ROUTER_ID",
            "NODE_REGION",
            "NODE_COUNTRY",
            "NODE_MIN_BANDWIDTH",
            "ROUTE_ORIGIN_LARGE_COMM",
            "ROUTE_REGION_LARGE_COMM",
            "NODE_OWN_IP_LARGE_COMM"
        ];

        /// <summary>
        /// Gets the s forbidden value characters.
        /// </summary>
        private static readonly char[] s_forbiddenValueCharacters = ['"', '\\', ';', '{', '}', '#'];

        /// <summary>
        /// Builds the values.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static IReadOnlyDictionary<string, string> BuildValues(NodeConfiguration node)
        {
            ArgumentNullException.ThrowIfNull(node);
            return BuildValuesCore(node, issues: null);
        }

        /// <summary>
        /// Renders the bird variable renderer.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="node">The node.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static BirdVariableRenderResult Render(string text, NodeConfiguration node)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(node);

            var issues = new List<BirdVariableIssue>();
            var values = BuildValuesCore(node, issues);
            return RenderCore(text, values, issues);
        }

        /// <summary>
        /// Renders the bird variable renderer.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="variables">The variables.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static BirdVariableRenderResult Render(string text, IReadOnlyDictionary<string, string> variables)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(variables);

            var issues = new List<BirdVariableIssue>();
            var values = ValidateValues(variables, issues);
            return RenderCore(text, values, issues);
        }

        /// <summary>
        /// Determines whether variable is included.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static bool ContainsVariable(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            return text.Contains("{{", StringComparison.Ordinal);
        }

        /// <summary>
        /// Replaces every balanced placeholder with a valid Bird identifier of exactly the same
        /// length so syntax diagnostics keep their original line/column positions.
        /// </summary>
        public static string MaskForSyntaxCheck(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            if (!ContainsVariable(text))
            {
                return text;
            }

            var builder = new StringBuilder(text.Length);
            var index = 0;
            while (index < text.Length)
            {
                if (text[index] == '{' &&
                    index + 1 < text.Length &&
                    text[index + 1] == '{' &&
                    TryReadPlaceholder(text, index, out var end, out _))
                {
                    builder.Append('V');
                    builder.Append('_', end - index - 1);
                    index = end;
                    continue;
                }

                builder.Append(text[index]);
                index++;
            }

            return builder.ToString();
        }

        /// <summary>
        /// Reads a balanced <c>{{NAME}}</c> placeholder starting at <paramref name="start"/>.
        /// Placeholders must stay on a single line.
        /// </summary>
        internal static bool TryReadPlaceholder(string text, int start, out int end, out string inner)
        {
            end = start;
            inner = string.Empty;
            if (start + 1 >= text.Length || text[start] != '{' || text[start + 1] != '{')
            {
                return false;
            }

            for (var index = start + 2; index < text.Length; index++)
            {
                var character = text[index];
                if (character is '\r' or '\n')
                {
                    return false;
                }

                if (character != '}')
                {
                    continue;
                }

                if (index + 1 < text.Length && text[index + 1] == '}')
                {
                    end = index + 2;
                    inner = text[(start + 2)..index];
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Determines whether valid name.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        internal static bool IsValidName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
            {
                return false;
            }

            if (!char.IsAsciiLetter(name[0]) && name[0] != '_')
            {
                return false;
            }

            for (var index = 1; index < name.Length; index++)
            {
                var character = name[index];
                if (!char.IsAsciiLetterOrDigit(character) && character != '_')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Builds the values core.
        /// </summary>
        /// <param name="node">The node.</param>
        /// <param name="issues">The issues.</param>
        /// <returns>The result of the operation.</returns>
        private static Dictionary<string, string> BuildValuesCore(
            NodeConfiguration node,
            List<BirdVariableIssue>? issues)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            var identity = node.Identity ?? new NodeIdentity();
            var inet = identity.Inet ?? new InetIdentity();

            AddBuiltIn(values, "NODE_ID", identity.NodeId != 0 ? FormatInt(identity.NodeId) : string.Empty, issues);
            AddBuiltIn(values, "NODE_NAME", node.Name ?? string.Empty, issues);
            AddBuiltIn(values, "INTAS", identity.InternalAsn != 0 ? FormatUInt(identity.InternalAsn) : string.Empty, issues);
            AddBuiltIn(values, "OWNIP", identity.OwnIpv4, issues);
            AddBuiltIn(values, "OWNIPv6", identity.OwnIpv6, issues);
            AddBuiltIn(values, "INET_OWNIP", inet.OwnIpv4, issues);
            AddBuiltIn(values, "INET_OWNIPv6", inet.OwnIpv6, issues);
            AddBuiltIn(values, "IS_INET_MEMBER", inet.Member ? "true" : "false", issues);
            AddBuiltIn(values, "ROUTER_ID", identity.RouterId, issues);
            AddBuiltIn(values, "NODE_REGION", identity.Region != 0 ? FormatInt(identity.Region) : string.Empty, issues);
            AddBuiltIn(values, "NODE_COUNTRY", identity.Country != 0 ? FormatInt(identity.Country) : string.Empty, issues);
            AddBuiltIn(
                values,
                "NODE_MIN_BANDWIDTH",
                identity.MinBandwidth != 0 ? FormatInt(identity.MinBandwidth) : string.Empty,
                issues);

            // Match IdConfWriter: the default route-origin community references NODE_ID, so it
            // is only usable once the identity actually has a node id.
            if (identity.NodeId != 0 ||
                !(identity.RouteOriginLargeCommunity?.Contains("NODE_ID", StringComparison.Ordinal) ?? false))
            {
                AddBuiltIn(values, "ROUTE_ORIGIN_LARGE_COMM", identity.RouteOriginLargeCommunity, issues);
            }

            AddBuiltIn(values, "ROUTE_REGION_LARGE_COMM", identity.RouteRegionLargeCommunity, issues);
            AddBuiltIn(values, "NODE_OWN_IP_LARGE_COMM", identity.NodeOwnIpLargeCommunity, issues);

            // Node variables override built-ins, but only when both the name and the value are valid.
            if (node.Variables is { Count: > 0 } variables)
            {
                foreach (var pair in variables)
                {
                    var name = pair.Key ?? string.Empty;
                    if (!IsValidName(name))
                    {
                        issues?.Add(new BirdVariableIssue
                        {
                            Name = name,
                            Message = $"变量名 '{name}' 无效；变量名必须以字母或下划线开头，仅包含字母、数字和下划线，且不超过 {MaxNameLength} 个字符。"
                        });
                        continue;
                    }

                    if (DescribeValueProblem(name, pair.Value) is { } problem)
                    {
                        issues?.Add(new BirdVariableIssue { Name = name, Message = problem });
                        continue;
                    }

                    values[name] = pair.Value;
                }
            }

            return values;
        }

        /// <summary>
        /// Validates the values.
        /// </summary>
        /// <param name="variables">The variables.</param>
        /// <param name="issues">The issues.</param>
        /// <returns>The result of the operation.</returns>
        private static Dictionary<string, string> ValidateValues(
            IReadOnlyDictionary<string, string> variables,
            List<BirdVariableIssue> issues)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in variables)
            {
                var name = pair.Key ?? string.Empty;
                if (!IsValidName(name))
                {
                    issues.Add(new BirdVariableIssue
                    {
                        Name = name,
                        Message = $"变量名 '{name}' 无效；变量名必须以字母或下划线开头，仅包含字母、数字和下划线，且不超过 {MaxNameLength} 个字符。"
                    });
                    continue;
                }

                if (DescribeValueProblem(name, pair.Value) is { } problem)
                {
                    issues.Add(new BirdVariableIssue { Name = name, Message = problem });
                    continue;
                }

                values[name] = pair.Value;
            }

            return values;
        }

        /// <summary>
        /// Adds the built in.
        /// </summary>
        /// <param name="values">The values.</param>
        /// <param name="name">The name.</param>
        /// <param name="value">The value.</param>
        /// <param name="issues">The issues.</param>
        private static void AddBuiltIn(
            Dictionary<string, string> values,
            string name,
            string? value,
            List<BirdVariableIssue>? issues)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            if (DescribeValueProblem(name, value) is { } problem)
            {
                issues?.Add(new BirdVariableIssue { Name = name, Message = "内置" + problem });
                return;
            }

            values[name] = value;
        }

        /// <summary>
        /// Performs the describe value problem operation.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="value">The value.</param>
        /// <returns>The result of the operation.</returns>
        private static string? DescribeValueProblem(string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return $"变量 '{name}' 的值为空；请提供非空的值。";
            }

            if (value.Length > MaxValueLength)
            {
                return $"变量 '{name}' 的值超过 {MaxValueLength} 个字符。";
            }

            foreach (var character in value)
            {
                if (character is '\r' or '\n' or '\0')
                {
                    return $"变量 '{name}' 的值不能包含换行符或 NUL 字符。";
                }

                if (Array.IndexOf(s_forbiddenValueCharacters, character) >= 0)
                {
                    return $"变量 '{name}' 的值不能包含字符 '{character}'。";
                }
            }

            if (value.Contains("{{", StringComparison.Ordinal) ||
                value.Contains("}}", StringComparison.Ordinal))
            {
                return $"变量 '{name}' 的值不能包含占位符（不支持递归展开）。";
            }

            return null;
        }

        /// <summary>
        /// Renders the core.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="values">The values.</param>
        /// <param name="issues">The issues.</param>
        /// <returns>The result of the operation.</returns>
        private static BirdVariableRenderResult RenderCore(
            string text,
            Dictionary<string, string> values,
            List<BirdVariableIssue> issues)
        {
            if (!text.Contains("{{", StringComparison.Ordinal))
            {
                // Keep the original instance so callers can rely on a byte-for-byte no-op.
                return new BirdVariableRenderResult
                {
                    Success = issues.Count == 0,
                    Text = text,
                    Issues = issues
                };
            }

            var builder = new StringBuilder(text.Length + 32);
            var index = 0;
            var line = 1;
            var column = 1;
            while (index < text.Length)
            {
                if (text[index] == '{' && index + 1 < text.Length && text[index + 1] == '{')
                {
                    if (!TryReadPlaceholder(text, index, out var end, out var inner))
                    {
                        issues.Add(new BirdVariableIssue
                        {
                            Message = $"变量占位符以 '{{{{' 开始但缺少 '}}}}'；占位符必须写在同一行内，格式为 {SyntaxExample}。",
                            Line = line,
                            Column = column
                        });
                        var stop = index;
                        while (stop < text.Length && text[stop] is not ('\r' or '\n'))
                        {
                            stop++;
                        }

                        AppendRaw(builder, text, index, stop, ref line, ref column);
                        index = stop;
                        continue;
                    }

                    var name = inner.Trim(' ', '\t');
                    if (!IsValidName(name))
                    {
                        issues.Add(new BirdVariableIssue
                        {
                            Name = name,
                            Message = $"变量占位符中的名称 '{name}' 无效；变量名必须以字母或下划线开头，仅包含字母、数字和下划线，且不超过 {MaxNameLength} 个字符。",
                            Line = line,
                            Column = column
                        });
                        AppendRaw(builder, text, index, end, ref line, ref column);
                        index = end;
                        continue;
                    }

                    if (values.TryGetValue(name, out var value))
                    {
                        builder.Append(value);
                        column += end - index;
                        index = end;
                        continue;
                    }

                    issues.Add(new BirdVariableIssue
                    {
                        Name = name,
                        Message = $"变量 '{name}' 未定义；请在节点变量中定义它，或使用内置变量（格式 {SyntaxExample}）。",
                        Line = line,
                        Column = column
                    });
                    AppendRaw(builder, text, index, end, ref line, ref column);
                    index = end;
                    continue;
                }

                builder.Append(text[index]);
                Advance(text, index, ref line, ref column);
                index++;
            }

            return new BirdVariableRenderResult
            {
                Success = issues.Count == 0,
                Text = builder.ToString(),
                Issues = issues
            };
        }

        /// <summary>
        /// Appends the raw.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="text">The text.</param>
        /// <param name="start">The start.</param>
        /// <param name="end">The end.</param>
        /// <param name="line">The line.</param>
        /// <param name="column">The column.</param>
        private static void AppendRaw(
            StringBuilder builder,
            string text,
            int start,
            int end,
            ref int line,
            ref int column)
        {
            for (var index = start; index < end; index++)
            {
                builder.Append(text[index]);
                Advance(text, index, ref line, ref column);
            }
        }

        /// <summary>
        /// Performs the advance operation.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="index">The index.</param>
        /// <param name="line">The line.</param>
        /// <param name="column">The column.</param>
        private static void Advance(string text, int index, ref int line, ref int column)
        {
            var character = text[index];
            if (character == '\n')
            {
                line++;
                column = 1;
            }
            else if (character == '\r')
            {
                if (index + 1 >= text.Length || text[index + 1] != '\n')
                {
                    line++;
                    column = 1;
                }
            }
            else
            {
                column++;
            }
        }

        /// <summary>
        /// Formats the int.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string FormatInt(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Formats the uint.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string FormatUInt(uint value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
