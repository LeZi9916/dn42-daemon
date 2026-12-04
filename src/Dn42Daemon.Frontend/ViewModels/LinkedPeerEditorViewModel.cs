using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Identifies a selectable template or the ordinary Peer entry point.</summary>
/// <param name="Definition">The catalog entry, or null for a blank peer.</param>
/// <param name="Label">The label and scope visible in the chooser.</param>
public sealed record PeerTemplateChoice(PeerTemplateDefinition? Definition, string Label)
{
    /// <summary>Gets whether the template is available on only one node.</summary>
    public bool IsNodeSpecific => Definition?.NodeName is not null;

    /// <summary>Creates a choice with its owning scope visible.</summary>
    /// <param name="definition">The catalog entry.</param>
    /// <returns>A selectable template.</returns>
    public static PeerTemplateChoice From(PeerTemplateDefinition definition)
    {
        return new(definition, $"{definition.Title} · {definition.NodeName ?? "项目共享"}");
    }
}

/// <summary>Edits a linked peer's parameters and symbolic source before committing it.</summary>
public sealed partial class LinkedPeerEditorViewModel : PeerTemplateDialogViewModel
{
    /// <summary>The current project.</summary>
    private readonly ProjectSnapshot _snapshot;

    /// <summary>The owning node.</summary>
    private readonly string _nodeName;

    /// <summary>The block being edited, when updating an existing peer.</summary>
    private readonly BirdBlockDefinition? _block;

    /// <summary>The catalog choice referenced by the saved peer, if it is still available.</summary>
    private readonly PeerTemplateChoice? _originalTemplate;

    /// <summary>Preserves each visited template's form while editing an existing peer.</summary>
    private readonly Dictionary<PeerTemplateChoice, (string Content, LinkedPeerVariableRow[] Variables)> _templateDrafts = [];

    /// <summary>Applies a validated binding. A null binding selects the ordinary workflow.</summary>
    private readonly Func<PeerTemplateBinding?, string, bool, bool> _onSaved;

    /// <summary>Deletes the block after confirmation.</summary>
    private readonly Func<bool>? _onDeleted;

    /// <summary>Prevents redundant previews while the fields are reloaded.</summary>
    private bool _loading;

    /// <summary>The chosen template.</summary>
    [ObservableProperty]
    private PeerTemplateChoice? _selectedTemplate;

    /// <summary>The symbolic BGP source.</summary>
    [ObservableProperty]
    private string _content = string.Empty;

    /// <summary>The rendered preview.</summary>
    [ObservableProperty]
    private string _preview = string.Empty;

    /// <summary>The current validation issues.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssues))]
    private IReadOnlyList<BirdVariableIssue> _issues = [];

    /// <summary>Whether the block participates in deployment.</summary>
    [ObservableProperty]
    private bool _enabled = true;

    /// <summary>Whether peer deletion is awaiting confirmation.</summary>
    [ObservableProperty]
    private bool _confirmingDelete;

    /// <summary>Creates a draft for a new or existing linked peer.</summary>
    /// <param name="snapshot">The current project.</param>
    /// <param name="nodeName">The peer's target node.</param>
    /// <param name="block">The existing peer, if any.</param>
    /// <param name="onSaved">The callback for accepting the validated binding or the blank option.</param>
    /// <param name="onDeleted">The callback for deleting the existing peer.</param>
    public LinkedPeerEditorViewModel(
        ProjectSnapshot snapshot, string nodeName, BirdBlockDefinition? block,
        Func<PeerTemplateBinding?, string, bool, bool> onSaved, Func<bool>? onDeleted = null)
    {
        _snapshot = snapshot;
        _nodeName = nodeName;
        _block = block;
        _onSaved = onSaved;
        _onDeleted = onDeleted;
        _enabled = block?.Enabled ?? true;
        var choices = PeerTemplates.Available(snapshot, nodeName).Select(PeerTemplateChoice.From).ToArray();
        if (block?.PeerTemplate is { } binding && PeerTemplates.Find(snapshot, nodeName, binding) is { } template)
        {
            _originalTemplate = choices.FirstOrDefault(choice => ReferenceEquals(choice.Definition, template));
        }

        AvailableTemplates = block is null ? [new(null, "空白 Peer"), .. choices] : choices;
        SelectedTemplate = block is null ? AvailableTemplates[0] : _originalTemplate;
        if (SelectedTemplate is null)
        {
            UpdatePreview();
        }
    }

    /// <summary>Gets the templates visible in this dialog.</summary>
    public IReadOnlyList<PeerTemplateChoice> AvailableTemplates { get; }

    /// <summary>Gets the editable parameters for the chosen definition.</summary>
    public ObservableCollection<LinkedPeerVariableRow> Variables { get; } = [];

    /// <summary>Gets whether the dialog can switch between templates.</summary>
    public bool CanChooseTemplate => AvailableTemplates.Count > 1
        || (AvailableTemplates.Count == 1 && _originalTemplate is null);

    /// <summary>Gets the optional one-based line to focus in the Peer source when the editor opens.</summary>
    public int? InitialLine { get; init; }

    /// <summary>Gets the one-based editor column to focus on the initial line.</summary>
    public int InitialColumn { get; init; } = 1;

    /// <summary>Gets whether an existing block may be deleted.</summary>
    public bool CanDelete => _onDeleted is not null;

    /// <summary>Gets whether to show the template inputs.</summary>
    public bool HasTemplate => SelectedTemplate?.Definition is not null;

    /// <summary>Gets whether applying the draft will change the existing peer's association.</summary>
    public bool IsChangingTemplate => _block is not null && HasTemplate && SelectedTemplate != _originalTemplate;

    /// <summary>Gets whether the ordinary Peer option is selected.</summary>
    public bool IsBlankPeerSelected => SelectedTemplate is { Definition: null };

    /// <summary>Gets the action label for the selected type of peer.</summary>
    public string SaveLabel => IsBlankPeerSelected ? "创建并编辑 Peer" : "应用 Peer";

    /// <summary>Gets whether the accept button is available.</summary>
    public bool HasSelection => SelectedTemplate is not null;

    /// <summary>Gets whether the current draft has validation issues to show.</summary>
    public bool HasIssues => Issues.Count > 0;

    /// <summary>Loads the draft source and parameter rows for a selection.</summary>
    /// <param name="oldValue">The previously selected choice.</param>
    /// <param name="newValue">The user's selected template or blank option.</param>
    partial void OnSelectedTemplateChanged(PeerTemplateChoice? oldValue, PeerTemplateChoice? newValue)
    {
        _loading = true;
        try
        {
            if (_block is not null && oldValue?.Definition is not null)
            {
                _templateDrafts[oldValue] = (Content, [.. Variables]);
            }

            Variables.Clear();
            Content = string.Empty;
            if (newValue?.Definition is { } template)
            {
                LoadTemplateDraft(newValue, template, oldValue);
            }
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(HasTemplate));
        OnPropertyChanged(nameof(IsChangingTemplate));
        OnPropertyChanged(nameof(IsBlankPeerSelected));
        OnPropertyChanged(nameof(SaveLabel));
        OnPropertyChanged(nameof(HasSelection));
        UpdatePreview();
    }

    /// <summary>Restores a visited form or starts a draft from the selected template.</summary>
    /// <param name="choice">The choice for the selected template.</param>
    /// <param name="template">The selected template definition.</param>
    /// <param name="previousChoice">The choice to copy matching variable overrides from.</param>
    private void LoadTemplateDraft(
        PeerTemplateChoice choice, PeerTemplateDefinition template, PeerTemplateChoice? previousChoice)
    {
        if (_templateDrafts.TryGetValue(choice, out var draft))
        {
            foreach (var row in draft.Variables)
            {
                Variables.Add(row);
            }

            Content = draft.Content;
            return;
        }

        var binding = _block?.PeerTemplate;
        var overrides = previousChoice is not null && _templateDrafts.TryGetValue(previousChoice, out var previous)
            ? CollectOverrides(previous.Variables.Where(static row => !row.IsMissing))
            : binding?.Overrides;

        foreach (var (name, fallback) in template.Variables)
        {
            Variables.Add(new LinkedPeerVariableRow(name, fallback, overrides?.GetValueOrDefault(name), UpdatePreview));
        }

        Content = choice == _originalTemplate && binding is not null
            ? PeerTemplates.GetSource(template, binding) ?? binding.EditedContent ?? template.Content
            : template.Content;
    }

    /// <summary>Refreshes the preview when the symbolic source changes.</summary>
    /// <param name="value">The updated source.</param>
    partial void OnContentChanged(string value)
    {
        UpdatePreview();
    }

    /// <summary>Restores the entire template's source while keeping variable overrides.</summary>
    [RelayCommand]
    private void ResetSource()
    {
        if (SelectedTemplate?.Definition is { } template)
        {
            Content = template.Content;
        }
    }

    /// <summary>Applies the peer if the current draft validates.</summary>
    [RelayCommand]
    private void Save()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        if (SelectedTemplate.Definition is not { } template)
        {
            if (_block is null && _onSaved(null, string.Empty, Enabled))
            {
                Accept();
            }
            else
            {
                Issues = [new BirdVariableIssue { Message = "无法创建 Peer，请确认当前项目和节点。" }];
            }

            return;
        }

        var binding = BuildBinding(template);
        if (!TryPreview(template, binding, out var name))
        {
            return;
        }

        if (PeerTemplates.HasPeerName(_snapshot, _nodeName, name, _block?.Id))
        {
            Issues = [new BirdVariableIssue { Message = $"{_nodeName} · 协议名称“{name}”已在使用。" }];
            return;
        }

        if (_onSaved(binding, name, Enabled))
        {
            Accept();
        }
        else
        {
            Issues = [new BirdVariableIssue { Message = "项目或节点已变化，无法保存该 Peer。" }];
        }
    }

    /// <summary>Requests confirmation before deleting the peer.</summary>
    [RelayCommand]
    private void RequestDelete()
    {
        ConfirmingDelete = true;
    }

    /// <summary>Returns to editing the peer.</summary>
    [RelayCommand]
    private void CancelDelete()
    {
        ConfirmingDelete = false;
    }

    /// <summary>Deletes the peer after the user confirms.</summary>
    [RelayCommand]
    private void Delete()
    {
        if (ConfirmingDelete && _onDeleted?.Invoke() == true)
        {
            Accept();
        }
    }

    /// <summary>Renders the current draft using the target node.</summary>
    private void UpdatePreview()
    {
        if (_loading)
        {
            return;
        }

        if (SelectedTemplate?.Definition is { } template)
        {
            TryPreview(template, BuildBinding(template), out _);
        }
        else
        {
            Preview = string.Empty;
            Issues = _block is null
                ? []
                : [new BirdVariableIssue
                {
                    Message = CanChooseTemplate ? "请选择此 Peer 要关联的模板。" : "找不到关联的 Peer 模板。"
                }];
        }
    }

    /// <summary>Builds a binding containing only enabled overrides.</summary>
    /// <param name="template">The selected definition.</param>
    /// <returns>The prospective binding.</returns>
    private PeerTemplateBinding BuildBinding(PeerTemplateDefinition template)
    {
        return PeerTemplates.CreateBinding(template, CollectOverrides(Variables), Content);
    }

    /// <summary>Collects the explicit values for the supplied variable rows.</summary>
    /// <param name="rows">The variable rows to read.</param>
    /// <returns>The overrides keyed by variable name.</returns>
    private static Dictionary<string, string> CollectOverrides(IEnumerable<LinkedPeerVariableRow> rows)
    {
        return rows.Where(static row => row.IsOverridden)
            .ToDictionary(static row => row.Name, static row => row.Value.Trim(), StringComparer.Ordinal);
    }

    /// <summary>Validates the rendered declaration.</summary>
    /// <param name="template">The chosen definition.</param>
    /// <param name="binding">The prospective peer binding.</param>
    /// <param name="name">The rendered protocol name.</param>
    /// <returns>Whether the draft can be saved.</returns>
    private bool TryPreview(PeerTemplateDefinition template, PeerTemplateBinding binding, out string name)
    {
        var variables = BirdVariableRenderer.BuildValues(_snapshot.Nodes[_nodeName]);
        var result = PeerTemplates.RenderPeer(template, binding, _nodeName, _block?.Title ?? template.Title, variables);
        Preview = result.Text;
        Issues = result.Issues;
        name = string.Empty;
        if (!result.Success)
        {
            return false;
        }

        name = BirdConfigSyntaxChecker.Analyze(result.Text).Symbols
            .First(static symbol => symbol.Kind == BirdSymbolKind.Protocol).Name.Trim('\'');
        return true;
    }
}

/// <summary>Tracks an optional override and the template default it replaces.</summary>
public sealed partial class LinkedPeerVariableRow : ObservableObject
{
    /// <summary>Notifies the editor of a changed override.</summary>
    private readonly Action _onChanged;

    /// <summary>The override expression or value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMissing))]
    private string _value;

    /// <summary>Whether this peer uses an explicit value.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMissing))]
    private bool _isOverridden;

    /// <summary>Creates a draft parameter.</summary>
    /// <param name="name">The declared variable name.</param>
    /// <param name="fallback">The template default, if supplied.</param>
    /// <param name="value">The stored override, if supplied.</param>
    /// <param name="onChanged">Refreshes the peer's generated preview.</param>
    public LinkedPeerVariableRow(string name, string? fallback, string? value, Action onChanged)
    {
        Name = name;
        IsRequired = string.IsNullOrWhiteSpace(fallback);
        DefaultValue = IsRequired ? "必填" : fallback!;
        _value = value ?? string.Empty;
        _isOverridden = value is not null || IsRequired;
        _onChanged = onChanged;
    }

    /// <summary>Gets the template variable name.</summary>
    public string Name { get; }

    /// <summary>Gets the template default or required status.</summary>
    public string DefaultValue { get; }

    /// <summary>Gets whether the template supplies no usable default.</summary>
    public bool IsRequired { get; }

    /// <summary>Gets whether the effective value is empty or whitespace.</summary>
    public bool IsMissing => IsOverridden ? string.IsNullOrWhiteSpace(Value) : IsRequired;

    /// <summary>Refreshes the preview on text changes.</summary>
    /// <param name="value">The new draft value.</param>
    partial void OnValueChanged(string value)
    {
        _onChanged();
    }

    /// <summary>Refreshes the preview when the override is enabled or reset.</summary>
    /// <param name="value">Whether the override is enabled.</param>
    partial void OnIsOverriddenChanged(bool value)
    {
        _onChanged();
    }
}
