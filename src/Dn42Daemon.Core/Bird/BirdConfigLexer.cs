using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird;

/// <summary>
/// A small, allocation-conscious lexer for Bird 2/3 configuration files.
/// It understands comments, strings, numbers, IPv4/IPv6 addresses, prefixes,
/// bare and single-quoted identifiers, the punctuation used by the filter language and <c>{{NAME}}</c>
/// variable placeholders (emitted as a single <see cref="BirdSyntaxTokenKind.Variable"/> token).
/// </summary>
public static partial class BirdConfigLexer
{
    /// <summary>
    /// Contains the shared multi-character operator strings.
    /// </summary>
    private static readonly string[] s_multiCharacterOperators =
    [
        "&&", "||", "==", "!=", "<=", ">=", "<<", ">>", "..", "->", "!~", "++"
    ];

    /// <summary>
    /// Performs the tokenize operation.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="diagnostics">The diagnostics.</param>
    /// <returns>The resulting collection.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public static List<BirdSyntaxToken> Tokenize(
        string text,
        ICollection<BirdSyntaxDiagnostic>? diagnostics = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        var tokens = new List<BirdSyntaxToken>(Math.Max(16, text.Length / 4));
        var index = 0;
        var line = 1;
        var column = 1;
        int start;
        int startLine;
        int startColumn;

        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            index++;
        }

        while (index < text.Length)
        {
            start = index;
            startLine = line;
            startColumn = column;
            var current = text[index];

            if (char.IsWhiteSpace(current))
            {
                while (index < text.Length && char.IsWhiteSpace(text[index]))
                {
                    Consume();
                }

                Add(BirdSyntaxTokenKind.Whitespace);
                continue;
            }

            if (current == '#')
            {
                while (index < text.Length && text[index] is not ('\r' or '\n'))
                {
                    Consume();
                }

                Add(BirdSyntaxTokenKind.Comment);
                continue;
            }

            if (current == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                Consume();
                Consume();
                var closed = false;
                while (index < text.Length)
                {
                    if (text[index] == '*' && index + 1 < text.Length && text[index + 1] == '/')
                    {
                        Consume();
                        Consume();
                        closed = true;
                        break;
                    }

                    Consume();
                }

                Add(BirdSyntaxTokenKind.Comment);
                if (!closed)
                {
                    diagnostics?.Add(new BirdSyntaxDiagnostic
                    {
                        Severity = BirdSyntaxSeverity.Error,
                        Message = "块注释未闭合。",
                        Line = startLine,
                        Column = startColumn,
                        Length = index - start,
                        Code = "BIRD007"
                    });
                }

                continue;
            }

            if (current == '"')
            {
                var closed = ReadString();
                Add(BirdSyntaxTokenKind.StringLiteral);
                if (!closed)
                {
                    diagnostics?.Add(new BirdSyntaxDiagnostic
                    {
                        Severity = BirdSyntaxSeverity.Error,
                        Message = "字符串未闭合，Bird 字符串必须在同一行内以双引号结束。",
                        Line = startLine,
                        Column = startColumn,
                        Length = Math.Max(1, index - start),
                        Code = "BIRD001"
                    });
                }

                continue;
            }

            if (current == '\'')
            {
                Consume();
                var valid = index < text.Length && text[index] != '\'';
                while (index < text.Length && text[index] is not ('\'' or '\r' or '\n'))
                {
                    var character = text[index];
                    valid &= char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or ':';
                    Consume();
                }

                var closed = index < text.Length && text[index] == '\'';
                if (closed)
                {
                    Consume();
                }

                Add(valid && closed ? BirdSyntaxTokenKind.Identifier : BirdSyntaxTokenKind.Unknown);
                if (!valid || !closed)
                {
                    diagnostics?.Add(new BirdSyntaxDiagnostic
                    {
                        Severity = BirdSyntaxSeverity.Error,
                        Message = closed ? "单引号标识符为空或包含无效字符。" : "单引号标识符未闭合。",
                        Line = startLine,
                        Column = startColumn,
                        Length = index - start,
                        Code = "BIRD006"
                    });
                }

                continue;
            }

            if (current == '{' && index + 1 < text.Length && text[index + 1] == '{')
            {
                if (BirdVariableRenderer.TryReadPlaceholder(text, index, out var placeholderEnd, out _))
                {
                    while (index < placeholderEnd)
                    {
                        Consume();
                    }

                    Add(BirdSyntaxTokenKind.Variable);
                    continue;
                }

                // Keep an unterminated placeholder in one token without swallowing the rest of
                // the line, so the missing '}}' is the only diagnostic it produces.
                var prefixEnd = index + 2;
                while (prefixEnd < text.Length && text[prefixEnd] is ' ' or '\t')
                {
                    prefixEnd++;
                }

                while (prefixEnd < text.Length &&
                       (char.IsAsciiLetterOrDigit(text[prefixEnd]) || text[prefixEnd] == '_'))
                {
                    prefixEnd++;
                }

                while (index < prefixEnd)
                {
                    Consume();
                }

                Add(BirdSyntaxTokenKind.Variable);
                diagnostics?.Add(new BirdSyntaxDiagnostic
                {
                    Severity = BirdSyntaxSeverity.Error,
                    Message = $"变量占位符以 '{{{{' 开始但缺少 '}}}}'；占位符必须写在同一行内，格式为 {BirdVariableRenderer.SyntaxExample}。",
                    Line = startLine,
                    Column = startColumn,
                    Length = Math.Max(1, index - start),
                    Code = "BIRD035"
                });
                continue;
            }

            if (char.IsDigit(current) || current == ':' || IsHexLetter(current) || current == 'h')
            {
                var hasNetwork = TryReadNetworkLiteral(text, index, out var networkEnd, out var networkKind);
                var literalLength = GetSpecialLiteralLength(text.AsSpan(index));
                if (literalLength > 0 && literalLength >= networkEnd - index)
                {
                    networkEnd = index + literalLength;
                    networkKind = BirdSyntaxTokenKind.Number;
                    hasNetwork = true;
                }

                if (hasNetwork)
                {
                    while (index < networkEnd)
                    {
                        Consume();
                    }

                    Add(networkKind);
                    continue;
                }
            }

            if (char.IsLetter(current) || current == '_')
            {
                while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
                {
                    Consume();
                }

                Add(BirdKeywordCatalog.ClassifyIdentifier(text.Substring(start, index - start)));
                continue;
            }

            if (char.IsDigit(current))
            {
                if (current == '0' &&
                    index + 1 < text.Length &&
                    text[index + 1] is 'x' or 'X')
                {
                    Consume();
                    Consume();
                    while (index < text.Length && (char.IsDigit(text[index]) || IsHexLetter(text[index])))
                    {
                        Consume();
                    }

                    Add(BirdSyntaxTokenKind.Number);
                    continue;
                }

                while (index < text.Length && char.IsDigit(text[index]))
                {
                    Consume();
                }

                Add(BirdSyntaxTokenKind.Number);
                continue;
            }

            var matchedOperator = false;
            foreach (var candidate in s_multiCharacterOperators)
            {
                if (index + candidate.Length <= text.Length &&
                    string.CompareOrdinal(text, index, candidate, 0, candidate.Length) == 0)
                {
                    for (var offset = 0; offset < candidate.Length; offset++)
                    {
                        Consume();
                    }

                    Add(BirdSyntaxTokenKind.Operator);
                    matchedOperator = true;
                    break;
                }
            }

            if (matchedOperator)
            {
                continue;
            }

            if (IsOperator(current))
            {
                Consume();
                Add(BirdSyntaxTokenKind.Operator);
                continue;
            }

            if (IsPunctuation(current))
            {
                Consume();
                Add(BirdSyntaxTokenKind.Punctuation);
                continue;
            }

            Consume();
            Add(BirdSyntaxTokenKind.Unknown);
            diagnostics?.Add(new BirdSyntaxDiagnostic
            {
                Severity = BirdSyntaxSeverity.Error,
                Message = $"无法识别的字符 '{current}'。",
                Line = startLine,
                Column = startColumn,
                Length = 1,
                Code = "BIRD002"
            });
        }

        return tokens;

        void Add(BirdSyntaxTokenKind kind)
        {
            tokens.Add(new BirdSyntaxToken
            {
                Kind = kind,
                Start = start,
                Length = index - start,
                Line = startLine,
                Column = startColumn,
                Text = text.Substring(start, index - start)
            });
        }

        void Consume()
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

            index++;
        }

        bool ReadString()
        {
            Consume(); // opening quote
            while (index < text.Length)
            {
                var character = text[index];
                if (character is '\r' or '\n')
                {
                    return false;
                }

                if (character == '\\')
                {
                    Consume();
                    if (index < text.Length && text[index] is not ('\r' or '\n'))
                    {
                        Consume();
                    }

                    continue;
                }

                Consume();
                if (character == '"')
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Attempts to parse network literal.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="address">The address.</param>
    /// <param name="prefixLength">The prefix length.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    public static bool TryParseNetworkLiteral(string text, out IPAddress? address, out int prefixLength)
    {
        address = null;
        prefixLength = -1;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        var slash = value.IndexOf('/', StringComparison.Ordinal);
        var addressPart = slash < 0 ? value : value[..slash];
        if (!IPAddress.TryParse(addressPart, out address))
        {
            return false;
        }

        if (slash < 0)
        {
            return true;
        }

        if (!int.TryParse(
                value.AsSpan(slash + 1),
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out prefixLength))
        {
            return false;
        }

        var maxPrefix = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128;
        return prefixLength >= 0 && prefixLength <= maxPrefix;
    }

    /// <summary>
    /// Attempts to read network literal.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="start">The start.</param>
    /// <param name="end">The end.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool TryReadNetworkLiteral(string text, int start, out int end, out BirdSyntaxTokenKind kind)
    {
        end = start;
        kind = BirdSyntaxTokenKind.Unknown;

        if (start >= text.Length)
        {
            return false;
        }

        if (text[start] == ':' && (start + 1 >= text.Length || text[start + 1] != ':'))
        {
            return false;
        }

        var index = start;
        var colonCount = 0;
        var hasDot = false;
        var hasSlash = false;
        while (index < text.Length)
        {
            var character = text[index];
            if (char.IsDigit(character) || IsHexLetter(character))
            {
                index++;
                continue;
            }

            if (character == ':')
            {
                colonCount++;
                index++;
                continue;
            }

            if (character == '.')
            {
                if (index + 1 >= text.Length || !char.IsAsciiDigit(text[index + 1]))
                {
                    break;
                }

                hasDot = true;
                index++;
                continue;
            }

            if (character == '/')
            {
                hasSlash = true;
                index++;
                while (index < text.Length && char.IsDigit(text[index]))
                {
                    index++;
                }

                break;
            }

            break;
        }

        if (index <= start || !(colonCount >= 2 || hasDot))
        {
            return false;
        }

        // A colon-only fragment such as "::" is an IP candidate; a single dot in
        // a number is not valid Bird syntax anyway, so report it through the analyzer.
        end = index;
        kind = hasSlash
            ? BirdSyntaxTokenKind.Prefix
            : BirdSyntaxTokenKind.IpAddress;
        return true;
    }

    /// <summary>Finds route distinguishers, MAC addresses and BIRD byte string literals.</summary>
    /// <param name="text">The source starting at the potential literal.</param>
    /// <returns>The length of the longest matching literal.</returns>
    private static int GetSpecialLiteralLength(ReadOnlySpan<char> text)
    {
        var matches = SpecialLiteral().EnumerateMatches(text);
        return matches.MoveNext() ? matches.Current.Length : 0;
    }

    /// <summary>Matches non-IP network literals from the beginning of a source span.</summary>
    /// <returns>The compiled pattern.</returns>
    [GeneratedRegex(@"\A(?:hex:(?:[0-9A-Fa-f]{2})*(?::[0-9A-Fa-f]{2})*|(?:[0-9]+\.){3}[0-9]+:[0-9]+|[02]:[0-9]+:[0-9]+|(?:[0-9A-Fa-f]{2}:){9,}[0-9A-Fa-f]{2}|(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}|[0-9]+:[0-9]+|(?:[0-9A-Fa-f]{2}){10,})(?![a-zA-Z_0-9:])", RegexOptions.CultureInvariant)]
    private static partial Regex SpecialLiteral();

    /// <summary>
    /// Determines whether hex letter.
    /// </summary>
    /// <param name="character">The character.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool IsHexLetter(char character)
    {
        return character is >= 'a' and <= 'f' or >= 'A' and <= 'F';
    }

    /// <summary>
    /// Determines whether operator.
    /// </summary>
    /// <param name="character">The character.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool IsOperator(char character)
    {
        return character is '=' or '<' or '>' or '~' or '!' or '+' or '-' or '*' or '/' or '%' or '&' or '|' or '^';
    }

    /// <summary>
    /// Determines whether punctuation.
    /// </summary>
    /// <param name="character">The character.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool IsPunctuation(char character)
    {
        return character is '{' or '}' or '(' or ')' or '[' or ']' or ';' or ',' or '.' or ':';
    }
}
