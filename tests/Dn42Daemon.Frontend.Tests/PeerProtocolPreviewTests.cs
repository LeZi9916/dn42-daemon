using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class PeerProtocolPreviewTests
    {
        private static readonly Dictionary<string, string> s_variables = new(StringComparer.Ordinal)
        {
            ["PEER_IP"] = "198.51.100.2",
            ["INTAS"] = "4233770007"
        };

        [Fact]
        public void StructuredDefinitionPreviewRendersVariablesAndKeepsTheSource()
        {
            var definition = new BirdPeerDefinition
            {
                Name = "peer_test",
                RemoteAddress = "{{PEER_IP}}",
                RemoteAs = "4242420002",
                LocalAs = "{{INTAS}}"
            };

            var preview = PeerProtocolPreviewBuilder.Build(definition, null, s_variables);

            Assert.True(preview.Success);
            Assert.False(preview.IsRaw);
            Assert.Contains("protocol bgp peer_test", preview.ProtocolText, StringComparison.Ordinal);
            Assert.Contains("198.51.100.2", preview.ProtocolText, StringComparison.Ordinal);
            Assert.Contains("local as 4233770007;", preview.ProtocolText, StringComparison.Ordinal);
            Assert.Contains("{{PEER_IP}}", preview.SourceText, StringComparison.Ordinal);
            Assert.DoesNotContain("{{PEER_IP}}", preview.ProtocolText, StringComparison.Ordinal);
        }

        [Fact]
        public void MissingVariableIsReportedWithoutLosingThePreview()
        {
            var definition = new BirdPeerDefinition
            {
                Name = "peer_test",
                RemoteAddress = "{{UNKNOWN_PEER_IP}}",
                RemoteAs = "4242420002"
            };

            var preview = PeerProtocolPreviewBuilder.Build(definition, null, s_variables);

            Assert.True(preview.Success);
            Assert.True(preview.HasIssues);
            Assert.Contains("未定义", preview.IssuesText, StringComparison.Ordinal);
            Assert.Contains("UNKNOWN_PEER_IP", preview.ProtocolText, StringComparison.Ordinal);
        }

        [Fact]
        public void RawBlockPreviewUsesTheBlockSource()
        {
            const string raw = "template bgp peer_template { local as {{INTAS}}; }";

            var preview = PeerProtocolPreviewBuilder.Build(definition: null, raw, s_variables);

            Assert.True(preview.Success);
            Assert.True(preview.IsRaw);
            Assert.Contains("local as 4233770007;", preview.ProtocolText, StringComparison.Ordinal);
            Assert.Contains("{{INTAS}}", preview.SourceText, StringComparison.Ordinal);
        }

        [Fact]
        public void EmptyNameFailsGracefully()
        {
            var preview = PeerProtocolPreviewBuilder.Build(new BirdPeerDefinition(), rawContent: null, variables: null);

            Assert.False(preview.Success);
            Assert.False(string.IsNullOrWhiteSpace(preview.StatusText));
            Assert.Empty(preview.ProtocolText);
        }
    }
}
