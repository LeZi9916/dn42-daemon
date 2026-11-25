using Dn42Daemon.Core.Bird;
using System.Text;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Result of a peer-scoped protocol preview. Unlike the whole-node bird.conf preview it only
    /// describes the single <c>protocol bgp</c> block of the selected peer, rendered with the
    /// variables of the selected node.
    /// </summary>
    public sealed class PeerProtocolPreview
    {
        /// <summary>
        /// Gets or sets a value indicating whether success.
        /// </summary>
        public bool Success { get; init; }

        /// <summary>Protocol text after node variable rendering; empty when the preview failed.</summary>
        public string ProtocolText { get; init; } = string.Empty;

        /// <summary>Protocol text before node variable rendering (block source or generated draft).</summary>
        public string SourceText { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the status Text.
        /// </summary>
        public string StatusText { get; init; } = string.Empty;

        /// <summary>
        /// Gets a value indicating whether sues is active.
        /// </summary>
        public IReadOnlyList<string> Issues { get; init; } = [];

        /// <summary>
        /// Gets a value indicating whether issues is available.
        /// </summary>
        public bool HasIssues => Issues.Count > 0;

        /// <summary>
        /// Gets a value indicating whether sues Text is active.
        /// </summary>
        public string IssuesText => string.Join(Environment.NewLine, Issues);

        /// <summary>True when the lightweight local syntax check found no errors.</summary>
        public bool SyntaxValid { get; init; }

        /// <summary>
        /// Gets or sets the syntax Text.
        /// </summary>
        public string SyntaxText { get; init; } = string.Empty;

        /// <summary>True when the preview was built from the raw block because it cannot be parsed.</summary>
        public bool IsRaw { get; init; }
    }

    /// <summary>
    /// Builds the protocol preview shown in the peer editor window and the peer side panel. The
    /// block source keeps its <c>{{NAME}}</c> placeholders; only the preview is rendered, matching
    /// the apply path where the daemon renders variables right before pushing Bird config.
    /// </summary>
    public static class PeerProtocolPreviewBuilder
    {
        /// <summary>
        /// Builds the the value.
        /// </summary>
        /// <param name="definition">The optional definition.</param>
        /// <param name="rawContent">The optional raw Content.</param>
        /// <param name="variables">The optional variables.</param>
        /// <returns>The resulting peer Protocol Preview.</returns>
        public static PeerProtocolPreview Build(
            BirdPeerDefinition? definition,
            string? rawContent,
            IReadOnlyDictionary<string, string>? variables)
        {
            var values = variables ?? new Dictionary<string, string>(StringComparer.Ordinal);
            return definition is null
                ? BuildRaw(rawContent, values)
                : BuildStructured(definition, values);
        }

        /// <summary>
        /// Builds the structured.
        /// </summary>
        /// <param name="definition">The definition.</param>
        /// <param name="values">The values.</param>
        /// <returns>The resulting peer Protocol Preview.</returns>
        private static PeerProtocolPreview BuildStructured(
            BirdPeerDefinition definition,
            IReadOnlyDictionary<string, string> values)
        {
            if (string.IsNullOrWhiteSpace(definition.Name))
            {
                return Failure("填写 Peer 名称后生成 protocol 预览。");
            }

            string source;
            try
            {
                source = BirdPeerConfigWriter.Write(definition);
            }
            catch (Exception exception)
            {
                return Failure("无法生成 protocol：" + exception.Message);
            }

            return Render(source, values, isRaw: false, "由 Peer 字段生成");
        }

        /// <summary>
        /// Builds the raw.
        /// </summary>
        /// <param name="rawContent">The optional raw Content.</param>
        /// <param name="values">The values.</param>
        /// <returns>The resulting peer Protocol Preview.</returns>
        private static PeerProtocolPreview BuildRaw(
            string? rawContent,
            IReadOnlyDictionary<string, string> values)
        {
            var source = rawContent ?? string.Empty;
            if (string.IsNullOrWhiteSpace(source))
            {
                return Failure("当前配置块内容为空，无法生成 protocol 预览。");
            }

            return Render(source, values, isRaw: true, "原始块内容（无法结构化解析）");
        }

        /// <summary>
        /// Performs render.
        /// </summary>
        /// <param name="source">The source.</param>
        /// <param name="values">The values.</param>
        /// <param name="isRaw">Whether is Raw should be applied.</param>
        /// <param name="origin">The origin.</param>
        /// <returns>The peer Protocol Preview.</returns>
        private static PeerProtocolPreview Render(
            string source,
            IReadOnlyDictionary<string, string> values,
            bool isRaw,
            string origin)
        {
            var issues = new List<string>();
            var render = BirdVariableRenderer.Render(source, values);
            foreach (var issue in render.Issues)
            {
                if (!string.IsNullOrWhiteSpace(issue.Message) && !issues.Contains(issue.Message, StringComparer.Ordinal))
                {
                    issues.Add(issue.Line > 0 ? $"{issue.Message}（第 {issue.Line} 行）" : issue.Message);
                }
            }

            BirdSyntaxResult? syntax = null;
            try
            {
                syntax = BirdConfigSyntaxChecker.Analyze(render.Text);
            }
            catch (Exception exception)
            {
                issues.Add("本地语法检查失败：" + exception.Message);
            }

            var syntaxValid = syntax?.IsValid ?? false;
            var syntaxText = BuildSyntaxText(syntax);
            var status = origin + " · " + (render.Success ? "变量已解析" : "存在无法解析的变量") + " · " + syntaxText;

            return new PeerProtocolPreview
            {
                Success = true,
                ProtocolText = render.Text,
                SourceText = source,
                StatusText = status,
                Issues = issues,
                SyntaxValid = syntaxValid,
                SyntaxText = syntaxText,
                IsRaw = isRaw
            };
        }

        /// <summary>
        /// Builds the syntax Text.
        /// </summary>
        /// <param name="syntax">The optional syntax.</param>
        /// <returns>The resulting string.</returns>
        private static string BuildSyntaxText(BirdSyntaxResult? syntax)
        {
            if (syntax is null)
            {
                return "语法检查不可用";
            }

            if (syntax.ErrorCount == 0 && syntax.WarningCount == 0)
            {
                return "本地语法检查通过";
            }

            var builder = new StringBuilder();
            builder.Append("本地语法检查：")
                .Append(syntax.ErrorCount)
                .Append(" 个错误，")
                .Append(syntax.WarningCount)
                .Append(" 个警告");
            foreach (var diagnostic in syntax.Diagnostics.Take(3))
            {
                builder.Append(Environment.NewLine)
                    .Append(diagnostic.DisplayLabel)
                    .Append(' ')
                    .Append(diagnostic.Message);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Performs failure.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <returns>The peer Protocol Preview.</returns>
        private static PeerProtocolPreview Failure(string message)
        {
            return new PeerProtocolPreview
            {
                Success = false,
                StatusText = message,
                Issues = [message]
            };
        }
    }
}
