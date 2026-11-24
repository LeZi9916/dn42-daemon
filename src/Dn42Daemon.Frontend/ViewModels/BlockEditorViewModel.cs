using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class BlockEditorViewModel : ObservableObject
    {
        private readonly IProjectService _project;
        private readonly IReadOnlyList<BlockKindOption> _kinds = BlockKindOption.All;
        private BlockRowViewModel? _row;
        private bool _isSyncing;

        [ObservableProperty]
        private bool _hasBlock;

        [ObservableProperty]
        private bool _isGlobal;

        [ObservableProperty]
        private string _blockId = string.Empty;

        [ObservableProperty]
        private string _scopeLabel = string.Empty;

        [ObservableProperty]
        private string _title = string.Empty;

        [ObservableProperty]
        private BlockKindOption? _selectedKind;

        [ObservableProperty]
        private int _order;

        [ObservableProperty]
        private bool _enabled;

        [ObservableProperty]
        private string _content = string.Empty;

        [ObservableProperty]
        private string _replacesText = string.Empty;

        [ObservableProperty]
        private string _statusMessage = "请选择一个配置块。";

        public BlockEditorViewModel(IProjectService project)
        {
            ArgumentNullException.ThrowIfNull(project);
            _project = project;
        }

        public IReadOnlyList<BlockKindOption> Kinds => _kinds;

        public string EnabledLabel => IsGlobal ? "全局启用（所有节点）" : "启用此块";

        public event EventHandler? Saved;

        public void NotifyProjectSaved()
        {
            if (HasBlock)
            {
                StatusMessage = "已保存到项目。";
            }
        }

        public void Load(BlockRowViewModel? row)
        {
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowPropertyChanged;
            }

            _row = row;
            if (_row is not null)
            {
                _row.PropertyChanged += OnRowPropertyChanged;
            }

            _isSyncing = true;
            try
            {
                HasBlock = row is not null;
                IsGlobal = row?.IsGlobal ?? false;
                BlockId = row?.Id ?? string.Empty;
                ScopeLabel = row is null ? string.Empty : row.IsGlobal ? "全局块" : "节点块";
                Title = row?.Title ?? string.Empty;
                SelectedKind = row is null ? null : BlockKindOption.Find(row.Kind);
                Order = row?.Order ?? 0;
                Enabled = row?.Enabled ?? false;
                Content = row?.Content ?? string.Empty;
                ReplacesText = row?.ReplacesGlobalBlockId is null
                    ? "无替换关系"
                    : $"替换全局块 {row.ReplacesGlobalBlockId}";
                StatusMessage = row is null
                    ? "请选择一个配置块。"
                    : "修改后点击“保存到项目”写入磁盘。";
            }
            finally
            {
                _isSyncing = false;
            }

            SaveToProjectCommand.NotifyCanExecuteChanged();
        }

        partial void OnHasBlockChanged(bool value)
        {
            SaveToProjectCommand.NotifyCanExecuteChanged();
        }

        partial void OnIsGlobalChanged(bool value)
        {
            OnPropertyChanged(nameof(EnabledLabel));
        }

        partial void OnTitleChanged(string value)
        {
            PushToRow(() => _row!.Title = value);
        }

        partial void OnSelectedKindChanged(BlockKindOption? value)
        {
            if (value is not null)
            {
                PushToRow(() => _row!.Kind = value.Value);
            }
        }

        partial void OnOrderChanged(int value)
        {
            PushToRow(() => _row!.Order = value);
        }

        partial void OnEnabledChanged(bool value)
        {
            PushToRow(() => _row!.Enabled = value);
        }

        partial void OnContentChanged(string value)
        {
            PushToRow(() => _row!.Content = value);
        }

        [RelayCommand(CanExecute = nameof(CanSaveToProject))]
        private async Task SaveToProject()
        {
            if (!_project.IsLoaded)
            {
                StatusMessage = "尚未加载项目，无法保存。";
                return;
            }

            try
            {
                StatusMessage = "正在保存到项目 ...";
                await Task.Run(() => _project.Save());
                StatusMessage = "已保存到项目。";
                Saved?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                StatusMessage = "保存失败：" + ex.Message;
            }
        }

        private bool CanSaveToProject()
        {
            return HasBlock && _project.IsLoaded;
        }

        private void PushToRow(Action update)
        {
            if (_isSyncing || _row is null)
            {
                return;
            }

            StatusMessage = "有未保存的修改。";
            update();
        }

        private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_row is null || _isSyncing)
            {
                return;
            }

            StatusMessage = "有未保存的修改。";
            _isSyncing = true;
            try
            {
                switch (e.PropertyName)
                {
                    case nameof(BlockRowViewModel.Title):
                        Title = _row.Title;
                        break;
                    case nameof(BlockRowViewModel.Kind):
                        SelectedKind = BlockKindOption.Find(_row.Kind);
                        break;
                    case nameof(BlockRowViewModel.Order):
                        Order = _row.Order;
                        break;
                    case nameof(BlockRowViewModel.Enabled):
                        Enabled = _row.Enabled;
                        break;
                    case nameof(BlockRowViewModel.Content):
                        Content = _row.Content;
                        break;
                }
            }
            finally
            {
                _isSyncing = false;
            }
        }
    }
}
