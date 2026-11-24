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
    /// Sidebar page for editing the node-scoped variables that are substituted into Bird
    /// fragments and peer fields before preview or push. Custom values are also mirrored into
    /// the node identity's extra defines so the generated <c>node.id</c> block stays consistent.
    /// </summary>
    public sealed partial class NodeVariablesViewModel : ObservableObject
    {
        public const int MaxCustomVariables = 64;

        private sealed record VariableDraft(string Name, string Value);

        private readonly IProjectService _project;
        private readonly Dictionary<string, List<VariableDraft>> _drafts = new(StringComparer.Ordinal);
        private ProjectSnapshot? _snapshot;
        private string? _loadedNodeName;
        private bool _isLoading;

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

        public ObservableCollection<string> NodeNames { get; } = [];

        public ObservableCollection<NodeVariableRowViewModel> Variables { get; } = [];

        [ObservableProperty]
        private string? _selectedNodeName;

        [ObservableProperty]
        private string _nodeSummary = "尚未加载项目。";

        [ObservableProperty]
        private string _statusMessage = "选择一个节点后编辑变量。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasErrors;

        [ObservableProperty]
        private bool _isDirty;

        public bool HasNode => SelectedNodeName is not null &&
                               _snapshot?.Nodes.ContainsKey(SelectedNodeName) == true;

        public bool HasChanges => IsDirty;

        public int CustomVariableCount => Variables.Count(static row => !row.IsBuiltIn);

        public bool CanAddVariable => HasNode && CustomVariableCount < MaxCustomVariables;

        public string VariablesHint { get; } =
            "在 Peer、Bird Blocks 等配置中使用 {{NAME}}；预览和推送前由前端替换，未定义变量会阻止生成。";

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

            var row = new NodeVariableRowViewModel(string.Empty, string.Empty, isBuiltIn: false);
            WireRow(row);
            Variables.Add(row);
            MarkDirty();
            StatusMessage = "已添加变量行，填写名称和值后保存。";
        }

        [RelayCommand(CanExecute = nameof(CanSave))]
        private void Save()
        {
            if (SelectedNodeName is not { } nodeName ||
                _snapshot is null ||
                !_snapshot.Nodes.TryGetValue(nodeName, out _))
            {
                SetError("没有可保存的节点。");
                return;
            }

            if (!TryBuildVariables(out var variables, out var errors))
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
                _project.UpdateNodeVariables(nodeName, variables);
                ClearErrors();
                StatusMessage = $"已保存节点 {nodeName} 的 {variables.Count} 个自定义变量。";
            }
            catch (Exception exception)
            {
                IsDirty = true;
                _drafts[nodeName] = BuildDraft();
                SetError("保存变量失败：" + exception.Message);
                StatusMessage = "保存失败。";
            }
        }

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

        private bool CanAddVariableCommand()
        {
            return CanAddVariable;
        }

        private bool CanSave()
        {
            return HasNode && IsDirty;
        }

        private bool CanDiscard()
        {
            return HasNode && IsDirty;
        }

        partial void OnSelectedNodeNameChanged(string? value)
        {
            if (_isLoading)
            {
                return;
            }

            StashDraft();
            LoadNode(value);
        }

        partial void OnIsDirtyChanged(bool value)
        {
            OnPropertyChanged(nameof(HasChanges));
            SaveCommand.NotifyCanExecuteChanged();
            DiscardCommand.NotifyCanExecuteChanged();
            UpdateSummary();
        }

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

            var builtInValues = BirdVariableRenderer.BuildValues(configuration);
            foreach (var name in BirdVariableRenderer.BuiltInVariableNames)
            {
                Variables.Add(new NodeVariableRowViewModel(
                    name,
                    builtInValues.TryGetValue(name, out var value) ? value : string.Empty,
                    isBuiltIn: true));
            }

            if (_drafts.TryGetValue(nodeName, out var draft))
            {
                foreach (var item in draft)
                {
                    AddEditableRow(item.Name, item.Value);
                }

                IsDirty = true;
            }
            else
            {
                foreach (var pair in MergeCustomVariables(configuration))
                {
                    AddEditableRow(pair.Key, pair.Value);
                }

                IsDirty = false;
            }

            OnPropertyChanged(nameof(HasNode));
            AddVariableCommand.NotifyCanExecuteChanged();
            UpdateSummary();
        }

        private void AddEditableRow(string name, string value)
        {
            var row = new NodeVariableRowViewModel(name, value, isBuiltIn: false);
            WireRow(row);
            Variables.Add(row);
        }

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

        private bool TryBuildVariables(
            out Dictionary<string, string> variables,
            out List<string> errors)
        {
            variables = new Dictionary<string, string>(StringComparer.Ordinal);
            errors = [];

            foreach (var row in Variables)
            {
                if (row.IsBuiltIn)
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

            var builtInCount = Variables.Count(static row => row.IsBuiltIn);
            var suffix = IsDirty ? " · 未保存" : string.Empty;
            NodeSummary = $"{SelectedNodeName} · {builtInCount} 个内置变量 · {CustomVariableCount} 个自定义变量{suffix}";
        }

        private void WireRow(NodeVariableRowViewModel row)
        {
            row.RemoveRequested += OnRowRemoveRequested;
            row.PropertyChanged += OnRowPropertyChanged;
        }

        private void UnwireRow(NodeVariableRowViewModel row)
        {
            row.RemoveRequested -= OnRowRemoveRequested;
            row.PropertyChanged -= OnRowPropertyChanged;
        }

        private void OnRowRemoveRequested(object? sender, EventArgs e)
        {
            if (sender is not NodeVariableRowViewModel row || row.IsBuiltIn)
            {
                return;
            }

            UnwireRow(row);
            Variables.Remove(row);
            MarkDirty();
            StatusMessage = "已移除变量，保存后生效。";
        }

        private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_isLoading ||
                sender is not NodeVariableRowViewModel row ||
                row.IsBuiltIn ||
                e.PropertyName is not (nameof(NodeVariableRowViewModel.Name) or nameof(NodeVariableRowViewModel.Value)))
            {
                return;
            }

            MarkDirty();
        }

        private void StashDraft()
        {
            if (_loadedNodeName is null || !IsDirty)
            {
                return;
            }

            _drafts[_loadedNodeName] = BuildDraft();
        }

        private List<VariableDraft> BuildDraft()
        {
            return Variables
                .Where(static row => !row.IsBuiltIn)
                .Select(static row => new VariableDraft(row.Name, row.Value))
                .ToList();
        }

        private void SetErrors(List<string> errors)
        {
            ErrorText = string.Join(Environment.NewLine, errors);
            HasErrors = errors.Count > 0;
        }

        private void SetError(string message)
        {
            ErrorText = message;
            HasErrors = true;
        }

        private void ClearErrors()
        {
            ErrorText = string.Empty;
            HasErrors = false;
        }
    }
}
