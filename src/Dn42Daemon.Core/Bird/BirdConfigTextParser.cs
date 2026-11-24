using System.Text;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird
{
    public enum TopLevelSegmentKind
    {
        Text,
        Include
    }

    public sealed class TopLevelSegment
    {
        public TopLevelSegmentKind Kind { get; init; }

        public string Content { get; init; } = string.Empty;

        public string? IncludePath { get; init; }
    }

    public static partial class BirdConfigTextParser
    {
        public static List<TopLevelSegment> ParseTopLevel(string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            var segments = new List<TopLevelSegment>();
            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var pending = new StringBuilder();
            var index = 0;

            while (index < lines.Length)
            {
                var line = lines[index];
                var trimmed = line.TrimStart();

                if (TryParseInclude(trimmed, out var includePath))
                {
                    FlushPending();
                    segments.Add(new TopLevelSegment
                    {
                        Kind = TopLevelSegmentKind.Include,
                        Content = line,
                        IncludePath = includePath
                    });
                    index++;
                    continue;
                }

                if (IsTopLevelBlockStart(trimmed))
                {
                    FlushPending();
                    var block = new StringBuilder();
                    var depth = 0;
                    var hasOpeningBrace = false;
                    while (index < lines.Length)
                    {
                        var blockLine = lines[index];
                        block.Append(blockLine).Append('\n');
                        depth += CountBraceDelta(blockLine);
                        hasOpeningBrace |= blockLine.Contains('{', StringComparison.Ordinal);
                        index++;
                        if (hasOpeningBrace && depth <= 0)
                        {
                            break;
                        }
                    }

                    segments.Add(new TopLevelSegment
                    {
                        Kind = TopLevelSegmentKind.Text,
                        Content = block.ToString()
                    });
                    continue;
                }

                pending.Append(line).Append('\n');
                index++;
            }

            FlushPending();
            return segments;

            void FlushPending()
            {
                var content = pending.ToString();
                pending.Clear();
                if (!string.IsNullOrWhiteSpace(content))
                {
                    segments.Add(new TopLevelSegment
                    {
                        Kind = TopLevelSegmentKind.Text,
                        Content = content
                    });
                }
            }
        }

        public static bool TryParseInclude(string line, out string includePath)
        {
            includePath = string.Empty;
            var match = IncludeRegex().Match(line);
            if (!match.Success)
            {
                return false;
            }

            includePath = match.Groups["path"].Value;
            return true;
        }

        public static string ReplaceFirstInclude(string content, string replacement)
        {
            ArgumentNullException.ThrowIfNull(content);
            ArgumentNullException.ThrowIfNull(replacement);

            var match = IncludeRegex().Match(content);
            if (!match.Success)
            {
                return content;
            }

            return string.Concat(
                content.AsSpan(0, match.Index),
                replacement,
                content.AsSpan(match.Index + match.Length));
        }

        public static string? FindFirstInclude(string content)
        {
            var match = IncludeRegex().Match(content);
            return match.Success ? match.Groups["path"].Value : null;
        }

        private static bool IsTopLevelBlockStart(string trimmed)
        {
            return StartsWithKeyword(trimmed, "protocol") || StartsWithKeyword(trimmed, "template");
        }

        private static bool StartsWithKeyword(string value, string keyword)
        {
            return value.StartsWith(keyword + " ", StringComparison.Ordinal) ||
                   value.StartsWith(keyword + "\t", StringComparison.Ordinal) ||
                   string.Equals(value, keyword, StringComparison.Ordinal);
        }

        private static int CountBraceDelta(string line)
        {
            var delta = 0;
            var inString = false;
            var escaped = false;
            foreach (var c in line)
            {
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }

                    continue;
                }

                if (c == '#')
                {
                    break;
                }

                if (c == '"')
                {
                    inString = true;
                    continue;
                }

                if (c == '{')
                {
                    delta++;
                }
                else if (c == '}')
                {
                    delta--;
                }
            }

            return delta;
        }

        [GeneratedRegex("^[ \\t]*include\\s+\"(?<path>[^\"]+)\"\\s*;", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
        private static partial Regex IncludeRegex();
    }
}
