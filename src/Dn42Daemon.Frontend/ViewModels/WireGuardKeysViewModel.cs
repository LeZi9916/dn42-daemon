using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Security.Cryptography;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Manages the project's WireGuard keys and tunnel assignments for one node.</summary>
public sealed partial class WireGuardKeysViewModel : ObservableObject
{
    /// <summary>The project that provides the current node's tunnel references.</summary>
    private readonly ProjectSnapshot _project;

    /// <summary>The node whose keys and compatible references the dialog shows.</summary>
    private readonly string? _activeNodeName;

    /// <summary>The persisted key store for this project.</summary>
    private readonly ProjectWireGuardKeys _store;

    /// <summary>The confirmation dialog service.</summary>
    private readonly IDialogService _dialogs;

    /// <summary>The key selected for inspection and assignment.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(DeleteCommand))]
    private WireGuardKeyRow? _selectedKey;

    /// <summary>The name for a generated or imported key.</summary>
    [ObservableProperty]
    private string _newKeyName = string.Empty;

    /// <summary>The transient value being imported.</summary>
    [ObservableProperty]
    private string _importValue = string.Empty;

    /// <summary>The search term for the target tunnel names or IDs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(VisibleTargets))]
    private string? _tunnelSearchText;

    /// <summary>Feedback from the last key management action.</summary>
    [ObservableProperty]
    private string _feedback = string.Empty;

    /// <summary>Whether the feedback describes a failed action.</summary>
    [ObservableProperty]
    private bool _hasError;

    /// <summary>Loads key metadata for the current project.</summary>
    /// <param name="project">The loaded project and its node configurations.</param>
    /// <param name="store">The project's key store.</param>
    /// <param name="dialogs">The service used to confirm deletion.</param>
    /// <param name="activeNodeName">The active node whose keys and assignments are managed here.</param>
    internal WireGuardKeysViewModel(ProjectSnapshot project, ProjectWireGuardKeys store, IDialogService dialogs, string? activeNodeName)
    {
        _project = project;
        _activeNodeName = activeNodeName is not null && project.Nodes.ContainsKey(activeNodeName) ? activeNodeName : null;
        _store = store;
        _dialogs = dialogs;
        NodeScopeLabel = _activeNodeName is null ? "请先选择节点。" : $"当前节点 · {_activeNodeName}";
        Run(() => ReloadKeys(null));
    }

    /// <summary>Gets the node scope shown in the dialog.</summary>
    public string NodeScopeLabel { get; }

    /// <summary>Gets the active node's keys and the project's unassigned preshared keys.</summary>
    public ObservableCollection<WireGuardKeyRow> Keys { get; } = [];

    /// <summary>Gets all compatible target references on the active node for the selected key.</summary>
    public ObservableCollection<WireGuardKeyTargetRow> Targets { get; } = [];

    /// <summary>Gets the compatible target references with a matching tunnel name or ID.</summary>
    public IEnumerable<WireGuardKeyTargetRow> VisibleTargets
    {
        get
        {
            var query = TunnelSearchText?.Trim();
            if (string.IsNullOrEmpty(query))
            {
                return Targets;
            }

            Func<string, bool> matches = query.AsSpan().IndexOfAny('*', '?') >= 0
                ? value => FileSystemName.MatchesSimpleExpression(query, value, ignoreCase: true)
                : value => value.Contains(query, StringComparison.OrdinalIgnoreCase);
            return Targets.Where(row => row.Tunnels.Any(tunnel => matches(tunnel.Id) || matches(tunnel.Name)));
        }
    }

    /// <summary>Gets the explanation shown when the visible tunnel list is empty.</summary>
    public string TargetsEmptyText => SelectedKey is null
        ? "选择项目密钥后，这里会显示兼容的隧道引用。"
        : Targets.Count == 0 ? "当前节点没有兼容的隧道引用。" : "没有匹配的隧道。";

    /// <summary>Gets whether the dialog saved any changes.</summary>
    internal bool HasChanges { get; private set; }

    /// <summary>Generates a WireGuard private key and adds it to the project.</summary>
    [RelayCommand(CanExecute = nameof(CanAddKey))]
    private void Generate()
    {
        if (_activeNodeName is { } node)
        {
            Run(() => AddKey(WireGuardKeyGenerator.Generate().PrivateKey, node));
        }
    }

    /// <summary>Imports a WireGuard private key into the project.</summary>
    [RelayCommand(CanExecute = nameof(CanAddKey))]
    private void ImportPrivateKey()
    {
        if (_activeNodeName is { } node)
        {
            Run(() => AddKey(ImportValue, node));
        }
    }

    /// <summary>Imports a project preshared key for assignment on the active node.</summary>
    [RelayCommand(CanExecute = nameof(CanAddKey))]
    private void ImportPresharedKey()
    {
        if (CanAddKey())
        {
            Run(() => AddKey(ImportValue, privateNodeName: null));
        }
    }

    /// <summary>Checks whether the operator has selected a project node.</summary>
    /// <returns>Whether key generation and import are available.</returns>
    private bool CanAddKey()
    {
        return _activeNodeName is not null;
    }

    /// <summary>Saves the selected reference assignments to the project.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        if (SelectedKey is not { } key)
        {
            return;
        }

        var added = Targets.Where(static row => row.IsSelected && !row.WasAssigned)
            .Select(static row => row.Target).ToArray();
        var removed = Targets.Where(static row => !row.IsSelected && row.WasAssigned)
            .Select(static row => row.Target).ToArray();
        if (added.Length == 0 && removed.Length == 0)
        {
            return;
        }

        Run(() =>
        {
            _store.ApplyTargets(key.Name, added, removed);
            HasChanges = true;
            ReloadKeys(key.Name);
            Feedback = $"已保存“{key.Name}”的分配。请在“推送部署”页下发到目标节点。";
        });
    }

    /// <summary>Confirms and removes the selected key from the project.</summary>
    /// <returns>The task that completes after confirmation and deletion.</returns>
    [RelayCommand(CanExecute = nameof(HasSelectedKey))]
    private async Task DeleteAsync()
    {
        if (SelectedKey is not { } key || !await _dialogs.ConfirmAsync(
                "删除项目密钥",
                $"删除“{key.Name}”及其项目分配？节点上的已部署密钥仍会保留。",
                "删除",
                "取消"))
        {
            return;
        }

        Run(() =>
        {
            _store.Remove(key.Name);
            HasChanges = true;
            ReloadKeys(null);
            Feedback = $"已删除项目密钥“{key.Name}”。";
        });
    }

    /// <summary>Gets whether the selected key can be deleted.</summary>
    /// <returns>Whether the user selected a project key.</returns>
    private bool HasSelectedKey()
    {
        return SelectedKey is not null;
    }

    /// <summary>Gets whether the operator changed any reference assignments.</summary>
    /// <returns>Whether there is a change to save.</returns>
    private bool CanApply()
    {
        return SelectedKey is not null && Targets.Any(static row => row.IsSelected != row.WasAssigned);
    }

    /// <summary>Refreshes the target checkboxes for the selected key.</summary>
    /// <param name="value">The newly selected key.</param>
    partial void OnSelectedKeyChanged(WireGuardKeyRow? value)
    {
        foreach (var row in Targets)
        {
            row.PropertyChanged -= OnTargetChanged;
        }

        Targets.Clear();
        if (value is not null && _activeNodeName is { } nodeName && _project.Nodes.TryGetValue(nodeName, out var node))
        {
            var assignedKeys = Keys.SelectMany(static key => key.Info.Targets.Select(target => (target, key.Name)))
                .Where(item => item.target.NodeName == nodeName)
                .ToDictionary(static item => item.target, static item => item.Name);
            foreach (var (secretId, tunnels) in ProjectWireGuardKeys.GetReferences(node, value.Info.PrivateNodeName is null))
            {
                var target = new WireGuardKeyTarget(nodeName, secretId);
                var row = new WireGuardKeyTargetRow(target, tunnels, assignedKeys.GetValueOrDefault(target), value.Name);
                row.PropertyChanged += OnTargetChanged;
                Targets.Add(row);
            }
        }

        OnPropertyChanged(nameof(VisibleTargets));
        OnPropertyChanged(nameof(TargetsEmptyText));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Updates the apply button when a reference is checked or unchecked.</summary>
    /// <param name="sender">The reference that changed.</param>
    /// <param name="e">The changed property.</param>
    private void OnTargetChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Persists a new key and selects it for assignment.</summary>
    /// <param name="value">The generated or imported secret value.</param>
    /// <param name="privateNodeName">The owning node for a private key, or null for a preshared key.</param>
    /// <exception cref="ArgumentException">The key name or value is invalid.</exception>
    /// <exception cref="InvalidOperationException">The key name is already in use.</exception>
    /// <exception cref="IOException">The project store cannot be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    private void AddKey(string value, string? privateNodeName)
    {
        var name = NewKeyName.Trim();
        _store.Add(name, value, privateNodeName);
        HasChanges = true;
        ImportValue = string.Empty;
        NewKeyName = string.Empty;
        ReloadKeys(name);
        Feedback = $"已将“{name}”保存到项目。";
    }

    /// <summary>Reloads project key metadata after a successful change.</summary>
    /// <param name="selectedName">The key to select, if it still exists.</param>
    /// <exception cref="IOException">The project store cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    private void ReloadKeys(string? selectedName)
    {
        var keys = _activeNodeName is { } nodeName
            ? _store.List().Where(key => key.PrivateNodeName is { } owner
                ? owner == nodeName
                : key.Targets.Count == 0 || key.Targets.Any(target => target.NodeName == nodeName))
            : [];
        SelectedKey = null;
        Keys.Clear();
        foreach (var key in keys)
        {
            Keys.Add(new WireGuardKeyRow(key));
        }

        SelectedKey = Keys.FirstOrDefault(key => key.Name == selectedName) ?? Keys.FirstOrDefault();
    }

    /// <summary>Performs a key management action and reports any expected failures.</summary>
    /// <param name="action">The action that reads or modifies the project store.</param>
    private void Run(Action action)
    {
        HasError = false;
        Feedback = string.Empty;
        try
        {
            action();
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Feedback = exception.Message;
            HasError = true;
            Trace.TraceWarning("A project WireGuard key action was rejected: {0}.", exception.GetType().Name);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Feedback = "无法完成密钥操作。请检查项目密钥库的状态与访问权限。";
            HasError = true;
            Trace.TraceError("A project WireGuard key action failed: {0}.", exception.GetType().Name);
        }
    }
}

/// <summary>Displays the name and public part of one project key.</summary>
public sealed class WireGuardKeyRow
{
    /// <summary>Creates a key row from metadata supplied by the store.</summary>
    /// <param name="info">The key metadata used to show the row and its assignments.</param>
    internal WireGuardKeyRow(WireGuardKeyInfo info)
    {
        Info = info;
    }

    /// <summary>Gets the non-secret metadata for the project key.</summary>
    internal WireGuardKeyInfo Info { get; }

    /// <summary>Gets the project's name for the key.</summary>
    public string Name => Info.Name;

    /// <summary>Gets the key type for display.</summary>
    public string KindLabel => Info.PrivateNodeName is { } node ? $"私钥 · {node}" : "预共享密钥";

    /// <summary>Gets the corresponding public key, when the selected key is a private key.</summary>
    public string? PublicKey => Info.PublicKey;

    /// <summary>Gets whether a public key can be displayed.</summary>
    public bool HasPublicKey => PublicKey is not null;
}

/// <summary>Displays a compatible node reference and its assignment state.</summary>
public sealed partial class WireGuardKeyTargetRow : ObservableObject
{
    /// <summary>Whether this reference should use the selected key.</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Creates a selectable row representing a node's tunnel secret reference.</summary>
    /// <param name="target">The target node and secret reference.</param>
    /// <param name="tunnels">The IDs and names of the tunnels that use this reference.</param>
    /// <param name="assignedKey">The currently assigned project key name, if any.</param>
    /// <param name="selectedKey">The project key being assigned.</param>
    internal WireGuardKeyTargetRow(
        WireGuardKeyTarget target,
        IReadOnlyList<(string Id, string Name)> tunnels,
        string? assignedKey,
        string selectedKey)
    {
        Target = target;
        Tunnels = tunnels;
        var names = tunnels.Select(static tunnel => tunnel.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        Label = $"{target.NodeName} / {string.Join("、", names)}";
        WasAssigned = assignedKey == selectedKey;
        _isSelected = WasAssigned;
        var assignment = assignedKey is null ? "未分配项目密钥" : $"当前使用 {assignedKey}";
        AssignmentLabel = $"引用 {target.SecretId} · {assignment}";
    }

    /// <summary>Gets the destination node and reference.</summary>
    internal WireGuardKeyTarget Target { get; }

    /// <summary>Gets the IDs and names of the tunnels using the reference on this node.</summary>
    internal IReadOnlyList<(string Id, string Name)> Tunnels { get; }

    /// <summary>Gets whether the reference used the selected key when the row was loaded.</summary>
    internal bool WasAssigned { get; }

    /// <summary>Gets a label identifying the node and tunnels using this reference.</summary>
    public string Label { get; }

    /// <summary>Gets the current assignment for display.</summary>
    public string AssignmentLabel { get; }
}
