namespace Dn42Daemon.Core.Bird;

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
public static class BirdConfigTextParser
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

        var tokens = BirdConfigLexer.Tokenize(text).Where(static token => !token.IsTrivia).ToList();
        var segments = new List<TopLevelSegment>();
        var pending = 0;
        var depth = 0;
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (depth == 0 && (index == 0 || tokens[index - 1].Text is ";" or "}"))
            {
                if (ReadInclude(text, tokens, index) is { } include)
                {
                    FlushBefore(token.Start);
                    segments.Add(new TopLevelSegment
                    {
                        Kind = TopLevelSegmentKind.Include,
                        Content = text[pending..include.End],
                        IncludePath = include.Path
                    });
                    pending = include.End;
                    index += 2;
                    continue;
                }

                if (token.Text is "protocol" or "template" && FindBlockEnd(tokens, index) is int end)
                {
                    FlushBefore(token.Start);
                    AddText(tokens[end].End);
                    index = end;
                    continue;
                }
            }

            depth += token.Text switch { "{" or "(" or "[" => 1, "}" or ")" or "]" => -1, _ => 0 };
        }

        AddText(text.Length);
        return segments;

        void FlushBefore(int end)
        {
            if (!string.IsNullOrWhiteSpace(text[pending..end]))
            {
                AddText(end);
            }
        }

        void AddText(int end)
        {
            var content = text[pending..end];
            if (!string.IsNullOrWhiteSpace(content))
            {
                segments.Add(new TopLevelSegment { Kind = TopLevelSegmentKind.Text, Content = content });
            }

            pending = end;
        }
    }

    /// <summary>Reads an include at the beginning of a line.</summary>
    /// <param name="line">The configuration line.</param>
    /// <param name="includePath">The included file if the line is an include.</param>
    /// <returns>Whether the line starts with a BIRD include.</returns>
    public static bool TryParseInclude(string line, out string includePath)
    {
        var tokens = BirdConfigLexer.Tokenize(line).Where(static token => !token.IsTrivia).ToList();
        includePath = ReadInclude(line, tokens, 0)?.Path ?? string.Empty;
        return includePath.Length > 0;
    }

    /// <summary>Replaces the first real include directive while preserving surrounding syntax.</summary>
    /// <param name="content">The text containing the include.</param>
    /// <param name="replacement">The text to insert at the include location.</param>
    /// <returns>The updated configuration text.</returns>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    public static string ReplaceFirstInclude(string content, string replacement)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(replacement);
        return FindInclude(content) is { } include
            ? string.Concat(content.AsSpan(0, include.Start), replacement, content.AsSpan(include.End))
            : content;
    }

    /// <summary>Finds the first include directive outside comments and strings.</summary>
    /// <param name="content">The fragment to search.</param>
    /// <returns>The path or null if it has no include.</returns>
    /// <exception cref="ArgumentNullException">The content is null.</exception>
    public static string? FindFirstInclude(string content)
    {
        return FindInclude(content)?.Path;
    }

    /// <summary>Finds an include, including within a protocol or declaration fragment.</summary>
    /// <param name="text">The configuration fragment.</param>
    /// <returns>The include offsets and path if one exists.</returns>
    private static (int Start, int End, string Path)? FindInclude(string text)
    {
        var tokens = BirdConfigLexer.Tokenize(text).Where(static token => !token.IsTrivia).ToList();
        for (var index = 0; index < tokens.Count; index++)
        {
            if (ReadInclude(text, tokens, index) is { } include)
            {
                return include;
            }
        }

        return null;
    }

    /// <summary>Reads a literal BIRD include at the specified token index.</summary>
    /// <param name="text">The original configuration text.</param>
    /// <param name="tokens">The significant tokens.</param>
    /// <param name="index">The potential include keyword index.</param>
    /// <returns>The directive range and path, or null at another statement.</returns>
    private static (int Start, int End, string Path)? ReadInclude(string text, List<BirdSyntaxToken> tokens, int index)
    {
        if (index + 2 >= tokens.Count || tokens[index].Text != "include")
        {
            return null;
        }

        var keyword = tokens[index];
        var path = tokens[index + 1];
        var semicolon = tokens[index + 2];
        var startOfLine = keyword.Start - keyword.Column;
        if (path.Kind != BirdSyntaxTokenKind.StringLiteral || path.Text.Length <= 2 || !path.Text.EndsWith('"') ||
            semicolon.Text != ";" || keyword.Line != path.Line || keyword.Line != semicolon.Line ||
            !string.IsNullOrWhiteSpace(text[(startOfLine + 1)..keyword.Start]) ||
            !string.IsNullOrWhiteSpace(text[keyword.End..path.Start]) ||
            !string.IsNullOrWhiteSpace(text[path.End..semicolon.Start]))
        {
            return null;
        }

        return (keyword.Start, semicolon.End, path.Text[1..^1]);
    }

    /// <summary>Finds the closing brace of a top-level protocol or template.</summary>
    /// <param name="tokens">The significant source tokens.</param>
    /// <param name="start">The declaration token index.</param>
    /// <returns>The last token of the declaration, or null if incomplete.</returns>
    private static int? FindBlockEnd(List<BirdSyntaxToken> tokens, int start)
    {
        var depth = 0;
        for (var index = start + 1; index < tokens.Count; index++)
        {
            switch (tokens[index].Text)
            {
                case ";" when depth == 0:
                    return null;
                case "{":
                    depth++;
                    break;
                case "}" when depth > 0:
                    depth--;
                    if (depth == 0)
                    {
                        return index + 1 < tokens.Count && tokens[index + 1].Text == ";" ? index + 1 : index;
                    }

                    break;
            }
        }

        return null;
    }
}
