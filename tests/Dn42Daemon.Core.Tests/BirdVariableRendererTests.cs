using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for bird variable renderer.
    /// </summary>
    public sealed class BirdVariableRendererTests
    {
        /// <summary>
        /// Build values exposes all built ins.
        /// </summary>
        [Fact]
        public void BuildValuesExposesAllBuiltIns()
        {
            var values = BirdVariableRenderer.BuildValues(CreateNode());

            Assert.Equal("1", values["NODE_ID"]);
            Assert.Equal("cn1", values["NODE_NAME"]);
            Assert.Equal("4233770001", values["INTAS"]);
            Assert.Equal("172.22.137.97", values["OWNIP"]);
            Assert.Equal("fdb6:fc6a:e66c:1100::f430", values["OWNIPv6"]);
            Assert.Equal("172.22.137.97", values["INET_OWNIP"]);
            Assert.Equal("2a14:7583:f22f:8c00::a39f", values["INET_OWNIPv6"]);
            Assert.Equal("true", values["IS_INET_MEMBER"]);
            Assert.Equal("OWNIP", values["ROUTER_ID"]);
            Assert.Equal("52", values["NODE_REGION"]);
            Assert.Equal("1156", values["NODE_COUNTRY"]);
            Assert.Equal("23", values["NODE_MIN_BANDWIDTH"]);
            Assert.Equal("(4242423377, 1, NODE_ID)", values["ROUTE_ORIGIN_LARGE_COMM"]);
            Assert.Equal("(4242423377, 644, 145)", values["ROUTE_REGION_LARGE_COMM"]);
            Assert.Equal("(4242423377, 2, 1)", values["NODE_OWN_IP_LARGE_COMM"]);
        }

        /// <summary>
        /// Build values skips empty and zero built ins.
        /// </summary>
        [Fact]
        public void BuildValuesSkipsEmptyAndZeroBuiltIns()
        {
            var values = BirdVariableRenderer.BuildValues(new NodeConfiguration { Name = string.Empty });

            // Default communities and the boolean member flag remain usable; identity-specific
            // values such as NODE_ID and NODE_NAME stay absent.
            Assert.Equal(4, values.Count);
            Assert.Equal("false", values["IS_INET_MEMBER"]);
            Assert.Equal("OWNIP", values["ROUTER_ID"]);
            Assert.Equal("(4242423377, 644, 145)", values["ROUTE_REGION_LARGE_COMM"]);
            Assert.Equal("(4242423377, 2, 1)", values["NODE_OWN_IP_LARGE_COMM"]);
            Assert.False(values.ContainsKey("NODE_NAME"));
            Assert.False(values.ContainsKey("NODE_ID"));
            Assert.False(values.ContainsKey("ROUTE_ORIGIN_LARGE_COMM"));
        }

        /// <summary>
        /// Node variables override built ins and add custom values.
        /// </summary>
        [Fact]
        public void NodeVariablesOverrideBuiltInsAndAddCustomValues()
        {
            var node = CreateNode();
            node = new NodeConfiguration
            {
                Name = node.Name,
                Identity = node.Identity,
                Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["NODE_ID"] = "42",
                    ["PEER_TEMPLATE"] = "DN42_PEER"
                }
            };

            var values = BirdVariableRenderer.BuildValues(node);

            Assert.Equal("42", values["NODE_ID"]);
            Assert.Equal("DN42_PEER", values["PEER_TEMPLATE"]);
            var rendered = BirdVariableRenderer.Render("neighbor {{OWNIP}} as {{NODE_ID}} {{ PEER_TEMPLATE }};", node);
            Assert.True(rendered.Success);
            Assert.Equal("neighbor 172.22.137.97 as 42 DN42_PEER;", rendered.Text);
        }

        /// <summary>
        /// Render without placeholders returns the exact same text.
        /// </summary>
        [Fact]
        public void RenderWithoutPlaceholdersReturnsTheExactSameText()
        {
            const string text = "protocol bgp peer {\n    local as 4242420001;\n}\n";

            var result = BirdVariableRenderer.Render(text, CreateNode());

            Assert.True(result.Success);
            Assert.Empty(result.Issues);
            Assert.Same(text, result.Text);
        }

        /// <summary>
        /// Render reports undefined variables with position.
        /// </summary>
        [Fact]
        public void RenderReportsUndefinedVariablesWithPosition()
        {
            var result = BirdVariableRenderer.Render("line1\n  {{MISSING}}\n", CreateNode());

            Assert.False(result.Success);
            var issue = Assert.Single(result.Issues);
            Assert.Equal("MISSING", issue.Name);
            Assert.Equal(2, issue.Line);
            Assert.Equal(3, issue.Column);
            Assert.False(string.IsNullOrWhiteSpace(issue.Message));
            Assert.Contains("{{MISSING}}", result.Text, StringComparison.Ordinal);
        }

        /// <summary>
        /// Render reports malformed placeholders.
        /// </summary>
        /// <param name="text">The text.</param>
        [Theory]
        [InlineData("{{}}")]
        [InlineData("{{9BAD}}")]
        [InlineData("{{NODE-ID}}")]
        [InlineData("{{NODE ID}}")]
        [InlineData("{{NODE_ID}x}}")]
        [InlineData("{{NODE_ID")]
        public void RenderReportsMalformedPlaceholders(string text)
        {
            var result = BirdVariableRenderer.Render("define X = " + text + ";", CreateNode());

            Assert.False(result.Success);
            Assert.NotEmpty(result.Issues);
            Assert.All(result.Issues, static issue => Assert.False(string.IsNullOrWhiteSpace(issue.Message)));
        }

        /// <summary>
        /// Render reports unterminated placeholder once.
        /// </summary>
        [Fact]
        public void RenderReportsUnterminatedPlaceholderOnce()
        {
            var result = BirdVariableRenderer.Render("define X = {{NODE_ID", CreateNode());

            var issue = Assert.Single(result.Issues);
            Assert.Equal(1, issue.Line);
            Assert.Equal(12, issue.Column);
        }

        /// <summary>
        /// Invalid variable definitions are rejected.
        /// </summary>
        /// <param name="value">The value.</param>
        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("172.22.137.97;")]
        [InlineData("a#b")]
        [InlineData("a{b")]
        [InlineData("a}b")]
        [InlineData("a\"b")]
        [InlineData("a\\b")]
        [InlineData("{{OTHER}}")]
        public void InvalidVariableDefinitionsAreRejected(string value)
        {
            var node = CreateNode();
            node = new NodeConfiguration
            {
                Name = node.Name,
                Identity = node.Identity,
                Variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["BROKEN"] = value }
            };

            var values = BirdVariableRenderer.BuildValues(node);
            Assert.False(values.ContainsKey("BROKEN"));

            var result = BirdVariableRenderer.Render("define X = 1;", node);
            Assert.False(result.Success);
            var issue = Assert.Single(result.Issues);
            Assert.Equal("BROKEN", issue.Name);
            Assert.False(string.IsNullOrWhiteSpace(issue.Message));
        }

        /// <summary>
        /// Variable definitions cannot be recursive.
        /// </summary>
        [Fact]
        public void VariableDefinitionsCannotBeRecursive()
        {
            var node = CreateNode();
            node = new NodeConfiguration
            {
                Name = node.Name,
                Identity = node.Identity,
                Variables = new Dictionary<string, string>(StringComparer.Ordinal) { ["ALIAS"] = "{{OWNIP}}" }
            };

            var result = BirdVariableRenderer.Render("{{ALIAS}}", node);

            Assert.False(result.Success);
            Assert.Contains(result.Issues, static issue => issue.Name == "ALIAS");
            Assert.Equal("{{ALIAS}}", result.Text);
        }

        /// <summary>
        /// Overlong values and names are rejected.
        /// </summary>
        [Fact]
        public void OverlongValuesAndNamesAreRejected()
        {
            var node = CreateNode();
            node = new NodeConfiguration
            {
                Name = node.Name,
                Identity = node.Identity,
                Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["LONG"] = new string('a', 513),
                    ["-BAD"] = "1"
                }
            };

            var result = BirdVariableRenderer.Render(string.Empty, node);

            Assert.False(result.Success);
            Assert.Contains(result.Issues, static issue => issue.Name == "LONG");
            Assert.Contains(result.Issues, static issue => issue.Name == "-BAD");
        }

        /// <summary>
        /// Dictionary overload validates values.
        /// </summary>
        [Fact]
        public void DictionaryOverloadValidatesValues()
        {
            var variables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["GOOD"] = "4242420002",
                ["BAD"] = "line;break"
            };

            var result = BirdVariableRenderer.Render("{{GOOD}} {{BAD}}", variables);

            Assert.False(result.Success);
            Assert.Contains(result.Issues, static issue => issue.Name == "BAD");
            Assert.Contains("4242420002", result.Text, StringComparison.Ordinal);
        }

        /// <summary>
        /// Values are not expanded recursively.
        /// </summary>
        [Fact]
        public void ValuesAreNotExpandedRecursively()
        {
            // Values cannot contain braces, so a single pass can never re-expand a substitution.
            var variables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["A"] = "{{B}}",
                ["B"] = "1"
            };

            var result = BirdVariableRenderer.Render("{{A}}", variables);

            Assert.False(result.Success);
            Assert.Equal("{{A}}", result.Text);
        }

        /// <summary>
        /// Contains variable detects double braces.
        /// </summary>
        [Fact]
        public void ContainsVariableDetectsDoubleBraces()
        {
            Assert.True(BirdVariableRenderer.ContainsVariable("{{NODE_ID}}"));
            Assert.True(BirdVariableRenderer.ContainsVariable("prefix {{ NODE_ID }} suffix"));
            Assert.True(BirdVariableRenderer.ContainsVariable("{{broken"));
            Assert.False(BirdVariableRenderer.ContainsVariable("router id OWNIP;"));
            Assert.False(BirdVariableRenderer.ContainsVariable("{ NODE_ID }"));
        }

        /// <summary>
        /// Mask for syntax check preserves length and produces valid bird identifiers.
        /// </summary>
        [Fact]
        public void MaskForSyntaxCheckPreservesLengthAndProducesValidBirdIdentifiers()
        {
            const string text =
                "define PEER_AS = {{PEER_AS}};\n" +
                "filter pick {\n" +
                "    if {{ FILTER_COND }} then accept;\n" +
                "}\n" +
                "router id {{ROUTER_ID}};\n";

            var masked = BirdVariableRenderer.MaskForSyntaxCheck(text);

            Assert.Equal(text.Length, masked.Length);
            Assert.DoesNotContain("{{", masked, StringComparison.Ordinal);
            Assert.NotEqual(text, masked);
            var analysis = BirdConfigSyntaxChecker.Analyze(masked);
            Assert.Empty(analysis.Diagnostics);
            Assert.Contains(analysis.Tokens, static token =>
                !token.IsTrivia && token.Text.StartsWith('V'));
            Assert.DoesNotContain(analysis.Tokens, static token => token.Kind == BirdSyntaxTokenKind.Variable);
        }

        /// <summary>
        /// Unmasked placeholder statements do not produce syntax diagnostics.
        /// </summary>
        [Fact]
        public void UnmaskedPlaceholderStatementsDoNotProduceSyntaxDiagnostics()
        {
            const string text =
                "filter pick {\n" +
                "    {{ FILTER_BODY }}\n" +
                "}\n" +
                "{{ EXTRA_TOP_LEVEL_STATEMENTS }}\n";

            var result = BirdConfigSyntaxChecker.Analyze(text);

            Assert.Empty(result.Diagnostics);
            Assert.Equal(2, result.Tokens.Count(static token => token.Kind == BirdSyntaxTokenKind.Variable));
        }

        /// <summary>
        /// Masking reference configs keeps zero diagnostics.
        /// </summary>
        [Fact]
        public void MaskingReferenceConfigsKeepsZeroDiagnostics()
        {
            var files = Directory.EnumerateFiles(TestPaths.RefsRoot, "*", SearchOption.AllDirectories)
                .Where(static path =>
                    path.EndsWith(".conf", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".table", StringComparison.OrdinalIgnoreCase))
                .ToList();

            Assert.NotEmpty(files);
            foreach (var file in files)
            {
                var text = File.ReadAllText(file);
                var masked = BirdVariableRenderer.MaskForSyntaxCheck(text);
                Assert.Equal(text, masked);
                var result = BirdConfigSyntaxChecker.Analyze(masked);
                Assert.True(
                    result.Diagnostics.Count == 0,
                    $"{file}: {string.Join(" | ", result.Diagnostics.Select(static item => $"{item.Severity} {item.Line}:{item.Column} {item.Message}"))}");
            }
        }

        /// <summary>
        /// Syntax example is a renderable placeholder.
        /// </summary>
        [Fact]
        public void SyntaxExampleIsARenderablePlaceholder()
        {
            Assert.Equal("{{NODE_ID}}", BirdVariableRenderer.SyntaxExample);

            var result = BirdVariableRenderer.Render(BirdVariableRenderer.SyntaxExample, CreateNode());

            Assert.True(result.Success);
            Assert.Equal("1", result.Text);
        }

        /// <summary>
        /// Creates node.
        /// </summary>
        /// <returns>The computed result.</returns>
        private static NodeConfiguration CreateNode()
        {
            return new NodeConfiguration
            {
                Name = "cn1",
                Identity = new NodeIdentity
                {
                    Source = IdentitySource.File,
                    OwnIpv4 = "172.22.137.97",
                    OwnIpv6 = "fdb6:fc6a:e66c:1100::f430",
                    InternalAsn = 4233770001,
                    Inet = new InetIdentity
                    {
                        Member = true,
                        OwnIpv4 = "172.22.137.97",
                        OwnIpv6 = "2a14:7583:f22f:8c00::a39f"
                    },
                    NodeId = 1,
                    Region = 52,
                    Country = 1156,
                    MinBandwidth = 23,
                    RouterId = "OWNIP"
                }
            };
        }
    }
}
