using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Project;
using System.Text;

namespace Dn42Daemon.Core.Bird;

/// <summary>Identifies a pending merge choice by node, block, and region.</summary>
/// <param name="NodeName">The owning node.</param>
/// <param name="BlockId">The linked block.</param>
/// <param name="Index">The conflicting region's index.</param>
public readonly record struct PeerConflictKey(string NodeName, string BlockId, int Index);

/// <summary>Relates a merge conflict to its linked peer.</summary>
/// <param name="Key">The conflict identifier.</param>
/// <param name="Title">The peer's project title.</param>
/// <param name="Conflict">The conflicting source region.</param>
public sealed record PeerTemplateConflict(PeerConflictKey Key, string Title, PeerSourceConflict Conflict);

/// <summary>Reports whether a template update can be applied to the project.</summary>
/// <param name="Errors">The validation errors.</param>
/// <param name="Conflicts">The unresolved source regions.</param>
public sealed record PeerTemplateUpdate(IReadOnlyList<string> Errors, IReadOnlyList<PeerTemplateConflict> Conflicts)
{
    /// <summary>Gets whether the update was accepted.</summary>
    public bool Success => Errors.Count == 0 && Conflicts.Count == 0;
}

/// <summary>Resolves and updates project-local BGP peer templates.</summary>
public static class PeerTemplates
{
    /// <summary>Prefix that distinguishes template parameters from node variables.</summary>
    private const string PeerPrefix = "peer.";

    /// <summary>Lists templates the specified node may use.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The target node, or null to list only shared templates.</param>
    /// <returns>The available templates, in display order.</returns>
    public static IEnumerable<PeerTemplateDefinition> Available(ProjectSnapshot snapshot, string? nodeName)
    {
        return snapshot.PeerTemplates.Where(template => template.NodeName is null || template.NodeName == nodeName)
            .OrderBy(static template => template.Title, StringComparer.CurrentCulture)
            .ThenBy(static template => template.NodeName, StringComparer.Ordinal)
            .ThenBy(static template => template.Id, StringComparer.Ordinal);
    }

    /// <summary>Finds a binding's template in the declared scope.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The linked peer's node.</param>
    /// <param name="binding">The linked peer's reference.</param>
    /// <returns>The referenced definition, if one exists.</returns>
    public static PeerTemplateDefinition? Find(ProjectSnapshot snapshot, string nodeName, PeerTemplateBinding binding)
    {
        return Available(snapshot, nodeName).FirstOrDefault(template =>
            template.Id == binding.TemplateId && BelongsTo(template, nodeName, binding));
    }

    /// <summary>Renders a node's block through the same path used by previews and deployment.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The target node.</param>
    /// <param name="block">The block to render.</param>
    /// <param name="variables">The target node's variable values, including any current draft values.</param>
    /// <returns>The rendered source and any diagnostics.</returns>
    public static BirdVariableRenderResult RenderBlock(
        ProjectSnapshot snapshot, string nodeName, BirdBlockDefinition block, IReadOnlyDictionary<string, string> variables)
    {
        return RenderBlock(snapshot, nodeName, block, variables, null, null);
    }

    /// <summary>Renders a block and optionally records each rendering pass's substitutions.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The target node.</param>
    /// <param name="block">The block to render.</param>
    /// <param name="variables">The target node's variable values.</param>
    /// <param name="peerReplacements">Receives the template parameter substitutions.</param>
    /// <param name="nodeReplacements">Receives the node variable substitutions.</param>
    /// <returns>The rendered source and any diagnostics.</returns>
    private static BirdVariableRenderResult RenderBlock(
        ProjectSnapshot snapshot, string nodeName, BirdBlockDefinition block, IReadOnlyDictionary<string, string> variables,
        List<BirdTextReplacement>? peerReplacements, List<BirdTextReplacement>? nodeReplacements)
    {
        if (block.PeerTemplate is not { } binding)
        {
            return BirdVariableRenderer.Render(block.Content, variables, nodeReplacements);
        }

        return Find(snapshot, nodeName, binding) is { } template
            ? RenderPeer(template, binding, nodeName, block.Title, variables, peerReplacements, nodeReplacements)
            : Failure(nodeName, block.Title, [$"找不到 Peer 模板“{binding.TemplateId}”。"]);
    }

    /// <summary>Maps a BIRD byte column in a rendered block to the corresponding editor column.</summary>
    /// <param name="snapshot">The desktop project that provides node variables and templates.</param>
    /// <param name="nodeName">The node used to render the block.</param>
    /// <param name="block">The block to open in the editor.</param>
    /// <param name="line">The one-based line in the rendered block.</param>
    /// <param name="byteColumn">The one-based UTF-8 byte column in the rendered line.</param>
    /// <returns>The one-based UTF-16 editor column, or null if the rendered position is unavailable.</returns>
    public static int? FindEditorColumn(
        ProjectSnapshot snapshot, string nodeName, BirdBlockDefinition block, int line, int byteColumn)
    {
        if (line < 1 || byteColumn < 1)
        {
            return null;
        }

        var variables = BirdVariableRenderer.BuildValues(
            snapshot.Nodes.GetValueOrDefault(nodeName) ?? new NodeConfiguration { Name = nodeName });
        var peerReplacements = new List<BirdTextReplacement>();
        var nodeReplacements = new List<BirdTextReplacement>();
        var result = RenderBlock(snapshot, nodeName, block, variables, peerReplacements, nodeReplacements);
        if (!result.Success)
        {
            return null;
        }

        var remaining = result.Text.AsSpan();
        var lineStart = 0;
        for (var current = 1; current < line; current++)
        {
            var lineBreak = remaining.IndexOfAny('\r', '\n');
            if (lineBreak < 0)
            {
                return null;
            }

            var end = lineBreak + 1;
            if (remaining[lineBreak] == '\r' && end < remaining.Length && remaining[end] == '\n')
            {
                end++;
            }

            remaining = remaining[end..];
            lineStart += end;
        }

        var lineEnd = remaining.IndexOfAny('\r', '\n');
        var renderedLine = lineEnd < 0 ? remaining : remaining[..lineEnd];
        var bytesRemaining = byteColumn - 1;
        var renderedOffset = lineStart;
        foreach (var rune in renderedLine.EnumerateRunes())
        {
            if (bytesRemaining < rune.Utf8SequenceLength)
            {
                bytesRemaining = 0;
                break;
            }

            bytesRemaining -= rune.Utf8SequenceLength;
            renderedOffset += rune.Utf16SequenceLength;
        }

        if (bytesRemaining != 0)
        {
            return null;
        }

        var sourceStart = MapSourceOffset(MapSourceOffset(lineStart, nodeReplacements), peerReplacements);
        var sourceOffset = MapSourceOffset(MapSourceOffset(renderedOffset, nodeReplacements), peerReplacements);
        return sourceOffset - sourceStart + 1;
    }

    /// <summary>Reverses one rendering pass, pointing into the original placeholder if the value contains the error.</summary>
    /// <param name="renderedOffset">The zero-based UTF-16 offset in the rendered text.</param>
    /// <param name="replacements">The ordered substitutions in this pass.</param>
    /// <returns>The corresponding zero-based offset in the source text.</returns>
    private static int MapSourceOffset(int renderedOffset, List<BirdTextReplacement> replacements)
    {
        var sourceOffset = renderedOffset;
        foreach (var replacement in replacements)
        {
            if (renderedOffset < replacement.RenderedStart)
            {
                break;
            }

            if (renderedOffset - replacement.RenderedStart < replacement.RenderedLength)
            {
                return replacement.SourceStart;
            }

            sourceOffset += replacement.SourceLength - replacement.RenderedLength;
        }

        return sourceOffset;
    }

    /// <summary>Builds a binding that retains only explicit changes to the source.</summary>
    /// <param name="template">The current template.</param>
    /// <param name="overrides">The explicit variable values.</param>
    /// <param name="content">The peer source, before rendering variables.</param>
    /// <returns>The binding to save on the peer.</returns>
    public static PeerTemplateBinding CreateBinding(
        PeerTemplateDefinition template, Dictionary<string, string> overrides, string content)
    {
        var source = content.ReplaceLineEndings("\n");
        var baseline = template.Content.ReplaceLineEndings("\n");
        return new PeerTemplateBinding
        {
            TemplateId = template.Id,
            TemplateScope = template.NodeName is null ? BirdBlockScope.Global : BirdBlockScope.Node,
            Overrides = new(overrides, StringComparer.Ordinal),
            BaseContent = source == baseline ? null : baseline,
            EditedContent = source == baseline ? null : source
        };
    }

    /// <summary>Expands a linked peer without writing the project.</summary>
    /// <param name="template">The applicable definition.</param>
    /// <param name="binding">The peer's parameter and source overrides.</param>
    /// <param name="nodeName">The peer's node.</param>
    /// <param name="peerTitle">The label used for diagnostics.</param>
    /// <param name="nodeVariables">The node's current variable values.</param>
    /// <returns>The deployable BGP declaration, or diagnostics.</returns>
    public static BirdVariableRenderResult RenderPeer(
        PeerTemplateDefinition template, PeerTemplateBinding binding, string nodeName, string peerTitle,
        IReadOnlyDictionary<string, string> nodeVariables)
    {
        return RenderPeer(template, binding, nodeName, peerTitle, nodeVariables, null, null);
    }

    /// <summary>Renders a linked peer and optionally records both rendering passes.</summary>
    /// <param name="template">The applicable definition.</param>
    /// <param name="binding">The peer's parameter and source overrides.</param>
    /// <param name="nodeName">The peer's node.</param>
    /// <param name="peerTitle">The label used for diagnostics.</param>
    /// <param name="nodeVariables">The node's current variable values.</param>
    /// <param name="peerReplacements">Receives the template parameter substitutions.</param>
    /// <param name="nodeReplacements">Receives the node variable substitutions.</param>
    /// <returns>The deployable BGP declaration, or diagnostics.</returns>
    private static BirdVariableRenderResult RenderPeer(
        PeerTemplateDefinition template, PeerTemplateBinding binding, string nodeName, string peerTitle,
        IReadOnlyDictionary<string, string> nodeVariables, List<BirdTextReplacement>? peerReplacements,
        List<BirdTextReplacement>? nodeReplacements)
    {
        var merged = MergeSource(template, binding, null);
        if (merged.Text is not { } source)
        {
            return Failure(nodeName, peerTitle, merged.Conflicts.Count > 0
                ? merged.Conflicts.Select(static conflict => $"模板正文第 {conflict.BaseLine} 行的修改有冲突。")
                : ["Peer 正文缺少合并基准。"]);
        }

        var errors = new List<string>();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, defaultValue) in template.Variables)
        {
            var expression = binding.Overrides.TryGetValue(name, out var overridden) ? overridden : defaultValue;
            if (string.IsNullOrWhiteSpace(expression))
            {
                errors.Add($"变量“{name}”需要填写值。");
                continue;
            }

            var rendered = BirdVariableRenderer.Render(expression, nodeVariables);
            foreach (var issue in rendered.Issues)
            {
                errors.Add($"变量“{name}” · {issue.Message}");
            }

            if (rendered.Success && BirdVariableRenderer.DescribeValueProblem(name, rendered.Text) is { } problem)
            {
                errors.Add(problem);
            }

            if (rendered.Success)
            {
                values[name] = rendered.Text;
            }
        }

        var expanded = ExpandParameters(source, template.Variables, values, errors, peerReplacements);
        if (errors.Count > 0)
        {
            return Failure(nodeName, peerTitle, errors);
        }

        var result = BirdVariableRenderer.Render(expanded, nodeVariables, nodeReplacements);
        if (!result.Success)
        {
            return Failure(nodeName, peerTitle, result.Issues.Select(static issue => issue.Message));
        }

        ValidateDeclaration(result.Text, errors);
        if (errors.Count == 0 && BirdPeerConfigParser.Parse(result.Text).Peer is { } definition)
        {
            errors.AddRange(BirdPeerConfigValidator.Validate(definition, new BirdPeerValidationContext())
                .Where(static issue => issue.Severity == BirdPeerValidationSeverity.Error)
                .Select(static issue => issue.Message).Distinct(StringComparer.Ordinal));
        }

        return errors.Count == 0 ? result : Failure(nodeName, peerTitle, errors);
    }

    /// <summary>Finds rendered BGP names already in use by the node, excluding the block being edited.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The target node.</param>
    /// <param name="name">The BGP name to check.</param>
    /// <param name="excludedBlockId">The existing node block to exclude, if any.</param>
    /// <returns>Whether another block declares that protocol.</returns>
    public static bool HasPeerName(ProjectSnapshot snapshot, string nodeName, string name, string? excludedBlockId)
    {
        var nodeSet = snapshot.NodeBlocks[nodeName];
        var variables = BirdVariableRenderer.BuildValues(snapshot.Nodes[nodeName]);
        var nodeBlocks = nodeSet.Blocks.Where(block => block.Id != excludedBlockId);
        return snapshot.GlobalBlocks.Blocks.Concat(nodeBlocks).Any(block =>
        {
            var render = RenderBlock(snapshot, nodeName, block, variables);
            return render.Success && BirdConfigSyntaxChecker.Analyze(render.Text).Symbols.Any(symbol =>
                symbol.Kind == BirdSymbolKind.Protocol && symbol.Name.Trim('\'') == name.Trim('\''));
        });
    }

    /// <summary>Applies a template and all rebased bindings after validating the complete update.</summary>
    /// <param name="snapshot">The desktop project to update on success.</param>
    /// <param name="template">The proposed template.</param>
    /// <param name="resolutions">The user-selected text for conflicting regions, with null for deleted lines.</param>
    /// <returns>Errors and conflicts, or a successful update.</returns>
    public static PeerTemplateUpdate Save(
        ProjectSnapshot snapshot, PeerTemplateDefinition template, IReadOnlyDictionary<PeerConflictKey, string?>? resolutions = null)
    {
        template = template with { Content = template.Content.ReplaceLineEndings("\n") };
        var errors = ValidateTemplate(snapshot, template);
        if (errors.Count > 0)
        {
            return new(errors, []);
        }

        var conflicts = new List<PeerTemplateConflict>();
        var replacements = new List<(string NodeName, BirdBlockSet Set, int Index, BirdBlockDefinition Block, string Text)>();
        foreach (var (nodeName, set) in snapshot.NodeBlocks)
        {
            for (var index = 0; index < set.Blocks.Count; index++)
            {
                var block = set.Blocks[index];
                if (block.PeerTemplate is not { } binding || !BelongsTo(template, nodeName, binding))
                {
                    continue;
                }

                var choices = resolutions?.Where(entry => entry.Key.NodeName == nodeName && entry.Key.BlockId == block.Id)
                    .ToDictionary(static entry => entry.Key.Index, static entry => entry.Value);
                var merge = MergeSource(template, binding, choices);
                foreach (var conflict in merge.Conflicts)
                {
                    conflicts.Add(new(new PeerConflictKey(nodeName, block.Id, conflict.Index), block.Title, conflict));
                }

                if (merge.Text is not { } text)
                {
                    if (merge.Conflicts.Count == 0)
                    {
                        errors.Add($"{nodeName} / {block.Title} · Peer 正文缺少合并基准。");
                    }

                    continue;
                }

                var overrides = binding.Overrides.Where(entry => template.Variables.ContainsKey(entry.Key))
                    .ToDictionary(StringComparer.Ordinal);
                var updated = WithBinding(block, CreateBinding(template, overrides, text));
                var render = RenderPeer(template, updated.PeerTemplate!, nodeName, block.Title,
                    BirdVariableRenderer.BuildValues(snapshot.Nodes[nodeName]));
                errors.AddRange(render.Issues.Select(static issue => issue.Message));
                if (render.Success)
                {
                    replacements.Add((nodeName, set, index, updated, render.Text));
                }
            }
        }

        if (errors.Count == 0 && conflicts.Count == 0)
        {
            foreach (var group in replacements.GroupBy(static item => item.NodeName, StringComparer.Ordinal))
            {
                var candidate = group.ToDictionary(static item => item.Block.Id, static item => item.Text, StringComparer.Ordinal);
                var untouched = snapshot.GlobalBlocks.Blocks.Concat(group.First().Set.Blocks
                    .Where(block => !candidate.ContainsKey(block.Id)));
                var variables = BirdVariableRenderer.BuildValues(snapshot.Nodes[group.Key]);
                var allNames = untouched.SelectMany(block =>
                {
                    var render = RenderBlock(snapshot, group.Key, block, variables);
                    return render.Success ? ProtocolNames(render.Text) : [];
                }).ToHashSet(StringComparer.Ordinal);

                foreach (var item in group)
                {
                    var name = ProtocolNames(item.Text).Single();
                    if (!allNames.Add(name))
                    {
                        errors.Add($"{group.Key} / {item.Block.Title} · 协议名称“{name}”重复。");
                    }
                }
            }
        }

        if (errors.Count == 0 && conflicts.Count == 0)
        {
            var index = snapshot.PeerTemplates.FindIndex(existing =>
                existing.Id == template.Id && existing.NodeName == template.NodeName);
            if (index >= 0)
            {
                snapshot.PeerTemplates[index] = template;
            }
            else
            {
                snapshot.PeerTemplates.Add(template);
            }

            foreach (var replacement in replacements)
            {
                replacement.Set.Blocks[replacement.Index] = replacement.Block;
            }
        }

        return new(errors, conflicts);
    }

    /// <summary>Checks whether a template can be deleted safely.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="template">The template being considered.</param>
    /// <returns>The node and peer labels of all references.</returns>
    public static IEnumerable<string> References(ProjectSnapshot snapshot, PeerTemplateDefinition template)
    {
        foreach (var (node, set) in snapshot.NodeBlocks)
        {
            foreach (var block in set.Blocks)
            {
                if (block.PeerTemplate is { } binding && BelongsTo(template, node, binding))
                {
                    yield return $"{node} / {block.Title}";
                }
            }
        }
    }

    /// <summary>Copies peer metadata with the supplied template binding.</summary>
    /// <param name="block">The source block.</param>
    /// <param name="binding">The replacement association.</param>
    /// <returns>The updated block.</returns>
    public static BirdBlockDefinition WithBinding(BirdBlockDefinition block, PeerTemplateBinding binding)
    {
        return new BirdBlockDefinition
        {
            Id = block.Id,
            Title = block.Title,
            Kind = block.Kind,
            Order = block.Order,
            Enabled = block.Enabled,
            ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
            PeerTemplate = binding
        };
    }

    /// <summary>Gets the symbolic source for display or editing.</summary>
    /// <param name="template">The current template.</param>
    /// <param name="binding">The peer binding.</param>
    /// <returns>The merged symbolic source, or null if it needs a conflict resolution.</returns>
    public static string? GetSource(PeerTemplateDefinition template, PeerTemplateBinding binding)
    {
        return MergeSource(template, binding, null).Text;
    }

    /// <summary>Determines whether the reference names this particular template and scope.</summary>
    /// <param name="template">The candidate.</param>
    /// <param name="nodeName">The peer's node.</param>
    /// <param name="binding">The peer's reference.</param>
    /// <returns>Whether the template matches.</returns>
    private static bool BelongsTo(PeerTemplateDefinition template, string nodeName, PeerTemplateBinding binding)
    {
        return binding.TemplateId == template.Id && (binding.TemplateScope switch
        {
            BirdBlockScope.Global => template.NodeName is null,
            BirdBlockScope.Node => template.NodeName == nodeName,
            _ => false
        });
    }

    /// <summary>Validates a definition independently of any particular node's values.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="template">The proposed definition.</param>
    /// <returns>The definition errors.</returns>
    private static List<string> ValidateTemplate(ProjectSnapshot snapshot, PeerTemplateDefinition template)
    {
        var errors = new List<string>();
        if (!PathRules.IsValidBlockId(template.Id) || string.IsNullOrWhiteSpace(template.Title))
        {
            errors.Add("请为 Peer 模板填写有效的名称和 ID。");
        }

        if (template.NodeName is { } nodeName && !snapshot.Nodes.ContainsKey(nodeName))
        {
            errors.Add($"项目中不存在模板所属的节点“{nodeName}”。");
        }

        foreach (var (name, value) in template.Variables)
        {
            if (!BirdVariableRenderer.IsValidName(name))
            {
                errors.Add($"变量名“{name}”无效。");
            }

            if (value is not null)
            {
                var masked = BirdVariableRenderer.MaskForSyntaxCheck(value);
                if (BirdVariableRenderer.DescribeValueProblem(name, masked) is { } problem)
                {
                    errors.Add(problem);
                }

                ExpandParameters(value, new Dictionary<string, string?>(), null, errors);
                foreach (var item in ReadPlaceholders(value))
                {
                    if (!BirdVariableRenderer.IsValidName(item.Name))
                    {
                        errors.Add($"变量“{name}”的默认值含无效的节点变量引用“{item.Name}”。");
                    }
                }
            }
        }

        ExpandParameters(template.Content, template.Variables, null, errors);
        ValidateDeclaration(BirdVariableRenderer.MaskForSyntaxCheck(template.Content), errors);
        return errors;
    }

    /// <summary>Ensures a source consists of a single named BGP declaration.</summary>
    /// <param name="text">The source, with placeholders rendered or masked.</param>
    /// <param name="errors">The error accumulator.</param>
    private static void ValidateDeclaration(string text, List<string> errors)
    {
        var syntax = BirdConfigSyntaxChecker.Analyze(text);
        errors.AddRange(syntax.Diagnostics.Where(static item => item.Severity == BirdSyntaxSeverity.Error)
            .Select(static item => $"第 {item.Line} 行：{item.Message}"));
        var tokens = syntax.Tokens.Where(static token => !token.IsTrivia).ToArray();
        var firstBrace = Array.FindIndex(tokens, static token => token.Text == "{");
        var depth = 0;
        var close = -1;
        for (var index = firstBrace; index >= 0 && index < tokens.Length; index++)
        {
            if (tokens[index].Text == "{")
            {
                depth++;
            }
            else if (tokens[index].Text == "}" && --depth == 0)
            {
                close = index;
                break;
            }
        }

        var validHeader = firstBrace == 3 || (firstBrace == 5 && tokens[3].Text == "from");
        if (tokens.Length < 5 || !validHeader || close != tokens.Length - 1 ||
            tokens[0].Text != "protocol" || tokens[1].Text != "bgp" ||
            !syntax.Symbols.Any(static symbol => symbol.Kind == BirdSymbolKind.Protocol))
        {
            errors.Add("Peer 正文必须是一个有名称的 protocol bgp 声明。");
        }
    }

    /// <summary>Reads protocol identifiers from rendered configuration.</summary>
    /// <param name="source">The rendered BIRD text.</param>
    /// <returns>The unquoted protocol names.</returns>
    private static IEnumerable<string> ProtocolNames(string source)
    {
        return BirdConfigSyntaxChecker.Analyze(source).Symbols
            .Where(static symbol => symbol.Kind == BirdSymbolKind.Protocol)
            .Select(static symbol => symbol.Name.Trim('\''));
    }

    /// <summary>Merges symbolic changes with the template's current source.</summary>
    /// <param name="template">The current or proposed template.</param>
    /// <param name="binding">The existing binding.</param>
    /// <param name="resolutions">User-selected resolutions for any conflicts.</param>
    /// <returns>The merged text or unresolved regions.</returns>
    private static PeerSourceMergeResult MergeSource(
        PeerTemplateDefinition template, PeerTemplateBinding binding, IReadOnlyDictionary<int, string?>? resolutions)
    {
        if (binding.EditedContent is not { } peer)
        {
            return new(template.Content, []);
        }

        return binding.BaseContent is { } baseline
            ? PeerTemplateMerge.Merge(baseline, template.Content, peer, resolutions)
            : new(null, []);
    }

    /// <summary>Replaces peer parameters and leaves node placeholders available for the existing renderer.</summary>
    /// <param name="source">The symbolic source.</param>
    /// <param name="declarations">The declared template parameters.</param>
    /// <param name="values">The resolved values, or null for declaration validation only.</param>
    /// <param name="errors">The error accumulator.</param>
    /// <param name="replacements">Receives the substituted spans when an editor location is requested.</param>
    /// <returns>The partially expanded source.</returns>
    private static string ExpandParameters(
        string source, Dictionary<string, string?> declarations,
        Dictionary<string, string>? values, List<string> errors, List<BirdTextReplacement>? replacements = null)
    {
        var output = new StringBuilder(source.Length);
        var position = 0;
        foreach (var (start, end, name) in ReadPlaceholders(source))
        {
            if (!name.StartsWith(PeerPrefix, StringComparison.Ordinal))
            {
                if (!BirdVariableRenderer.IsValidName(name))
                {
                    errors.Add($"节点变量占位符“{name}”无效。");
                }

                continue;
            }

            var parameter = name[PeerPrefix.Length..];
            if (!declarations.ContainsKey(parameter))
            {
                errors.Add($"Peer 变量“{parameter}”未在模板中定义。");
                continue;
            }

            if (values?.TryGetValue(parameter, out var value) == true)
            {
                output.Append(source.AsSpan(position, start - position));
                replacements?.Add(new BirdTextReplacement(start, end - start, output.Length, value.Length));
                output.Append(value);
                position = end;
            }
        }

        return output.Append(source.AsSpan(position)).ToString();
    }

    /// <summary>Enumerates the placeholder ranges recognized by the node-variable scanner.</summary>
    /// <param name="source">The symbolic text.</param>
    /// <returns>The ordered ranges and trimmed names.</returns>
    private static IEnumerable<(int Start, int End, string Name)> ReadPlaceholders(string source)
    {
        for (var start = source.IndexOf("{{", StringComparison.Ordinal); start >= 0;
            start = source.IndexOf("{{", start + 2, StringComparison.Ordinal))
        {
            if (BirdVariableRenderer.TryReadPlaceholder(source, start, out var end, out var name))
            {
                yield return (start, end, name.Trim(' ', '\t'));
                start = end - 2;
            }
        }
    }

    /// <summary>Formats rendering diagnostics with the owning peer's identity.</summary>
    /// <param name="node">The peer's node.</param>
    /// <param name="peer">The peer's label.</param>
    /// <param name="errors">The messages to contextualize.</param>
    /// <returns>A failed rendering result.</returns>
    private static BirdVariableRenderResult Failure(string node, string peer, IEnumerable<string> errors)
    {
        return new BirdVariableRenderResult
        {
            Issues = errors.Select(error => new BirdVariableIssue { Message = $"{node} / {peer} · {error}" }).ToArray()
        };
    }
}
