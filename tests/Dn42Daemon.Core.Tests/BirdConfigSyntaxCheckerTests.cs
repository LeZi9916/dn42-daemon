using Dn42Daemon.Core.Bird;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for bird config syntax checker.
/// </summary>
public sealed class BirdConfigSyntaxCheckerTests
{
    /// <summary>Checks that malformed apostrophed symbols receive a lexer diagnostic.</summary>
    /// <param name="symbol">The malformed BIRD symbol.</param>
    [Theory]
    [InlineData("'eth-1")]
    [InlineData("''")]
    [InlineData("'eth 1'")]
    public void ReportsMalformedQuotedSymbols(string symbol)
    {
        var result = BirdConfigSyntaxChecker.Analyze($"protocol bgp test {{ neighbor fe80::1%{symbol} external; }}");

        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "BIRD006" && diagnostic.Severity == BirdSyntaxSeverity.Error);
    }

    /// <summary>
    /// All reference configs are free of local syntax diagnostics.
    /// </summary>
    [Fact]
    public void AllReferenceConfigsAreFreeOfLocalSyntaxDiagnostics()
    {
        var files = Directory.EnumerateFiles(TestPaths.RefsRoot, "*", SearchOption.AllDirectories)
            .Where(static path =>
                path.EndsWith(".conf", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".table", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var result = BirdConfigSyntaxChecker.Analyze(File.ReadAllText(file));
            Assert.True(
                result.Diagnostics.Count == 0,
                $"{file}: {string.Join(" | ", result.Diagnostics.Select(static item => $"{item.Severity} {item.Line}:{item.Column} {item.Message}"))}");
        }
    }

    /// <summary>
    /// Missing include semicolon is reported.
    /// </summary>
    [Fact]
    public void MissingIncludeSemicolonIsReported()
    {
        var result = BirdConfigSyntaxChecker.Analyze("include \"node/id.conf\"\n");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(BirdSyntaxSeverity.Error, diagnostic.Severity);
        Assert.Equal("BIRD011", diagnostic.Code);
        Assert.Equal(1, diagnostic.Line);
    }

    /// <summary>
    /// Unterminated string is reported.
    /// </summary>
    [Fact]
    public void UnterminatedStringIsReported()
    {
        var result = BirdConfigSyntaxChecker.Analyze("include \"node/id.conf;\n");

        Assert.Contains(result.Diagnostics, static diagnostic => diagnostic.Code == "BIRD001");
    }

    /// <summary>Checks representative legal syntax from the BIRD 2 and 3 manuals.</summary>
    /// <param name="source">The configuration snippet documented by BIRD.</param>
    [Theory]
    [InlineData("/* unmatched } and bogus IP 999.0.0.1 inside a comment */\nprotocol kernel { ipv4; }")]
    [InlineData("define RD = 4200000000:123; define MAC = 62:68:7f:d9:c6:ec; define BYTES = hex:01:23:45;")]
    [InlineData("define RD = 192.0.2.1:123; define MASKED = 192.0.2.1.mask(24);")]
    [InlineData("filter demo { case 2 { 1..3: accept; else: reject; } }")]
    [InlineData("thread group worker { threads 2; }\nthreads 2;\neth table ethtab;\neval 1;")]
    [InlineData("protocol static demo {\n  ipv4;\n  route 192.0.2.0/24\n    via 192.0.2.1\n    via 192.0.2.2;\n}")]
    public void SupportedBirdSyntaxDoesNotProduceFalseDiagnostics(string source)
    {
        Assert.Empty(BirdConfigSyntaxChecker.Analyze(source).Diagnostics);
    }

    /// <summary>Indexes typed tables without treating channel table references as declarations.</summary>
    [Fact]
    public void ExtractsTypedTableSymbolsIncludingOptionBlocks()
    {
        var result = BirdConfigSyntaxChecker.Analyze("""
            ipv4 table test4 { sorted; };
            ipv6 sadr table testSadr;
            eth table testEth;
            protocol direct { ipv4 { table test4; }; }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(["test4", "testSadr", "testEth"],
            result.Symbols.Where(symbol => symbol.Kind == BirdSymbolKind.Table).Select(symbol => symbol.Name));
    }

    /// <summary>
    /// Unbalanced braces are reported.
    /// </summary>
    [Fact]
    public void UnbalancedBracesAreReported()
    {
        var result = BirdConfigSyntaxChecker.Analyze(
            "protocol bgp test {\n" +
            "    local as 4242420001;\n" +
            "\n");

        Assert.Contains(result.Diagnostics, static diagnostic => diagnostic.Code == "BIRD005");
    }

    /// <summary>
    /// Extra closing brace is reported.
    /// </summary>
    [Fact]
    public void ExtraClosingBraceIsReported()
    {
        var result = BirdConfigSyntaxChecker.Analyze("protocol static test {\n}\n}\n");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("BIRD003", diagnostic.Code);
        Assert.Equal(3, diagnostic.Line);
    }

    /// <summary>
    /// Missing local statement semicolon is reported.
    /// </summary>
    [Fact]
    public void MissingLocalStatementSemicolonIsReported()
    {
        var result = BirdConfigSyntaxChecker.Analyze(
            "protocol bgp test {\n" +
            "    local as 4242420001\n" +
            "}\n");

        Assert.Contains(result.Diagnostics, static diagnostic => diagnostic.Code == "BIRD034");
    }

    /// <summary>
    /// Invalid prefix is reported.
    /// </summary>
    [Fact]
    public void InvalidPrefixIsReported()
    {
        var result = BirdConfigSyntaxChecker.Analyze(
            "protocol static test {\n" +
            "    ipv4;\n" +
            "    route 192.0.2.0/33 blackhole;\n" +
            "}\n");

        Assert.Contains(result.Diagnostics, static diagnostic => diagnostic.Code == "BIRD031");
    }

    /// <summary>
    /// Duplicate define produces warning.
    /// </summary>
    [Fact]
    public void DuplicateDefineProducesWarning()
    {
        var result = BirdConfigSyntaxChecker.Analyze(
            "define FOO = 1;\n" +
            "define FOO = 2;\n");

        var warning = Assert.Single(result.Diagnostics);
        Assert.Equal(BirdSyntaxSeverity.Warning, warning.Severity);
        Assert.Equal("BIRD033", warning.Code);
        Assert.Equal(2, warning.Line);
    }

    /// <summary>
    /// Variable placeholder is one token and does not break brace tracking.
    /// </summary>
    [Fact]
    public void VariablePlaceholderIsOneTokenAndDoesNotBreakBraceTracking()
    {
        const string text = """
            define PEER_AS = {{PEER_AS}};
            protocol bgp {{PEER_NAME}} {
                local as {{INTAS}};
                neighbor {{PEER_IP}} as 4242420002;
            }
            router id {{ROUTER_ID}};
            """;

        var result = BirdConfigSyntaxChecker.Analyze(text);

        Assert.Empty(result.Diagnostics);
        var variableTokens = result.Tokens.Where(static token => token.Kind == BirdSyntaxTokenKind.Variable).ToList();
        Assert.Equal(5, variableTokens.Count);
        Assert.All(variableTokens, static token => Assert.StartsWith("{{", token.Text));
        Assert.All(variableTokens, static token => Assert.EndsWith("}}", token.Text));
        Assert.Contains(variableTokens, static token => token.Text == "{{PEER_IP}}");
    }

    /// <summary>
    /// Variable placeholder may stand in for a whole statement.
    /// </summary>
    [Fact]
    public void VariablePlaceholderMayStandInForAWholeStatement()
    {
        const string text = """
            filter pick {
                {{ FILTER_BODY }}
            }
            {{ EXTRA_STATEMENTS }}
            """;

        var result = BirdConfigSyntaxChecker.Analyze(text);

        Assert.Empty(result.Diagnostics);
    }

    /// <summary>
    /// Unterminated variable placeholder is reported once.
    /// </summary>
    [Fact]
    public void UnterminatedVariablePlaceholderIsReportedOnce()
    {
        var result = BirdConfigSyntaxChecker.Analyze("define PEER_AS = {{PEER_AS;\n");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("BIRD035", diagnostic.Code);
        Assert.Equal(1, diagnostic.Line);
    }

    /// <summary>
    /// Invalid variable placeholder name is reported.
    /// </summary>
    [Fact]
    public void InvalidVariablePlaceholderNameIsReported()
    {
        var result = BirdConfigSyntaxChecker.Analyze("define PEER_AS = {{PEER-AS}};\n");

        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("BIRD036", diagnostic.Code);
    }

    /// <summary>
    /// Lexer classifies the important bird token kinds.
    /// </summary>
    [Fact]
    public void LexerClassifiesTheImportantBirdTokenKinds()
    {
        const string text = """
            # comment
            define MY_NET = 172.20.0.0/24;
            protocol bgp peer_cn1 {
                local as 4242420001;
                neighbor 172.20.0.2 as 4242420002;
                bgp_community.add((4242420001, 100));
                if net ~ MY_NET then accept;
            }
            """;

        var result = BirdConfigSyntaxChecker.Analyze(text);
        var tokens = result.Tokens;

        Assert.Contains(tokens, static token => token.Kind == BirdSyntaxTokenKind.Comment && token.Text.StartsWith('#'));
        Assert.Contains(tokens, static token => token.Kind == BirdSyntaxTokenKind.Keyword && token.Text == "protocol");
        Assert.Contains(tokens, static token => token.Kind == BirdSyntaxTokenKind.Attribute && token.Text == "bgp_community");
        Assert.Contains(tokens, static token => token.Kind == BirdSyntaxTokenKind.Prefix && token.Text == "172.20.0.0/24");
        Assert.Contains(tokens, static token => token.Kind == BirdSyntaxTokenKind.IpAddress && token.Text == "172.20.0.2");
        Assert.Contains(tokens, static token => token.Kind == BirdSyntaxTokenKind.Constant && token.Text == "MY_NET");
        Assert.DoesNotContain(result.Diagnostics, static diagnostic => diagnostic.Severity == BirdSyntaxSeverity.Error);
    }

    /// <summary>
    /// Function and filter headers with locals are accepted.
    /// </summary>
    [Fact]
    public void FunctionAndFilterHeadersWithLocalsAreAccepted()
    {
        const string text = """
            function int add(int a; int b)
            int local;
            {
                local = a + b;
                return local;
            }
            filter named
            int local;
            {
                accept;
            }
            """;

        var result = BirdConfigSyntaxChecker.Analyze(text);

        Assert.Empty(result.Diagnostics);
        Assert.Contains(result.Symbols, static symbol => symbol.Name == "add" && symbol.Kind == BirdSymbolKind.Function);
        Assert.Contains(result.Symbols, static symbol => symbol.Name == "named" && symbol.Kind == BirdSymbolKind.Filter);
    }

    /// <summary>
    /// Completion catalog offers keywords and snippets.
    /// </summary>
    [Fact]
    public void CompletionCatalogOffersKeywordsAndSnippets()
    {
        var keywordMatches = BirdKeywordCatalog.FindCompletions("prot");
        Assert.Contains(keywordMatches, static item => item.Label == "protocol");
        Assert.Contains(keywordMatches, static item => item.Kind == BirdCompletionKind.Snippet);

        var attributeMatches = BirdKeywordCatalog.FindCompletions("bgp_comm");
        Assert.Contains(attributeMatches, static item => item.Label == "bgp_community");
        Assert.Contains(attributeMatches, static item => item.Label == "bgp_community.add(…)");
    }
}
