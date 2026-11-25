using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Sidebar page for editing the node-scoped variables. Identity defining variables (OWNIP,
    /// INTAS, NODE_ID, ...) are edited here and written back into the node identity, which also
    /// refreshes the generated <c>node.id</c> block. Custom variables are substituted into Bird
    /// fragments and peer fields and are mirrored into the identity's extra defines.
    /// </summary>
    public sealed partial class NodeVariablesViewModel : ObservableObject
    {
        /// <summary>
        /// Defines the max Custom Variables constant.
        /// </summary>
        public const int MaxCustomVariables = 64;

        /// <summary>
        /// Represents variable Row Draft data.
        /// </summary>
        private sealed record VariableRowDraft(string Name, string Value, NodeVariableKind Kind);

        /// <summary>
        /// Represents variable Draft data.
        /// </summary>
        private sealed record VariableDraft(IReadOnlyList<VariableRowDraft> Rows);

        /// <summary>
        /// Backing field that stores the project.
        /// </summary>
        private readonly IProjectService _project;
        /// <summary>
        /// Backing field that stores the drafts.
        /// </summary>
        private readonly Dictionary<string, VariableDraft> _drafts = new(StringComparer.Ordinal);
        /// <summary>
        /// Backing field that stores the snapshot.
        /// </summary>
        private ProjectSnapshot? _snapshot;
        /// <summary>
        /// Backing field that stores the loaded Node Name.
        /// </summary>
        private string? _loadedNodeName;
        /// <summary>
        /// Backing field that stores the is Loading.
        /// </summary>
        private bool _isLoading;

        /// <summary>
        /// Initializes a new instance of the NodeVariablesViewModel class.
        /// </summary>
        /// <param name="project">The project to use.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public NodeVariablesViewModel(IProjectService project)
        {
            ArgumentNullException.ThrowIfNull(project);
            _project = project;
            Variables.CollectionChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(CustomVariableCount));
                OnPropertyChanged(nameof(CanAddVariable));
                AddVariableCommand.NotifyCanExecuteChanged();
                UpdateSummary();
            };
        }

        /// <summary>
        /// Gets or sets the node Names.
        /// </summary>
        public ObservableCollection<string> NodeNames { get; } = [];

        /// <summary>
        /// Gets or sets the variables.
        /// </summary>
        public ObservableCollection<NodeVariableRowViewModel> Variables { get; } = [];

        /// <summary>
        /// Backing field for the selected Node Name observable property.
        /// </summary>
        [ObservableProperty]
        private string? _selectedNodeName;

        /// <summary>
        /// Backing field for the node Summary observable property.
        /// </summary>
        [ObservableProperty]
        private string _nodeSummary = "尚未加载项目。";

        /// <summary>
        /// Backing field for the status Message observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusMessage = "选择一个节点后编辑变量。";

        /// <summary>
        /// Backing field for the error Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _errorText = string.Empty;

        /// <summary>
        /// Backing field for the has Errors observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasErrors;

        /// <summary>
        /// Backing field for the is Dirty observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isDirty;

        /// <summary>
        /// Gets a value indicating whether node is available.
        /// </summary>
        public bool HasNode => SelectedNodeName is not null &&
                               _snapshot?.Nodes.ContainsKey(SelectedNodeName) == true;

        /// <summary>
        /// Gets a value indicating whether changes is available.
        /// </summary>
        public bool HasChanges => IsDirty;

        /// <summary>
        /// Gets or sets the custom Variable Count.
        /// </summary>
        public int CustomVariableCount => Variables.Count(static row => row.IsCustom);

        /// <summary>
        /// Gets or sets the identity Variable Count.
        /// </summary>
        public int IdentityVariableCount => Variables.Count(static row => row.IsIdentity);

        /// <summary>
        /// Gets a value indicating whether add Variable is allowed.
        /// </summary>
        public bool CanAddVariable => HasNode && CustomVariableCount < MaxCustomVariables;

        /// <summary>
        /// Gets or sets the variables Hint.
        /// </summary>
        public string VariablesHint { get; } =
            "身份变量（OWNIP、INTAS 等）保存后写回节点身份并刷新 node.id；自定义变量可在 Peer、Bird Blocks 等配置中用 {{NAME}} 引用。";

        /// <summary>
        /// Loads the the value.
        /// </summary>
        /// <param name="snapshot">The optional snapshot.</param>
        public void Load(ProjectSnapshot? snapshot)
        {
            StashDraft();
            _isLoading = true;
            try
            {
                _snapshot = snapshot;
                var previous = SelectedNodeName;
                NodeNames.Clear();
                if (snapshot is not null)
                {
                    foreach (var nodeName in snapshot.Project.Nodes)
                    {
                        NodeNames.Add(nodeName);
                    }
                }

                foreach (var key in _drafts.Keys.Where(name => !NodeNames.Contains(name)).ToArray())
                {
                    _drafts.Remove(key);
                }

                var next = snapshot is null
                    ? null
                    : previous is not null && NodeNames.Contains(previous)
                        ? previous
                        : NodeNames.FirstOrDefault();

                SelectedNodeName = next;
                LoadNode(next);
            }
            finally
            {
                _isLoading = false;
            }
        }

        /// <summary>
        /// Adds the variable.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanAddVariableCommand))]
        private void AddVariable()
        {
            if (!HasNode)
            {
                return;
            }

            if (CustomVariableCount >= MaxCustomVariables)
            {
                SetError($"自定义变量不能超过 {MaxCustomVariables} 项。");
                return;
            }

            var row = new NodeVariableRowViewModel(string.Empty, string.Empty, NodeVariableKind.Custom);
            WireRow(row);
            Variables.Add(row);
            MarkDirty();
            StatusMessage = "已添加变量行，填写名称和值后保存。";
        }

        /// <summary>
        /// Saves the the value.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanSave))]
        private void Save()
        {
            if (SelectedNodeName is not { } nodeName ||
                _snapshot is null ||
                !_snapshot.Nodes.ContainsKey(nodeName))
            {
                SetError("没有可保存的节点。");
                return;
            }

            var errors = new List<string>();
            if (!TryBuildVariables(out var variables, out var variableErrors))
            {
                errors.AddRange(variableErrors);
            }

            var identityValues = BuildIdentityValues();
            if (!NodeIdentityVariables.TryBuild(nodeName, identityValues, variables, out var identity, out var identityErrors))
            {
                errors.AddRange(identityErrors);
            }

            if (errors.Count > 0)
            {
                SetErrors(errors);
                StatusMessage = "变量校验失败，修正后才能保存。";
                return;
            }

            try
            {
                // Clear the dirty marker before the project raises NodesChanged; the host may
                // reload this page synchronously from that event.
                IsDirty = false;
                _drafts.Remove(nodeName);
                _project.UpdateNodeVariables(nodeName, variables, identity);
                ClearErrors();
                StatusMessage =
                    $"已保存节点 {nodeName} 的身份变量与 {variables.Count} 个自定义变量。";
            }
            catch (Exception exception)
            {
                IsDirty = true;
                _drafts[nodeName] = BuildDraft();
                SetError("保存变量失败：" + exception.Message);
                StatusMessage = "保存失败。";
            }
        }

        /// <summary>
        /// Performs discard.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanDiscard))]
        private void Discard()
        {
            if (SelectedNodeName is not { } nodeName)
            {
                return;
            }

            _drafts.Remove(nodeName);
            LoadNode(nodeName);
            ClearErrors();
            StatusMessage = "已放弃未保存的变量修改。";
        }

        /// <summary>
        /// Determines whether add Variable Command.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanAddVariableCommand()
        {
            return CanAddVariable;
        }

        /// <summary>
        /// Determines whether save.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanSave()
        {
            return HasNode && IsDirty;
        }

        /// <summary>
        /// Determines whether discard.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanDiscard()
        {
            return HasNode && IsDirty;
        }

        /// <summary>
        /// Handles the selected Node Name Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedNodeNameChanged(string? value)
        {
            if (_isLoading)
            {
                return;
            }

            StashDraft();
            LoadNode(value);
        }

        /// <summary>
        /// Handles the is Dirty Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsDirtyChanged(bool value)
        {
            OnPropertyChanged(nameof(HasChanges));
            SaveCommand.NotifyCanExecuteChanged();
            DiscardCommand.NotifyCanExecuteChanged();
            UpdateSummary();
        }

        /// <summary>
        /// Loads the node.
        /// </summary>
        /// <param name="nodeName">The optional node Name.</param>
        private void LoadNode(string? nodeName)
        {
            foreach (var row in Variables)
            {
                UnwireRow(row);
            }

            Variables.Clear();
            _loadedNodeName = nodeName;
            ClearErrors();

            if (nodeName is null ||
                _snapshot is null ||
                !_snapshot.Nodes.TryGetValue(nodeName, out var configuration))
            {
                IsDirty = false;
                OnPropertyChanged(nameof(HasNode));
                AddVariableCommand.NotifyCanExecuteChanged();
                UpdateSummary();
                return;
            }

            if (_drafts.TryGetValue(nodeName, out var draft))
            {
                foreach (var item in draft.Rows)
                {
                    AddRow(item.Name, item.Value, item.Kind);
                }

                IsDirty = true;
            }
            else
            {
                var identity = configuration.Identity ?? new NodeIdentity();
                var identityValues = NodeIdentityVariables.CreateValues(identity, nodeName);
                foreach (var definition in NodeIdentityVariables.Definitions)
                {
                    AddRow(
                        definition.Name,
                        identityValues.TryGetValue(definition.Name, out var value) ? value : string.Empty,
                        definition.Kind == NodeIdentityVariableKind.Derived
                            ? NodeVariableKind.Derived
                            : NodeVariableKind.Identity);
                }

                foreach (var pair in MergeCustomVariables(configuration))
                {
                    AddRow(pair.Key, pair.Value, NodeVariableKind.Custom);
                }

                IsDirty = false;
            }

            OnPropertyChanged(nameof(HasNode));
            AddVariableCommand.NotifyCanExecuteChanged();
            UpdateSummary();
        }

        /// <summary>
        /// Adds the row.
        /// </summary>
        /// <param name="name">The name to use.</param>
        /// <param name="value">The value to assign.</param>
        /// <param name="kind">The kind.</param>
        private void AddRow(string name, string value, NodeVariableKind kind)
        {
            var definition = NodeIdentityVariables.Definitions.FirstOrDefault(
                item => string.Equals(item.Name, name, StringComparison.Ordinal));
            var row = new NodeVariableRowViewModel(
                name,
                value,
                kind,
                definition?.Label ?? string.Empty,
                definition?.Hint ?? string.Empty);
            WireRow(row);
            Variables.Add(row);
        }

        /// <summary>
        /// Performs merge Custom Variables.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <returns>The dictionary&lt;string, string&gt;.</returns>
        private static Dictionary<string, string> MergeCustomVariables(NodeConfiguration configuration)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (configuration.Variables is { Count: > 0 } variables)
            {
                foreach (var pair in variables)
                {
                    AddCustom(result, pair.Key, pair.Value);
                }
            }

            if (configuration.Identity?.ExtraDefines is { Count: > 0 } extraDefines)
            {
                foreach (var pair in extraDefines)
                {
                    AddCustom(result, pair.Key, pair.Value);
                }
            }

            return result;
        }

        /// <summary>
        /// Adds the custom.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="name">The name to use.</param>
        /// <param name="value">The value to assign.</param>
        private static void AddCustom(Dictionary<string, string> target, string? name, string? value)
        {
            if (string.IsNullOrWhiteSpace(name) ||
                BirdVariableRenderer.BuiltInVariableNames.Contains(name, StringComparer.Ordinal) ||
                target.ContainsKey(name))
            {
                return;
            }

            target[name] = value ?? string.Empty;
        }

        /// <summary>
        /// Attempts to build Variables.
        /// </summary>
        /// <param name="variables">The variables.</param>
        /// <param name="errors">The errors.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private bool TryBuildVariables(
            out Dictionary<string, string> variables,
            out List<string> errors)
        {
            variables = new Dictionary<string, string>(StringComparer.Ordinal);
            errors = [];

            foreach (var row in Variables)
            {
                if (!row.IsCustom)
                {
                    continue;
                }

                var name = row.Name.Trim();
                var value = row.Value.Trim();
                if (name.Length == 0 && value.Length == 0)
                {
                    continue;
                }

                if (name.Length == 0)
                {
                    errors.Add("变量名不能为空。");
                    continue;
                }

                if (BirdVariableRenderer.BuiltInVariableNames.Contains(name, StringComparer.Ordinal))
                {
                    errors.Add($"变量“{name}”与内置变量重名，内置变量由身份字段自动生成。");
                    continue;
                }

                if (value.Length == 0)
                {
                    errors.Add($"变量“{name}”的值为空。");
                    continue;
                }

                if (!variables.TryAdd(name, value))
                {
                    errors.Add($"变量“{name}”重复。");
                }
            }

            var validation = BirdVariableRenderer.Render(string.Empty, variables);
            foreach (var issue in validation.Issues)
            {
                if (!errors.Contains(issue.Message, StringComparer.Ordinal))
                {
                    errors.Add(issue.Message);
                }
            }

            return errors.Count == 0;
        }

        /// <summary>
        /// Builds the identity Values.
        /// </summary>
        /// <returns>The resulting dictionary&lt;string, string&gt;.</returns>
        private Dictionary<string, string> BuildIdentityValues()
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var row in Variables)
            {
                if (row.IsIdentity)
                {
                    values[row.Name] = row.Value;
                }
            }

            return values;
        }

        /// <summary>
        /// Performs mark Dirty.
        /// </summary>
        private void MarkDirty()
        {
            if (_isLoading)
            {
                return;
            }

            IsDirty = true;
            ClearErrors();
            UpdateSummary();
        }

        /// <summary>
        /// Updates the summary.
        /// </summary>
        private void UpdateSummary()
        {
            if (_snapshot is null)
            {
                NodeSummary = "尚未加载项目。";
                return;
            }

            if (SelectedNodeName is null)
            {
                NodeSummary = "选择一个节点后编辑变量。";
                return;
            }

            var suffix = IsDirty ? " · 未保存" : string.Empty;
            NodeSummary =
                $"{SelectedNodeName} · 身份变量 {IdentityVariableCount} 项 · 自定义变量 {CustomVariableCount} 项{suffix}";
        }

        /// <summary>
        /// Performs wire Row.
        /// </summary>
        /// <param name="row">The row.</param>
        private void WireRow(NodeVariableRowViewModel row)
        {
            row.RemoveRequested += OnRowRemoveRequested;
            row.PropertyChanged += OnRowPropertyChanged;
        }

        /// <summary>
        /// Performs unwire Row.
        /// </summary>
        /// <param name="row">The row.</param>
        private void UnwireRow(NodeVariableRowViewModel row)
        {
            row.RemoveRequested -= OnRowRemoveRequested;
            row.PropertyChanged -= OnRowPropertyChanged;
        }

        /// <summary>
        /// Handles the row Remove Requested event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnRowRemoveRequested(object? sender, EventArgs e)
        {
            if (sender is not NodeVariableRowViewModel row || !row.IsCustom)
            {
                return;
            }

            UnwireRow(row);
            Variables.Remove(row);
            MarkDirty();
            StatusMessage = "已移除变量，保存后生效。";
        }

        /// <summary>
        /// Handles the row Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_isLoading ||
                sender is not NodeVariableRowViewModel row ||
                !row.IsEditable ||
                e.PropertyName is not (nameof(NodeVariableRowViewModel.Name) or nameof(NodeVariableRowViewModel.Value)))
            {
                return;
            }

            MarkDirty();
        }

        /// <summary>
        /// Performs stash Draft.
        /// </summary>
        private void StashDraft()
        {
            if (_loadedNodeName is null || !IsDirty)
            {
                return;
            }

            _drafts[_loadedNodeName] = BuildDraft();
        }

        /// <summary>
        /// Builds the draft.
        /// </summary>
        /// <returns>The resulting variable Draft.</returns>
        private VariableDraft BuildDraft()
        {
            return new VariableDraft(
                Variables
                    .Select(static row => new VariableRowDraft(row.Name, row.Value, row.Kind))
                    .ToList());
        }

        /// <summary>
        /// Sets the errors.
        /// </summary>
        /// <param name="errors">The errors.</param>
        private void SetErrors(List<string> errors)
        {
            ErrorText = string.Join(Environment.NewLine, errors);
            HasErrors = errors.Count > 0;
        }

        /// <summary>
        /// Sets the error.
        /// </summary>
        /// <param name="message">The message.</param>
        private void SetError(string message)
        {
            ErrorText = message;
            HasErrors = true;
        }

        /// <summary>
        /// Clears the errors.
        /// </summary>
        private void ClearErrors()
        {
            ErrorText = string.Empty;
            HasErrors = false;
        }
    }
}
