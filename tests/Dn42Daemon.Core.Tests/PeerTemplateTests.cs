using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>Exercises the complete lifecycle of project-authored Peer templates.</summary>
public sealed class PeerTemplateTests
{
    /// <summary>Models the shared route policy with a parameter reused in both channels and the neighbor statement.</summary>
    private const string Dn42Source = """
        protocol bgp DN42_{{peer.REMOTE_AS}}_CN_v6 from dnpeers {
            neighbor {{peer.REMOTE_IP}} % '{{peer.LINK_INTERFACE}}' as {{peer.REMOTE_AS}};

            ipv4 {
                import where dn42_route_default_import({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
                export where dn42_route_default_export({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
            };

            ipv6 {
                import where dn42_route_default_import({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
                export where dn42_route_default_export({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
            };
        }
        """;

    /// <summary>Resolves overrides and node defaults while filling all six occurrences of the peer ASN.</summary>
    [Fact]
    public void ResolvesDn42SourceWithBothScopesOfVariables()
    {
        var snapshot = CreateProject();
        var template = CreateTemplate();
        var binding = CreateBinding(template);
        var block = AddPeer(snapshot, "cn1", binding);
        Assert.True(PeerTemplates.Save(snapshot, template).Success);

        var first = Render(snapshot, "cn1", block);
        Assert.True(first.Success, string.Join("; ", first.Issues.Select(static issue => issue.Message)));
        Assert.Contains("DN42_4242420028_CN_v6 from dnpeers", first.Text, StringComparison.Ordinal);
        Assert.Contains("neighbor fe80::28 % '0028-cn-can' as 4242420028;", first.Text, StringComparison.Ordinal);
        Assert.Equal(6, first.Text.Split("4242420028", StringSplitOptions.None).Length - 1);
        Assert.Equal(4, first.Text.Split("(2, 100, 34, NODE_REGION, NODE_COUNTRY,", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("{{", first.Text, StringComparison.Ordinal);

        var second = Render(snapshot, "cn2", block);
        Assert.Contains("(2, 200, 34", second.Text, StringComparison.Ordinal);
        var changedBinding = binding with
        {
            Overrides = new(binding.Overrides, StringComparer.Ordinal)
            {
                ["REMOTE_AS"] = "{{ALT_AS}}",
                ["POLICY_ARG3"] = "45"
            }
        };
        var changedBlock = PeerTemplates.WithBinding(block, changedBinding);
        var changed = Render(snapshot, "cn2", changedBlock);
        Assert.Contains("DN42_4242420029_CN_v6", changed.Text, StringComparison.Ordinal);
        Assert.Contains("(2, 200, 45", changed.Text, StringComparison.Ordinal);
    }

    /// <summary>Reverses both variable passes and points errors inside substitutions at the placeholder.</summary>
    [Fact]
    public void MapsColumnsThroughNodeAndPeerSubstitutions()
    {
        var snapshot = CreateProject();
        var baseline = CreateTemplate();
        var template = baseline with
        {
            Content = baseline.Content.Replace(" from dnpeers", "_{{NODE_NAME}} from dnpeers", StringComparison.Ordinal)
        };
        Assert.True(PeerTemplates.Save(snapshot, template).Success);
        var block = AddPeer(snapshot, "cn1", CreateBinding(template));
        var rendered = Render(snapshot, "cn1", block);
        Assert.True(rendered.Success);

        var renderedColumn = rendered.Text.IndexOf("from dnpeers", StringComparison.Ordinal) + 1;
        var sourceColumn = template.Content.IndexOf("from dnpeers", StringComparison.Ordinal) + 1;
        Assert.Equal(sourceColumn, PeerTemplates.FindEditorColumn(snapshot, "cn1", block, 1, renderedColumn));

        var insideParameter = rendered.Text.IndexOf("4242420028", StringComparison.Ordinal) + 3;
        var placeholderColumn = template.Content.IndexOf("{{peer.REMOTE_AS}}", StringComparison.Ordinal) + 1;
        Assert.Equal(placeholderColumn, PeerTemplates.FindEditorColumn(snapshot, "cn1", block, 1, insideParameter));
        Assert.Null(PeerTemplates.FindEditorColumn(snapshot, "cn1", block, 1, int.MaxValue));
    }

    /// <summary>Resolves equal IDs in the declared scope and lists only the current node's private templates.</summary>
    [Fact]
    public void ResolvesSharedAndNodeTemplatesIndependently()
    {
        var snapshot = CreateProject();
        var shared = CreateTemplate();
        var local = shared with { NodeName = "cn1", Title = "Private policy" };
        Assert.True(PeerTemplates.Save(snapshot, shared).Success);
        Assert.True(PeerTemplates.Save(snapshot, local).Success);
        Assert.Equal(2, PeerTemplates.Available(snapshot, "cn1").Count());
        Assert.Null(Assert.Single(PeerTemplates.Available(snapshot, "cn2")).NodeName);
        Assert.Null(PeerTemplates.Find(snapshot, "cn2", CreateBinding(local)));
        Assert.Equal(local.Title, PeerTemplates.Find(snapshot, "cn1", CreateBinding(local))!.Title);
        Assert.Equal(shared.Title, PeerTemplates.Find(snapshot, "cn1", CreateBinding(shared))!.Title);
    }

    /// <summary>Round trips the optional catalog alongside a previously saved plain block.</summary>
    [Fact]
    public void StoresTemplateAndLinkWithoutCreatingAGeneratedSourceFile()
    {
        var root = Directory.CreateTempSubdirectory("dn42-peer-template-").FullName;
        try
        {
            var snapshot = CreateProject();
            snapshot.NodeBlocks["cn1"].Blocks.Add(new BirdBlockDefinition
            {
                Id = "plain",
                Title = "Plain",
                Kind = BirdBlockKind.Raw,
                Content = "# kept verbatim\n"
            });
            ProjectStore.Save(root, snapshot);
            var legacy = ProjectStore.Load(root);
            Assert.Empty(legacy.PeerTemplates);
            var template = CreateTemplate();
            Assert.True(PeerTemplates.Save(legacy, template).Success);
            var source = template.Content.Replace("neighbor", "# peer note\n    neighbor", StringComparison.Ordinal);
            var binding = PeerTemplates.CreateBinding(template, CreateBinding(template).Overrides, source);
            var block = AddPeer(legacy, "cn1", binding);
            ProjectStore.Save(root, legacy);
            var reloaded = ProjectStore.Load(root);

            var entry = Assert.Single(reloaded.PeerTemplates);
            Assert.Equal(template.Content, entry.Content);
            Assert.Null(entry.Variables["REMOTE_AS"]);
            Assert.Equal("{{NODE_MIN_BANDWIDTH}}", entry.Variables["MIN_BANDWIDTH"]);
            var peer = Assert.Single(reloaded.NodeBlocks["cn1"].Blocks, item => item.PeerTemplate is not null);
            Assert.Equal(block.Title, peer.Title);
            Assert.Equal(source, peer.PeerTemplate!.EditedContent);
            Assert.Equal(template.Content, peer.PeerTemplate.BaseContent);
            Assert.Contains("# peer note", Render(reloaded, "cn1", peer).Text, StringComparison.Ordinal);
            Assert.False(File.Exists(ProjectPaths.GetBlockContentPath(root, BirdBlockScope.Node, "cn1", peer.Id)));
            Assert.Equal("# kept verbatim\n", reloaded.NodeBlocks["cn1"].Blocks.Single(item => item.Id == "plain").Content);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Keeps independent edits and deduplicates identical insertions and replacements.</summary>
    /// <param name="original">The common source.</param>
    /// <param name="template">The template edit.</param>
    /// <param name="peer">The peer edit.</param>
    /// <param name="expected">The expected merge result.</param>
    [Theory]
    [InlineData("a\nb\nc", "A\nb\nc", "a\nb\nC", "A\nb\nC")]
    [InlineData("a\nb\nc", "A\nx\nb\nc", "a\nx\nb\nC", "A\nx\nb\nC")]
    [InlineData("a\nb\nc\nd", "A\nb\nc\nD", "A\nb\nC\nd", "A\nb\nC\nD")]
    [InlineData("a\r\nb\r\nc\r\n", "A\nb\nc\n", "a\r\nb\r\nC\r\n", "A\nb\nC\n")]
    [InlineData("a\nb\nc", "a\nc", "a\nb\nx\nc", "a\nx\nc")]
    public void MergesIndependentAndIdenticalLineChanges(string original, string template, string peer, string expected)
    {
        var result = PeerTemplateMerge.Merge(original, template, peer, null);
        Assert.Empty(result.Conflicts);
        Assert.Equal(expected, result.Text);
    }

    /// <summary>Reports overlapping changes and applies an explicit per-region resolution.</summary>
    [Fact]
    public void ResolvesSameLineConflictAndPreservesOtherChanges()
    {
        var text = "header\na\nb\nc";
        var template = "HEADER\na\ntemplate\nc";
        var peer = "header\na\npeer\nC";
        var pending = PeerTemplateMerge.Merge(text, template, peer, null);
        Assert.Null(pending.Text);
        var conflict = Assert.Single(pending.Conflicts);
        Assert.Equal(3, conflict.BaseLine);
        Assert.Equal("template", conflict.TemplateText);
        Assert.Equal("peer", conflict.PeerText);
        var merged = PeerTemplateMerge.Merge(text, template, peer, new Dictionary<int, string?> { [conflict.Index] = "both" });
        Assert.Equal("HEADER\na\nboth\nC", merged.Text);
    }

    /// <summary>Applies compatible template edits and commits conflicting source resolutions atomically.</summary>
    [Fact]
    public void StagesConflictsBeforeReplacingTemplateAndBindings()
    {
        var snapshot = CreateProject();
        var template = CreateTemplate();
        Assert.True(PeerTemplates.Save(snapshot, template).Success);
        var peerContent = template.Content.Replace("    neighbor", "    # custom neighbor\n    neighbor", StringComparison.Ordinal);
        var source = PeerTemplates.CreateBinding(template, CreateBinding(template).Overrides, peerContent);
        var peer = AddPeer(snapshot, "cn1", source);
        var update = template with
        {
            Content = template.Content.Replace("    neighbor", "    # standard neighbor\n    neighbor", StringComparison.Ordinal)
        };

        var pending = PeerTemplates.Save(snapshot, update);
        var conflict = Assert.Single(pending.Conflicts);
        Assert.Empty(pending.Errors);
        Assert.Same(peer, Assert.Single(snapshot.NodeBlocks["cn1"].Blocks));
        Assert.Equal(template.Content, Assert.Single(snapshot.PeerTemplates).Content);

        var saved = PeerTemplates.Save(snapshot, update, new Dictionary<PeerConflictKey, string?>
        {
            [conflict.Key] = "# merged neighbor"
        });
        Assert.True(saved.Success);
        var revised = Assert.Single(snapshot.NodeBlocks["cn1"].Blocks);
        Assert.Contains("# merged neighbor", Render(snapshot, "cn1", revised).Text, StringComparison.Ordinal);
        Assert.Equal(update.Content, revised.PeerTemplate!.BaseContent);
    }

    /// <summary>Rejects missing defaults, unresolved references, and invalid generated bodies without partial updates.</summary>
    [Fact]
    public void RejectsInvalidTemplateChangesWithoutReplacingAnyPeer()
    {
        var snapshot = CreateProject();
        var template = CreateTemplate();
        AddPeer(snapshot, "cn1", CreateBinding(template));
        AddPeer(snapshot, "cn2", CreateBinding(template));
        Assert.True(PeerTemplates.Save(snapshot, template).Success);
        var first = Assert.Single(snapshot.NodeBlocks["cn1"].Blocks);
        var second = Assert.Single(snapshot.NodeBlocks["cn2"].Blocks);
        var invalid = template with
        {
            Variables = new(template.Variables, StringComparer.Ordinal)
            {
                ["MIN_BANDWIDTH"] = "{{ONLY_CN1}}",
                ["NEW_REQUIRED"] = null
            }
        };
        var result = PeerTemplates.Save(snapshot, invalid);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, static error => error.Contains("cn1 / dn42 · 变量“NEW_REQUIRED”", StringComparison.Ordinal));
        Assert.Contains(result.Errors, static error => error.Contains("cn2 / dn42 · 变量“MIN_BANDWIDTH”", StringComparison.Ordinal));
        Assert.Same(first, Assert.Single(snapshot.NodeBlocks["cn1"].Blocks));
        Assert.Same(second, Assert.Single(snapshot.NodeBlocks["cn2"].Blocks));
        Assert.False(Assert.Single(snapshot.PeerTemplates).Variables.ContainsKey("NEW_REQUIRED"));
    }

    /// <summary>Prunes the override for a removed unused parameter while remaining peer settings stay intact.</summary>
    [Fact]
    public void RemovesUnusedOverridesWhenTemplateDropsADeclaration()
    {
        var snapshot = CreateProject();
        var template = CreateTemplate();
        template.Variables["LEGACY"] = "1";
        var binding = CreateBinding(template);
        binding.Overrides["LEGACY"] = "2";
        AddPeer(snapshot, "cn1", binding);
        Assert.True(PeerTemplates.Save(snapshot, template).Success);
        var replacement = template with { Variables = new(template.Variables, StringComparer.Ordinal) };
        replacement.Variables.Remove("LEGACY");
        Assert.True(PeerTemplates.Save(snapshot, replacement).Success);
        var block = Assert.Single(snapshot.NodeBlocks["cn1"].Blocks);
        Assert.False(block.PeerTemplate!.Overrides.ContainsKey("LEGACY"));
        Assert.Equal("4242420028", block.PeerTemplate.Overrides["REMOTE_AS"]);
        Assert.Single(PeerTemplates.References(snapshot, replacement));
    }

    /// <summary>Rejects removal of a variable still referenced by a peer's edited source.</summary>
    [Fact]
    public void RemovingVariableUsedByAnEditedPeerKeepsTheSavedTemplate()
    {
        var snapshot = CreateProject();
        var template = CreateTemplate();
        template.Variables["PEER_LABEL"] = "example";
        Assert.True(PeerTemplates.Save(snapshot, template).Success);
        var edited = template.Content.Replace("    neighbor", "    # {{peer.PEER_LABEL}}\n    neighbor",
            StringComparison.Ordinal);
        var block = AddPeer(snapshot, "cn1", PeerTemplates.CreateBinding(template, CreateBinding(template).Overrides, edited));
        var replacement = template with { Variables = new(template.Variables, StringComparer.Ordinal) };
        replacement.Variables.Remove("PEER_LABEL");

        var result = PeerTemplates.Save(snapshot, replacement);

        Assert.False(result.Success);
        Assert.Contains(result.Errors, static error => error.Contains("cn1 / dn42 · Peer 变量“PEER_LABEL”", StringComparison.Ordinal));
        Assert.Same(block, Assert.Single(snapshot.NodeBlocks["cn1"].Blocks));
        Assert.Equal("example", Assert.Single(snapshot.PeerTemplates).Variables["PEER_LABEL"]);
    }

    /// <summary>Creates two nodes with different bandwidth values.</summary>
    /// <returns>The in-memory desktop project.</returns>
    private static ProjectSnapshot CreateProject()
    {
        return new ProjectSnapshot
        {
            Project = new ProjectDefinition { Name = "test", Nodes = ["cn1", "cn2"] },
            GlobalBlocks = new(),
            NodeBlocks = new(StringComparer.Ordinal) { ["cn1"] = new(), ["cn2"] = new() },
            Nodes = new(StringComparer.Ordinal)
            {
                ["cn1"] = new() { Name = "cn1", Variables = new() { ["NODE_MIN_BANDWIDTH"] = "100", ["ONLY_CN1"] = "10" } },
                ["cn2"] = new() { Name = "cn2", Variables = new() { ["NODE_MIN_BANDWIDTH"] = "200", ["ALT_AS"] = "4242420029" } }
            }
        };
    }

    /// <summary>Creates the shared template used across test scenarios.</summary>
    /// <returns>The parameterized definition.</returns>
    private static PeerTemplateDefinition CreateTemplate()
    {
        return new PeerTemplateDefinition
        {
            Id = "dn42-peer",
            Title = "DN42 policy",
            Content = Dn42Source.ReplaceLineEndings("\n"),
            Variables = new(StringComparer.Ordinal)
            {
                ["REMOTE_AS"] = null,
                ["REMOTE_IP"] = null,
                ["LINK_INTERFACE"] = null,
                ["POLICY_ARG1"] = "2",
                ["POLICY_ARG3"] = "34",
                ["MIN_BANDWIDTH"] = "{{NODE_MIN_BANDWIDTH}}"
            }
        };
    }

    /// <summary>Creates the typical peer parameters using template defaults for policy.</summary>
    /// <param name="template">The template to use.</param>
    /// <returns>The resulting template association.</returns>
    private static PeerTemplateBinding CreateBinding(PeerTemplateDefinition template)
    {
        return PeerTemplates.CreateBinding(template,
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["REMOTE_AS"] = "4242420028",
                ["REMOTE_IP"] = "fe80::28",
                ["LINK_INTERFACE"] = "0028-cn-can"
            }, template.Content);
    }

    /// <summary>Adds a linked peer to a test node.</summary>
    /// <param name="snapshot">The project to edit.</param>
    /// <param name="node">The node that owns the peer.</param>
    /// <param name="binding">The new binding.</param>
    /// <returns>The original block instance.</returns>
    private static BirdBlockDefinition AddPeer(ProjectSnapshot snapshot, string node, PeerTemplateBinding binding)
    {
        var block = new BirdBlockDefinition { Id = "peer", Title = "dn42", Kind = BirdBlockKind.Peer, PeerTemplate = binding };
        snapshot.NodeBlocks[node].Blocks.Add(block);
        return block;
    }

    /// <summary>Renders a peer using the node's saved variables.</summary>
    /// <param name="snapshot">The project containing the templates.</param>
    /// <param name="node">The target node.</param>
    /// <param name="block">The block to render.</param>
    /// <returns>The rendered result.</returns>
    private static BirdVariableRenderResult Render(ProjectSnapshot snapshot, string node, BirdBlockDefinition block)
    {
        return PeerTemplates.RenderBlock(snapshot, node, block, BirdVariableRenderer.BuildValues(snapshot.Nodes[node]));
    }
}
