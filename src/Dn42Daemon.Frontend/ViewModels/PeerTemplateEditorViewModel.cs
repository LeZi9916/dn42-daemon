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

/// <summary>Edits a template and stages conflict choices until the entire update succeeds.</summary>
public sealed partial class PeerTemplateEditorViewModel : PeerTemplateDialogViewModel
{
    /// <summary>The project in which the template is defined.</summary>
    private readonly ProjectSnapshot _snapshot;

    /// <summary>The stable identifier and owning scope.</summary>
    private readonly PeerTemplateDefinition _definition;

    /// <summary>Notifies the owning workspace after a successful update.</summary>
    private readonly Action _onSaved;

    /// <summary>Stores resolved regions while the user addresses the remaining errors.</summary>
    private readonly Dictionary<PeerConflictKey, string?> _resolutions = [];

    /// <summary>The editable display title.</summary>
    [ObservableProperty]
    private string _title;

    /// <summary>The symbolic template source.</summary>
    [ObservableProperty]
    private string _content;

    /// <summary>The validation errors or pending resolution instructions.</summary>
    [ObservableProperty]
    private string _status = string.Empty;

    /// <summary>Loads a template into an independent draft.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="definition">The catalog entry or proposed new template.</param>
    /// <param name="onSaved">The callback used to refresh the project after saving.</param>
    public PeerTemplateEditorViewModel(ProjectSnapshot snapshot, PeerTemplateDefinition definition, Action onSaved)
    {
        _snapshot = snapshot;
        _definition = definition;
        _onSaved = onSaved;
        _title = definition.Title;
        _content = definition.Content;
        foreach (var (name, value) in definition.Variables)
        {
            Variables.Add(new PeerTemplateVariableRow(Variables)
            {
                Name = name,
                HasDefault = value is not null,
                DefaultValue = value ?? string.Empty
            });
        }
    }

    /// <summary>Gets the template's owning scope.</summary>
    public string ScopeLabel => _definition.NodeName is { } node ? $"节点 · {node}" : "项目共享";

    /// <summary>Gets the editable parameter declarations.</summary>
    public ObservableCollection<PeerTemplateVariableRow> Variables { get; } = [];

    /// <summary>Gets the conflicts returned by the most recent save attempt.</summary>
    public ObservableCollection<PeerTemplateConflictRow> Conflicts { get; } = [];

    /// <summary>Adds a parameter declaration.</summary>
    [RelayCommand]
    private void AddVariable()
    {
        Variables.Add(new PeerTemplateVariableRow(Variables));
    }

    /// <summary>Clears choices when they no longer correspond to the proposed source.</summary>
    /// <param name="value">The edited symbolic source.</param>
    partial void OnContentChanged(string value)
    {
        Conflicts.Clear();
        _resolutions.Clear();
        Status = string.Empty;
    }

    /// <summary>Validates and commits the template and all affected peers as one change.</summary>
    [RelayCommand]
    private void Save()
    {
        foreach (var row in Conflicts)
        {
            if (row.IsResolved)
            {
                _resolutions[row.Key] = row.Resolution;
            }
        }

        var variables = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var row in Variables)
        {
            if (!variables.TryAdd(row.Name.Trim(), row.HasDefault ? row.DefaultValue.Trim() : null))
            {
                Status = $"变量“{row.Name}”重复。";
                return;
            }
        }

        var update = PeerTemplates.Save(_snapshot, _definition with
        {
            Title = Title.Trim(),
            Content = Content,
            Variables = variables
        }, _resolutions);
        Conflicts.Clear();
        foreach (var conflict in update.Conflicts)
        {
            Conflicts.Add(new PeerTemplateConflictRow(conflict));
        }

        if (!update.Success)
        {
            var errors = update.Errors.AsEnumerable();
            if (update.Conflicts.Count > 0)
            {
                errors = errors.Append("请逐段解决正文冲突，再保存模板。");
            }

            Status = string.Join(Environment.NewLine, errors);
            return;
        }

        _onSaved();
        Accept();
    }
}
