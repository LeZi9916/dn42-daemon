using System.Text;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Defines the top level segment kind values.
    /// </summary>
    public enum TopLevelSegmentKind
    {
        /// <summary>
        /// Represents the text value.
        /// </summary>
        Text,
        /// <summary>
        /// Represents the include value.
        /// </summary>
        Include
    }

    /// <summary>
    /// Represents the Top level segment.
    /// </summary>
    public sealed class TopLevelSegment
    {
        /// <summary>
        /// Gets or initializes the kind.
        /// </summary>
        public TopLevelSegmentKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the content.
        /// </summary>
        public string Content { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the include path.
        /// </summary>
        public string? IncludePath { get; init; }
    }

    /// <summary>
    /// Provides helper methods for bird config text parser.
    /// </summary>
    public static partial class BirdConfigTextParser
    {
        /// <summary>
        /// Parses the top level.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Attempts to parse include.
        /// </summary>
        /// <param name="line">The line.</param>
        /// <param name="includePath">The include path.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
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

        /// <summary>
        /// Replaces the first include.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="replacement">The replacement.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Finds the first include.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <returns>The result of the operation.</returns>
        public static string? FindFirstInclude(string content)
        {
            var match = IncludeRegex().Match(content);
            return match.Success ? match.Groups["path"].Value : null;
        }

        /// <summary>
        /// Determines whether top level block start.
        /// </summary>
        /// <param name="trimmed">The trimmed.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsTopLevelBlockStart(string trimmed)
        {
            return StartsWithKeyword(trimmed, "protocol") || StartsWithKeyword(trimmed, "template");
        }

        /// <summary>
        /// Starts the s with keyword.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="keyword">The keyword.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool StartsWithKeyword(string value, string keyword)
        {
            return value.StartsWith(keyword + " ", StringComparison.Ordinal) ||
                   value.StartsWith(keyword + "\t", StringComparison.Ordinal) ||
                   string.Equals(value, keyword, StringComparison.Ordinal);
        }

        /// <summary>
        /// Counts the brace delta.
        /// </summary>
        /// <param name="line">The line.</param>
        /// <returns>The resulting numeric value.</returns>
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

        /// <summary>
        /// Performs the include regex operation.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        [GeneratedRegex("^[ \\t]*include\\s+\"(?<path>[^\"]+)\"\\s*;", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
        private static partial Regex IncludeRegex();
    }
}
