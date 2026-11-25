using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Lightweight Bird 2/3 syntax checker used by the desktop editor. It validates
    /// tokenization, bracket structure, declarations and network literals. Full
    /// semantic validation is still performed by <c>bird -p</c> on the daemon.
    /// </summary>
    public static class BirdConfigSyntaxChecker
    {
        /// <summary>
        /// Performs the analyze operation.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static BirdSyntaxResult Analyze(string text)
        {
            ArgumentNullException.ThrowIfNull(text);

            var diagnostics = new List<BirdSyntaxDiagnostic>();
            var tokens = BirdConfigLexer.Tokenize(text, diagnostics);
            var meaningful = tokens.Where(static token => !token.IsTrivia).ToList();
            var symbols = new List<BirdDeclaredSymbol>();
            var symbolTable = new Dictionary<string, BirdDeclaredSymbol>(StringComparer.Ordinal);

            var depthBefore = ComputeDepths(meaningful, diagnostics);
            CheckDeclarations(meaningful, depthBefore, diagnostics, symbols, symbolTable);
            CheckUnknownTopLevelStatements(meaningful, depthBefore, diagnostics, symbolTable);
            CheckNetworkLiterals(meaningful, diagnostics);
            CheckVariableTokens(tokens, diagnostics);
            CheckStatementSemicolons(meaningful, diagnostics);

            return new BirdSyntaxResult
            {
                Tokens = tokens,
                Diagnostics = diagnostics
                    .OrderBy(static diagnostic => diagnostic.Line)
                    .ThenBy(static diagnostic => diagnostic.Column)
                    .ThenBy(static diagnostic => diagnostic.Severity)
                    .ToList(),
                Symbols = symbols
            };
        }

        /// <summary>
        /// Computes the depths.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <returns>The result of the operation.</returns>
        private static int[] ComputeDepths(
            List<BirdSyntaxToken> tokens,
            List<BirdSyntaxDiagnostic> diagnostics)
        {
            var depths = new int[tokens.Count];
            var stack = new Stack<(string Opener, BirdSyntaxToken Token)>();
            for (var index = 0; index < tokens.Count; index++)
            {
                var token = tokens[index];
                if (IsCloser(token.Text))
                {
                    if (stack.Count == 0)
                    {
                        diagnostics.Add(Error(
                            token,
                            $"多余的 '{token.Text}'：没有与之匹配的开括号。",
                            "BIRD003"));
                    }
                    else if (!IsMatchingPair(stack.Peek().Opener, token.Text))
                    {
                        var opener = stack.Peek().Token;
                        diagnostics.Add(Error(
                            token,
                            $"不匹配的 '{token.Text}'：第 {opener.Line} 行的 '{opener.Text}' 希望匹配 " +
                            $"'{GetExpectedCloser(opener.Text)}'。",
                            "BIRD004"));
                        stack.Pop();
                    }
                    else
                    {
                        stack.Pop();
                    }
                }

                depths[index] = stack.Count;
                if (IsOpener(token.Text))
                {
                    stack.Push((token.Text, token));
                }
            }

            while (stack.Count > 0)
            {
                var opener = stack.Pop();
                diagnostics.Add(Error(
                    opener.Token,
                    $"缺少与 '{opener.Opener}' 匹配的 '{GetExpectedCloser(opener.Opener)}'。",
                    "BIRD005"));
            }

            return depths;
        }

        /// <summary>
        /// Checks the declarations.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="depths">The depths.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="symbols">The symbols.</param>
        /// <param name="symbolTable">The symbol table.</param>
        private static void CheckDeclarations(
            List<BirdSyntaxToken> tokens,
            int[] depths,
            List<BirdSyntaxDiagnostic> diagnostics,
            List<BirdDeclaredSymbol> symbols,
            Dictionary<string, BirdDeclaredSymbol> symbolTable)
        {
            for (var index = 0; index < tokens.Count; index++)
            {
                var token = tokens[index];
                if (!IsStatementBoundary(tokens, index))
                {
                    continue;
                }

                if (StatementHasUnterminatedVariable(tokens, index))
                {
                    // The lexer already reported the missing '}}'; do not cascade into
                    // "missing name"/"missing =" diagnostics for the same statement.
                    continue;
                }

                switch (token.Text)
                {
                    case "include":
                        CheckInclude(tokens, index, diagnostics);
                        break;
                    case "define":
                        CheckDefine(tokens, index, depths, diagnostics, symbols, symbolTable);
                        break;
                    case "protocol":
                    case "template":
                        CheckBlockDeclaration(tokens, index, token.Text, diagnostics, symbols, symbolTable, allowOptionForm: false);
                        break;
                    case "roa":
                    case "rpki":
                        CheckBlockDeclaration(tokens, index, token.Text, diagnostics, symbols, symbolTable, allowOptionForm: true);
                        break;
                    case "filter":
                        CheckFilter(tokens, index, diagnostics, symbols, symbolTable);
                        break;
                    case "function":
                        CheckFunction(tokens, index, diagnostics, symbols, symbolTable);
                        break;
                    case "table":
                        CheckTable(tokens, index, diagnostics, symbols, symbolTable);
                        break;
                }
            }
        }

        /// <summary>
        /// Checks the include.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        private static void CheckInclude(
            List<BirdSyntaxToken> tokens,
            int index,
            List<BirdSyntaxDiagnostic> diagnostics)
        {
            var keyword = tokens[index];
            var next = index + 1;
            if (next >= tokens.Count || tokens[next].Kind != BirdSyntaxTokenKind.StringLiteral)
            {
                diagnostics.Add(Error(
                    keyword,
                    "include 语句需要一个双引号字符串作为文件路径。",
                    "BIRD010"));
                return;
            }

            if (next + 1 >= tokens.Count || tokens[next + 1].Text != ";")
            {
                diagnostics.Add(Error(
                    tokens[next],
                    "include 语句缺少结尾分号 ';'。",
                    "BIRD011"));
            }
        }

        /// <summary>
        /// Checks the define.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="depths">The depths.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="symbols">The symbols.</param>
        /// <param name="symbolTable">The symbol table.</param>
        private static void CheckDefine(
            List<BirdSyntaxToken> tokens,
            int index,
            int[] depths,
            List<BirdSyntaxDiagnostic> diagnostics,
            List<BirdDeclaredSymbol> symbols,
            Dictionary<string, BirdDeclaredSymbol> symbolTable)
        {
            var keyword = tokens[index];
            if (!TryGetNameToken(tokens, index + 1, out var nameToken))
            {
                diagnostics.Add(Error(
                    keyword,
                    "define 语句缺少常量名称。",
                    "BIRD012"));
                return;
            }

            var equals = FindBeforeStatementEnd(tokens, index + 2, depths[index], "=");
            if (equals < 0)
            {
                diagnostics.Add(Error(
                    nameToken,
                    "define 语句缺少 '='。",
                    "BIRD013"));
                return;
            }

            var semicolon = FindBeforeStatementEnd(tokens, equals + 1, depths[index], ";");
            if (semicolon < 0)
            {
                diagnostics.Add(Error(
                    nameToken,
                    "define 语句缺少结尾分号 ';'。",
                    "BIRD014"));
                return;
            }

            if (semicolon == equals + 1)
            {
                diagnostics.Add(Error(
                    nameToken,
                    "define 语句缺少值。",
                    "BIRD023"));
                return;
            }

            AddSymbol(symbols, symbolTable, nameToken, BirdSymbolKind.Define, diagnostics, warnOnDuplicate: true);
        }

        /// <summary>
        /// Checks the block declaration.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="keywordText">The keyword text.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="symbols">The symbols.</param>
        /// <param name="symbolTable">The symbol table.</param>
        /// <param name="allowOptionForm">The allow option form.</param>
        private static void CheckBlockDeclaration(
            List<BirdSyntaxToken> tokens,
            int index,
            string keywordText,
            List<BirdSyntaxDiagnostic> diagnostics,
            List<BirdDeclaredSymbol> symbols,
            Dictionary<string, BirdDeclaredSymbol> symbolTable,
            bool allowOptionForm)
        {
            var keyword = tokens[index];
            var braceIndex = FindBeforeStatementEnd(tokens, index + 1, 0, "{");
            if (braceIndex < 0)
            {
                if (allowOptionForm)
                {
                    // "rpki reload;" and similar channel options are not declarations.
                    return;
                }

                diagnostics.Add(Error(
                    keyword,
                    $"{keywordText} 声明缺少 '{{' 块起始符。",
                    "BIRD015"));
                return;
            }

            if (braceIndex == index + 1)
            {
                diagnostics.Add(Error(
                    keyword,
                    $"{keywordText} 声明缺少名称。",
                    "BIRD016"));
                return;
            }

            if (braceIndex == index + 2 && RequiresExplicitName(keywordText, tokens[index + 1].Text))
            {
                diagnostics.Add(Error(
                    tokens[index + 1],
                    $"{keywordText} {tokens[index + 1].Text} 声明缺少名称。",
                    "BIRD024"));
                return;
            }

            var nameToken = FindLastDescriptionToken(tokens, index + 1, braceIndex);
            if (nameToken is not null)
            {
                var kind = keywordText switch
                {
                    "protocol" => BirdSymbolKind.Protocol,
                    "template" => BirdSymbolKind.Template,
                    "roa" => BirdSymbolKind.Roa,
                    "rpki" => BirdSymbolKind.Rpki,
                    _ => BirdSymbolKind.Protocol
                };
                AddSymbol(symbols, symbolTable, nameToken, kind, diagnostics, warnOnDuplicate: true);
            }
        }

        /// <summary>
        /// Requires the s explicit name.
        /// </summary>
        /// <param name="keywordText">The keyword text.</param>
        /// <param name="typeText">The type text.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool RequiresExplicitName(string keywordText, string typeText)
        {
            if (keywordText == "template")
            {
                return true;
            }

            return keywordText == "protocol" &&
                typeText is "bgp" or "kernel" or "pipe" or "rpki" or "ospf" or "rip" or "babel" or "radv" or "mrt" or "bfd";
        }

        /// <summary>
        /// Checks the filter.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="symbols">The symbols.</param>
        /// <param name="symbolTable">The symbol table.</param>
        private static void CheckFilter(
            List<BirdSyntaxToken> tokens,
            int index,
            List<BirdSyntaxDiagnostic> diagnostics,
            List<BirdDeclaredSymbol> symbols,
            Dictionary<string, BirdDeclaredSymbol> symbolTable)
        {
            var keyword = tokens[index];
            if (index + 1 >= tokens.Count)
            {
                diagnostics.Add(Error(keyword, "filter 声明缺少名称。", "BIRD017"));
                return;
            }

            if (tokens[index + 1].Text == "{")
            {
                // Inline filter literal such as "import filter { ... }".
                return;
            }

            if (!TryGetNameToken(tokens, index + 1, out var nameToken))
            {
                diagnostics.Add(Error(keyword, "filter 声明缺少名称。", "BIRD017"));
                return;
            }

            if (FindBlockStart(tokens, index + 2) < 0)
            {
                diagnostics.Add(Error(nameToken, "filter 声明缺少 '{' 块起始符。", "BIRD018"));
                return;
            }

            AddSymbol(symbols, symbolTable, nameToken, BirdSymbolKind.Filter, diagnostics, warnOnDuplicate: true);
        }

        /// <summary>
        /// Checks the function.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="symbols">The symbols.</param>
        /// <param name="symbolTable">The symbol table.</param>
        private static void CheckFunction(
            List<BirdSyntaxToken> tokens,
            int index,
            List<BirdSyntaxDiagnostic> diagnostics,
            List<BirdDeclaredSymbol> symbols,
            Dictionary<string, BirdDeclaredSymbol> symbolTable)
        {
            var keyword = tokens[index];
            var nameIndex = index + 1;
            if (nameIndex < tokens.Count && tokens[nameIndex].Kind == BirdSyntaxTokenKind.Type)
            {
                nameIndex++;
            }

            if (!TryGetNameToken(tokens, nameIndex, out var nameToken))
            {
                diagnostics.Add(Error(keyword, "function 声明缺少函数名。", "BIRD019"));
                return;
            }

            if (FindBlockStart(tokens, nameIndex + 1) < 0)
            {
                diagnostics.Add(Error(nameToken, "function 声明缺少 '{' 块起始符。", "BIRD020"));
                return;
            }

            AddSymbol(symbols, symbolTable, nameToken, BirdSymbolKind.Function, diagnostics, warnOnDuplicate: true);
        }

        /// <summary>
        /// Checks the table.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="symbols">The symbols.</param>
        /// <param name="symbolTable">The symbol table.</param>
        private static void CheckTable(
            List<BirdSyntaxToken> tokens,
            int index,
            List<BirdSyntaxDiagnostic> diagnostics,
            List<BirdDeclaredSymbol> symbols,
            Dictionary<string, BirdDeclaredSymbol> symbolTable)
        {
            var keyword = tokens[index];
            if (!TryGetNameToken(tokens, index + 1, out var nameToken))
            {
                diagnostics.Add(Error(keyword, "table 声明缺少名称。", "BIRD021"));
                return;
            }

            if (index + 2 >= tokens.Count || tokens[index + 2].Text != ";")
            {
                diagnostics.Add(Error(nameToken, "table 声明缺少结尾分号 ';'。", "BIRD022"));
                return;
            }

            AddSymbol(symbols, symbolTable, nameToken, BirdSymbolKind.Table, diagnostics, warnOnDuplicate: false);
        }

        /// <summary>
        /// Checks the unknown top level statements.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="depths">The depths.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="symbolTable">The symbol table.</param>
        private static void CheckUnknownTopLevelStatements(
            List<BirdSyntaxToken> tokens,
            int[] depths,
            List<BirdSyntaxDiagnostic> diagnostics,
            Dictionary<string, BirdDeclaredSymbol> symbolTable)
        {
            for (var index = 0; index < tokens.Count; index++)
            {
                var token = tokens[index];
                if (depths[index] != 0 || !IsStatementBoundary(tokens, index))
                {
                    continue;
                }

                if (token.Kind != BirdSyntaxTokenKind.Identifier ||
                    BirdKeywordCatalog.TopLevelKeywords.Contains(token.Text) ||
                    symbolTable.ContainsKey(token.Text))
                {
                    continue;
                }

                if (index + 1 < tokens.Count &&
                    tokens[index + 1].Text is "(" or "." or "=" or ";" or "," or "[")
                {
                    // Looks like a statement or expression fragment, not a misplaced
                    // top-level declaration keyword.
                    continue;
                }

                diagnostics.Add(new BirdSyntaxDiagnostic
                {
                    Severity = BirdSyntaxSeverity.Warning,
                    Message = $"未知的顶层语句关键字 '{token.Text}'。编辑器本地检查只识别常见的 Bird 2/3 顶层语句。",
                    Line = token.Line,
                    Column = token.Column,
                    Length = token.Length,
                    Code = "BIRD030"
                });
            }
        }

        /// <summary>
        /// Checks the network literals.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        private static void CheckNetworkLiterals(
            List<BirdSyntaxToken> tokens,
            List<BirdSyntaxDiagnostic> diagnostics)
        {
            foreach (var token in tokens)
            {
                if (token.Kind == BirdSyntaxTokenKind.Prefix)
                {
                    if (!BirdConfigLexer.TryParseNetworkLiteral(token.Text, out _, out _))
                    {
                        diagnostics.Add(Error(
                            token,
                            $"无效的 IP 前缀 '{token.Text}'。",
                            "BIRD031"));
                    }

                    continue;
                }

                if (token.Kind == BirdSyntaxTokenKind.IpAddress &&
                    !IPAddress.TryParse(token.Text, out _))
                {
                    diagnostics.Add(Error(
                        token,
                        $"无效的 IP 地址 '{token.Text}'。",
                        "BIRD032"));
                }
            }
        }

        /// <summary>
        /// Checks the variable tokens.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        private static void CheckVariableTokens(
            List<BirdSyntaxToken> tokens,
            List<BirdSyntaxDiagnostic> diagnostics)
        {
            foreach (var token in tokens)
            {
                if (token.Kind != BirdSyntaxTokenKind.Variable)
                {
                    continue;
                }

                var text = token.Text;
                if (text.Length < 4 ||
                    !text.StartsWith("{{", StringComparison.Ordinal) ||
                    !text.EndsWith("}}", StringComparison.Ordinal))
                {
                    // An unterminated placeholder was already reported by the lexer.
                    continue;
                }

                var name = text[2..^2].Trim(' ', '\t');
                if (BirdVariableRenderer.IsValidName(name))
                {
                    continue;
                }

                diagnostics.Add(new BirdSyntaxDiagnostic
                {
                    Severity = BirdSyntaxSeverity.Error,
                    Message = $"变量占位符中的名称 '{name}' 无效；变量名必须以字母或下划线开头，仅包含字母、数字和下划线，且不超过 64 个字符。",
                    Line = token.Line,
                    Column = token.Column,
                    Length = token.Length,
                    Code = "BIRD036"
                });
            }
        }

        /// <summary>
        /// Checks the statement semicolons.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        private static void CheckStatementSemicolons(
            List<BirdSyntaxToken> tokens,
            List<BirdSyntaxDiagnostic> diagnostics)
        {
            var lines = tokens
                .GroupBy(static token => token.Line)
                .OrderBy(static group => group.Key)
                .Select(static group => (Line: group.Key, Tokens: group.OrderBy(static token => token.Column).ToList()))
                .ToList();
            if (lines.Count == 0)
            {
                return;
            }

            for (var index = 0; index < lines.Count; index++)
            {
                var (_, lineTokens) = lines[index];
                if (lineTokens.Count == 0)
                {
                    continue;
                }

                var first = lineTokens[0];
                var last = lineTokens[^1];
                if (lineTokens.Any(static token => IsUnterminatedVariable(token)) ||
                    IsSemicolonExemptFirstToken(first.Text) ||
                    IsSemicolonExemptLastToken(last))
                {
                    continue;
                }

                var nextFirst = index + 1 < lines.Count ? lines[index + 1].Tokens[0].Text : null;
                if (nextFirst is ";" or ")" or "]" or "," or "then" or "else" or "{" or "." ||
                    IsOperatorToken(nextFirst))
                {
                    continue;
                }

                diagnostics.Add(Error(
                    last,
                    "语句可能缺少结尾分号 ';'。",
                    "BIRD034"));
            }
        }

        /// <summary>
        /// Determines whether unterminated variable.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsUnterminatedVariable(BirdSyntaxToken token)
        {
            if (token.Kind != BirdSyntaxTokenKind.Variable)
            {
                return false;
            }

            return token.Text.Length < 4 ||
                !token.Text.StartsWith("{{", StringComparison.Ordinal) ||
                !token.Text.EndsWith("}}", StringComparison.Ordinal);
        }

        /// <summary>
        /// Performs the statement has unterminated variable operation.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool StatementHasUnterminatedVariable(List<BirdSyntaxToken> tokens, int index)
        {
            var line = tokens[index].Line;
            for (var current = index; current < tokens.Count && tokens[current].Line == line; current++)
            {
                if (IsUnterminatedVariable(tokens[current]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Determines whether semicolon exempt first token.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsSemicolonExemptFirstToken(string text)
        {
            return text is
                "attribute" or "bfd" or "case" or "const" or "define" or "else" or
                "enum" or "filter" or "function" or "if" or "include" or "ipv4" or "ipv6" or
                "mrt" or "protocol" or "roa" or "rpki" or "table" or
                "template" or "vpn4" or "vpn6" or "flow4" or "flow6";
        }

        /// <summary>
        /// Determines whether semicolon exempt last token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsSemicolonExemptLastToken(BirdSyntaxToken token)
        {
            // A placeholder can expand to an arbitrary fragment (including whole statements),
            // so it must not trigger a missing-semicolon diagnostic on its own.
            return token.Kind == BirdSyntaxTokenKind.Variable ||
                token.Text is ";" or "{" or "}" or "," or "(" or "[" or ":" or "." or "then" or "else" ||
                token.Kind == BirdSyntaxTokenKind.Operator;
        }

        /// <summary>
        /// Determines whether operator token.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsOperatorToken(string? text)
        {
            return text is
                "=" or "==" or "!=" or "<" or ">" or "<=" or ">=" or "+" or "-" or "*" or "/" or
                "&&" or "||" or "~" or "!" or "&" or "|" or "^" or ".." or "->";
        }

        /// <summary>
        /// Finds the block start.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="start">The start.</param>
        /// <returns>The resulting numeric value.</returns>
        private static int FindBlockStart(List<BirdSyntaxToken> tokens, int start)
        {
            for (var index = start; index < tokens.Count; index++)
            {
                if (tokens[index].Text == "{")
                {
                    return index;
                }

                if (tokens[index].Text == "}")
                {
                    return -1;
                }
            }

            return -1;
        }

        /// <summary>
        /// Finds the before statement end.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="start">The start.</param>
        /// <param name="baseDepth">The base depth.</param>
        /// <param name="value">The value.</param>
        /// <returns>The resulting numeric value.</returns>
        private static int FindBeforeStatementEnd(
            List<BirdSyntaxToken> tokens,
            int start,
            int baseDepth,
            string value)
        {
            var nesting = 0;
            for (var index = start; index < tokens.Count; index++)
            {
                var token = tokens[index];
                if (nesting == 0 && token.Text == value)
                {
                    return index;
                }

                if (token.Text is "(" or "[")
                {
                    nesting++;
                    continue;
                }

                if (token.Text is ")" or "]")
                {
                    if (nesting > 0)
                    {
                        nesting--;
                    }

                    continue;
                }

                if (nesting != 0)
                {
                    continue;
                }

                if (token.Text == ";" || (token.Text == "}" && baseDepth == 0))
                {
                    return -1;
                }
            }

            return -1;
        }

        /// <summary>
        /// Finds the last description token.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="start">The start.</param>
        /// <param name="end">The end.</param>
        /// <returns>The result of the operation.</returns>
        private static BirdSyntaxToken? FindLastDescriptionToken(
            List<BirdSyntaxToken> tokens,
            int start,
            int end)
        {
            for (var index = end - 1; index >= start; index--)
            {
                if (TryGetSymbolName(tokens, index, out var token))
                {
                    return token;
                }
            }

            return null;
        }

        /// <summary>
        /// Attempts to get name token.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="token">The token.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool TryGetNameToken(
            List<BirdSyntaxToken> tokens,
            int index,
            out BirdSyntaxToken token)
        {
            token = null!;
            if (index < 0 || index >= tokens.Count)
            {
                return false;
            }

            var candidate = tokens[index];
            if (candidate.Kind is BirdSyntaxTokenKind.Identifier or
                BirdSyntaxTokenKind.Constant or
                BirdSyntaxTokenKind.Keyword or
                BirdSyntaxTokenKind.Type or
                BirdSyntaxTokenKind.Builtin or
                BirdSyntaxTokenKind.Attribute)
            {
                token = candidate;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Attempts to get symbol name.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <param name="token">The token.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool TryGetSymbolName(
            List<BirdSyntaxToken> tokens,
            int index,
            out BirdSyntaxToken token)
        {
            token = null!;
            if (index < 0 || index >= tokens.Count)
            {
                return false;
            }

            var candidate = tokens[index];
            if (candidate.Kind is BirdSyntaxTokenKind.Identifier or BirdSyntaxTokenKind.Constant)
            {
                token = candidate;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Adds the symbol.
        /// </summary>
        /// <param name="symbols">The symbols.</param>
        /// <param name="symbolTable">The symbol table.</param>
        /// <param name="token">The token.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        /// <param name="warnOnDuplicate">The warn on duplicate.</param>
        private static void AddSymbol(
            List<BirdDeclaredSymbol> symbols,
            Dictionary<string, BirdDeclaredSymbol> symbolTable,
            BirdSyntaxToken token,
            BirdSymbolKind kind,
            List<BirdSyntaxDiagnostic> diagnostics,
            bool warnOnDuplicate)
        {
            if (symbolTable.TryGetValue(token.Text, out var existing))
            {
                if (warnOnDuplicate)
                {
                    diagnostics.Add(new BirdSyntaxDiagnostic
                    {
                        Severity = BirdSyntaxSeverity.Warning,
                        Message = $"符号 '{token.Text}' 重复声明；上一次声明在第 {existing.Line} 行。",
                        Line = token.Line,
                        Column = token.Column,
                        Length = token.Length,
                        Code = "BIRD033"
                    });
                }

                return;
            }

            var symbol = new BirdDeclaredSymbol
            {
                Name = token.Text,
                Kind = kind,
                Line = token.Line,
                Column = token.Column
            };
            symbolTable[token.Text] = symbol;
            symbols.Add(symbol);
        }

        /// <summary>
        /// Determines whether statement boundary.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="index">The index.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsStatementBoundary(List<BirdSyntaxToken> tokens, int index)
        {
            if (index == 0)
            {
                return true;
            }

            var previous = tokens[index - 1];
            if (previous.Text is ";" or "{" or "}")
            {
                return true;
            }

            var current = tokens[index];
            return current.Line > previous.Line &&
                previous.Text is not ("(" or "[" or "," or "=" or "==" or "!=" or "<" or ">" or "<=" or ">=" or "+" or "-" or "*" or "/" or "&&" or "||" or "~" or "!" or "then" or "else");
        }

        /// <summary>
        /// Determines whether opener.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsOpener(string text)
        {
            return text is "{" or "(" or "[";
        }

        /// <summary>
        /// Determines whether closer.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsCloser(string text)
        {
            return text is "}" or ")" or "]";
        }

        /// <summary>
        /// Determines whether matching pair.
        /// </summary>
        /// <param name="opener">The opener.</param>
        /// <param name="closer">The closer.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsMatchingPair(string opener, string closer)
        {
            return (opener, closer) is ("{", "}") or ("(", ")") or ("[", "]");
        }

        /// <summary>
        /// Gets the expected closer.
        /// </summary>
        /// <param name="opener">The opener.</param>
        /// <returns>The resulting string.</returns>
        private static string GetExpectedCloser(string opener)
        {
            return opener switch
            {
                "{" => "}",
                "(" => ")",
                "[" => "]",
                _ => "?"
            };
        }

        /// <summary>
        /// Performs the error operation.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="message">The message.</param>
        /// <param name="code">The code.</param>
        /// <returns>The result of the operation.</returns>
        private static BirdSyntaxDiagnostic Error(BirdSyntaxToken token, string message, string code)
        {
            return new BirdSyntaxDiagnostic
            {
                Severity = BirdSyntaxSeverity.Error,
                Message = message,
                Line = token.Line,
                Column = token.Column,
                Length = token.Length,
                Code = code
            };
        }
    }
}
