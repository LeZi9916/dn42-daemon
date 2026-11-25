using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        private readonly IProjectService _project;
        private readonly AppSettings _settings;
        private readonly IDialogService _dialogs;
        private readonly IConnectionService _connection;
        private readonly FleetViewModel _fleet;
        private readonly PeersViewModel _peers;
        private readonly BirdBlocksViewModel _blocks;
        private readonly NodeVariablesViewModel _variables;
        private readonly SettingsViewModel _settingsViewModel;
        private readonly PushViewModel _push;
        private readonly StatusViewModel _status;
        private readonly NetworkViewModel _network;
        private readonly AuditViewModel _audit;
        private readonly SecurityViewModel _security;
        private bool _syncingNodeSelection;
        private bool _disposed;

        private enum PageKind
        {
            Fleet,
            Peers,
            Blocks,
            Variables,
            Network,
            Push,
            Status,
            Audit,
            Security,
            Settings
        }

        [ObservableProperty]
        private object? _currentPage;

        [ObservableProperty]
        private bool _isFleetSelected = true;

        [ObservableProperty]
        private bool _isPeersSelected;

        [ObservableProperty]
        private bool _isBlocksSelected;

        [ObservableProperty]
        private bool _isVariablesSelected;

        [ObservableProperty]
        private bool _isNetworkSelected;

        [ObservableProperty]
        private bool _isPushSelected;

        [ObservableProperty]
        private bool _isStatusSelected;

        [ObservableProperty]
        private bool _isAuditSelected;

        [ObservableProperty]
        private bool _isSecuritySelected;

        [ObservableProperty]
        private bool _isSettingsSelected;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private string _connectionSummary = "未连接 daemon";

        [ObservableProperty]
        private string _projectName = "未加载项目";

        [ObservableProperty]
        private string _projectPath = "请导入 refs 或打开已有项目";

        [ObservableProperty]
        private string _statusText = "就绪";

        [ObservableProperty]
        private string _projectStateText = "未加载项目";

        [ObservableProperty]
        private string _sessionSecurityText = "未连接 · 本机编辑";

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isProjectLoaded;

        [ObservableProperty]
        private bool _isProjectDirty;

        public MainWindowViewModel(
            IProjectService project,
            AppSettings settings,
            IDialogService dialogs,
            IConnectionService connection,
            FleetViewModel fleet,
            PeersViewModel peers,
            BirdBlocksViewModel blocks,
            NodeVariablesViewModel variables,
            SettingsViewModel settingsViewModel,
            PushViewModel push,
            StatusViewModel status,
            NetworkViewModel network,
            AuditViewModel audit,
            SecurityViewModel security)
        {
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(dialogs);
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(fleet);
            ArgumentNullException.ThrowIfNull(peers);
            ArgumentNullException.ThrowIfNull(blocks);
            ArgumentNullException.ThrowIfNull(variables);
            ArgumentNullException.ThrowIfNull(settingsViewModel);
            ArgumentNullException.ThrowIfNull(push);
            ArgumentNullException.ThrowIfNull(status);
            ArgumentNullException.ThrowIfNull(network);
            ArgumentNullException.ThrowIfNull(audit);
            ArgumentNullException.ThrowIfNull(security);

            _project = project;
            _settings = settings;
            _dialogs = dialogs;
            _connection = connection;
            _fleet = fleet;
            _peers = peers;
            _blocks = blocks;
            _variables = variables;
            _settingsViewModel = settingsViewModel;
            _push = push;
            _status = status;
            _network = network;
            _audit = audit;
            _security = security;

            _fleet.PropertyChanged += OnFleetPropertyChanged;
            _blocks.PropertyChanged += OnBlocksPropertyChanged;
            _variables.PropertyChanged += OnVariablesPropertyChanged;
            _blocks.BlocksChanged += OnBlocksChanged;
            _blocks.ProjectSaved += OnProjectSaved;
            _peers.OpenBlockRequested += OnPeerOpenBlockRequested;
            _push.PropertyChanged += OnPushPropertyChanged;
            _connection.ConnectionChanged += OnConnectionChanged;
            _project.DirtyChanged += OnProjectDirtyChanged;
            _project.NodesChanged += OnNodesChanged;
            ThemeManager.ThemeChanged += OnThemeChanged;
            _status.OpenGenerationRequested += OnOpenGenerationRequested;

            CurrentPage = _fleet;
            UpdateConnectionState();
            UpdateProjectStateText();
            TryAutoLoad();
        }

        /// <summary>
        /// Reflects the resolved light/dark variant so the header can show the opposite action.
        /// </summary>
        public bool IsDarkTheme => ThemeManager.IsDark(_settings.Theme);

        public FleetViewModel Fleet => _fleet;

        public PeersViewModel Peers => _peers;

        public BirdBlocksViewModel Blocks => _blocks;

        public NodeVariablesViewModel Variables => _variables;

        public SettingsViewModel Settings => _settingsViewModel;

        public PushViewModel Push => _push;

        public StatusViewModel Status => _status;

        public NetworkViewModel Network => _network;

        public AuditViewModel Audit => _audit;

        public SecurityViewModel Security => _security;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _fleet.PropertyChanged -= OnFleetPropertyChanged;
            _blocks.PropertyChanged -= OnBlocksPropertyChanged;
            _variables.PropertyChanged -= OnVariablesPropertyChanged;
            _blocks.BlocksChanged -= OnBlocksChanged;
            _blocks.ProjectSaved -= OnProjectSaved;
            _push.PropertyChanged -= OnPushPropertyChanged;
            _connection.ConnectionChanged -= OnConnectionChanged;
            _project.DirtyChanged -= OnProjectDirtyChanged;
            _project.NodesChanged -= OnNodesChanged;
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _push.Dispose();
            _status.Dispose();
            _network.Dispose();
            _audit.Dispose();
            _security.Dispose();
            _status.OpenGenerationRequested -= OnOpenGenerationRequested;
            _peers.OpenBlockRequested -= OnPeerOpenBlockRequested;
            _peers.Dispose();
            _fleet.Dispose();
        }

        [RelayCommand]
        private void ShowFleet()
        {
            SetCurrentPage(_fleet, PageKind.Fleet);
        }

        [RelayCommand]
        private void ShowPeers()
        {
            SetCurrentPage(_peers, PageKind.Peers);
            _peers.Activate();
        }

        [RelayCommand]
        private void ShowBlocks()
        {
            SetCurrentPage(_blocks, PageKind.Blocks);
        }

        [RelayCommand]
        private void ShowVariables()
        {
            SetCurrentPage(_variables, PageKind.Variables);
        }

        [RelayCommand]
        private void ShowNetwork()
        {
            SetCurrentPage(_network, PageKind.Network);
        }

        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowPush()
        {
            SetCurrentPage(_push, PageKind.Push);
        }

        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowStatus()
        {
            SetCurrentPage(_status, PageKind.Status);
        }

        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowAudit()
        {
            SetCurrentPage(_audit, PageKind.Audit);
        }

        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowSecurity()
        {
            SetCurrentPage(_security, PageKind.Security);
        }

        [RelayCommand]
        private void ShowSettings()
        {
            SetCurrentPage(_settingsViewModel, PageKind.Settings);
        }

        [RelayCommand(CanExecute = nameof(CanStartOperation))]
        private async Task ImportProject()
        {
            if (IsBusy)
            {
                return;
            }

            var refs = await PickFolderAsync(
                "选择 refs 目录（包含 bird.conf 与 node）",
                string.IsNullOrWhiteSpace(_settings.RefsRoot) ? null : _settings.RefsRoot);
            if (refs is null)
            {
                return;
            }

            var defaultProjectRoot = string.IsNullOrWhiteSpace(_settings.ProjectRoot)
                ? AppSettings.GetDefaultProjectRoot()
                : _settings.ProjectRoot;
            var target = await PickFolderAsync("选择项目目录（建议使用空目录）", defaultProjectRoot);
            if (target is null)
            {
                return;
            }

            var success = await RunProjectOperationAsync(
                () => Task.Run(() => _project.Import(refs, target)),
                $"正在从 {refs} 导入 ...");
            if (!success)
            {
                return;
            }

            _settings.RefsRoot = refs;
            _settings.ProjectRoot = _project.ProjectRoot ?? target;
            TryPersistSettings();
            ApplyLoadedProject();
            StatusText = _project.StatusMessage;
        }

        [RelayCommand(CanExecute = nameof(CanStartOperation))]
        private async Task OpenProject()
        {
            if (IsBusy)
            {
                return;
            }

            var folder = await PickFolderAsync(
                "选择 dn42 项目目录",
                string.IsNullOrWhiteSpace(_settings.ProjectRoot) ? null : _settings.ProjectRoot);
            if (folder is null)
            {
                return;
            }

            var success = await RunProjectOperationAsync(
                () => Task.Run(() => _project.Load(folder)),
                "正在打开项目 ...");
            if (!success)
            {
                return;
            }

            _settings.ProjectRoot = _project.ProjectRoot ?? folder;
            TryPersistSettings();
            ApplyLoadedProject();
            StatusText = _project.StatusMessage;
        }

        [RelayCommand(CanExecute = nameof(CanSaveProject))]
        private async Task SaveProject()
        {
            if (!CanSaveProject())
            {
                return;
            }

            IsBusy = true;
            StatusText = "正在保存项目 ...";
            try
            {
                await Task.Run(() => _project.Save());
                IsProjectDirty = _project.IsDirty;
                StatusText = _project.StatusMessage;
                _blocks.BlockEditor.NotifyProjectSaved();
                _fleet.Load(_project.Snapshot);
            }
            catch (Exception ex)
            {
                StatusText = "保存失败：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
                RefreshCommandStates();
            }
        }

        private async Task<string?> PickFolderAsync(string title, string? initialPath)
        {
            try
            {
                return await _dialogs.PickFolderAsync(title, initialPath);
            }
            catch (Exception ex)
            {
                StatusText = "打开目录选择器失败：" + ex.Message;
                return null;
            }
        }

        private bool CanStartOperation()
        {
            return !IsBusy;
        }

        private bool CanSaveProject()
        {
            return _project.IsLoaded && _project.IsDirty && !IsBusy;
        }

        private bool CanShowConnectedPage()
        {
            return IsConnected && !IsBusy;
        }

        private async Task<bool> RunProjectOperationAsync(Func<Task> operation, string workingStatus)
        {
            IsBusy = true;
            StatusText = workingStatus;
            try
            {
                await operation();
                return true;
            }
            catch (Exception ex)
            {
                StatusText = "操作失败：" + ex.Message;
                return false;
            }
            finally
            {
                IsBusy = false;
                RefreshCommandStates();
            }
        }

        private void TryAutoLoad()
        {
            if (!_settings.AutoLoad || string.IsNullOrWhiteSpace(_settings.ProjectRoot))
            {
                StatusText = "未加载项目，可从 refs 导入或打开已有项目。";
                return;
            }

            var projectFile = Path.Combine(_settings.ProjectRoot, ProjectPaths.ProjectFile);
            if (!File.Exists(projectFile))
            {
                StatusText = "未找到已有项目，可从 refs 导入。";
                return;
            }

            try
            {
                _project.Load(_settings.ProjectRoot);
                ApplyLoadedProject();
                StatusText = "已自动加载项目：" + _project.ProjectRoot;
            }
            catch (Exception ex)
            {
                StatusText = "自动加载失败：" + ex.Message;
            }
        }

        private void ApplyLoadedProject()
        {
            var snapshot = _project.Snapshot;
            IsProjectLoaded = snapshot is not null;
            IsProjectDirty = _project.IsDirty;
            ProjectName = snapshot?.Project.Name ?? "未加载项目";
            ProjectPath = _project.ProjectRoot ?? "请导入 refs 或打开已有项目";
            _fleet.Load(snapshot);
            _blocks.Load(snapshot);
            _variables.Load(snapshot);
            _push.Load(snapshot);
            _network.Load(snapshot);
            _settingsViewModel.SyncFromSettings();
            RefreshCommandStates();
        }

        private void TryPersistSettings()
        {
            try
            {
                _settings.Save();
            }
            catch (Exception ex)
            {
                StatusText = "设置保存失败：" + ex.Message;
            }
        }

        private void SetCurrentPage(object page, PageKind pageKind)
        {
            CurrentPage = page;
            IsFleetSelected = pageKind == PageKind.Fleet;
            IsPeersSelected = pageKind == PageKind.Peers;
            IsBlocksSelected = pageKind == PageKind.Blocks;
            IsVariablesSelected = pageKind == PageKind.Variables;
            IsNetworkSelected = pageKind == PageKind.Network;
            IsPushSelected = pageKind == PageKind.Push;
            IsStatusSelected = pageKind == PageKind.Status;
            IsAuditSelected = pageKind == PageKind.Audit;
            IsSecuritySelected = pageKind == PageKind.Security;
            IsSettingsSelected = pageKind == PageKind.Settings;
        }

        private void OnPeerOpenBlockRequested(BlockRowViewModel block)
        {
            _blocks.SelectedScopeFilter = ScopeFilterOption.Default;
            _blocks.SelectedBlock = block;
            SetCurrentPage(_blocks, PageKind.Blocks);
        }

        private void OnOpenGenerationRequested(object? sender, long generation)
        {
            _audit.SelectGeneration(generation);
            SetCurrentPage(_audit, PageKind.Audit);
        }

        private void OnFleetPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(FleetViewModel.SelectedNode) || _syncingNodeSelection)
            {
                return;
            }

            _syncingNodeSelection = true;
            try
            {
                _blocks.SelectedNodeName = _fleet.SelectedNode?.Name;
                _variables.SelectedNodeName = _fleet.SelectedNode?.Name;
                _push.SelectedNodeName = _fleet.SelectedNode?.Name;
                _network.SelectedNodeName = _fleet.SelectedNode?.Name;
            }
            finally
            {
                _syncingNodeSelection = false;
            }
        }

        private void OnBlocksPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(BirdBlocksViewModel.SelectedNodeName) || _syncingNodeSelection)
            {
                return;
            }

            _syncingNodeSelection = true;
            try
            {
                _fleet.SelectedNode = _fleet.Nodes.FirstOrDefault(
                    node => string.Equals(node.Name, _blocks.SelectedNodeName, StringComparison.Ordinal));
                _variables.SelectedNodeName = _blocks.SelectedNodeName;
                _push.SelectedNodeName = _blocks.SelectedNodeName;
                _network.SelectedNodeName = _blocks.SelectedNodeName;
            }
            finally
            {
                _syncingNodeSelection = false;
            }
        }

        private void OnVariablesPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(NodeVariablesViewModel.SelectedNodeName) || _syncingNodeSelection)
            {
                return;
            }

            _syncingNodeSelection = true;
            try
            {
                _fleet.SelectedNode = _fleet.Nodes.FirstOrDefault(
                    node => string.Equals(node.Name, _variables.SelectedNodeName, StringComparison.Ordinal));
                _blocks.SelectedNodeName = _variables.SelectedNodeName;
                _push.SelectedNodeName = _variables.SelectedNodeName;
                _network.SelectedNodeName = _variables.SelectedNodeName;
            }
            finally
            {
                _syncingNodeSelection = false;
            }
        }

        private void OnPushPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(PushViewModel.SelectedNodeName) || _syncingNodeSelection)
            {
                return;
            }

            _syncingNodeSelection = true;
            try
            {
                _blocks.SelectedNodeName = _push.SelectedNodeName;
                _variables.SelectedNodeName = _push.SelectedNodeName;
                _network.SelectedNodeName = _push.SelectedNodeName;
                _fleet.SelectedNode = _fleet.Nodes.FirstOrDefault(
                    node => string.Equals(node.Name, _push.SelectedNodeName, StringComparison.Ordinal));
            }
            finally
            {
                _syncingNodeSelection = false;
            }
        }

        private void OnBlocksChanged(object? sender, EventArgs e)
        {
            _fleet.Load(_project.Snapshot);
            _push.Load(_project.Snapshot);
            RefreshCommandStates();
        }

        private void OnNodesChanged(object? sender, EventArgs e)
        {
            _blocks.Load(_project.Snapshot);
            _variables.Load(_project.Snapshot);
            _push.Load(_project.Snapshot);
            _network.Load(_project.Snapshot);
            RefreshCommandStates();
        }

        private void OnProjectSaved(object? sender, EventArgs e)
        {
            IsProjectDirty = _project.IsDirty;
            StatusText = _project.StatusMessage;
            _fleet.Load(_project.Snapshot);
            _variables.Load(_project.Snapshot);
            _push.Load(_project.Snapshot);
            RefreshCommandStates();
        }

        private void OnProjectDirtyChanged(object? sender, EventArgs e)
        {
            IsProjectDirty = _project.IsDirty;
            if (_project.IsDirty)
            {
                StatusText = "配置已修改，尚未保存。";
            }

            RefreshCommandStates();
        }

        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            UpdateConnectionState();
        }

        private void OnThemeChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(IsDarkTheme));
            _settingsViewModel.SyncTheme();
        }

        private void UpdateConnectionState()
        {
            IsConnected = _connection.IsConnected;
            ConnectionSummary = IsConnected
                ? "已连接 " + (string.IsNullOrWhiteSpace(_connection.NodeName) ? "daemon" : _connection.NodeName)
                : "未连接 daemon";
            SessionSecurityText = IsConnected ? "X25519 · AES-GCM 会话" : "未连接 · 本机编辑";
            RefreshCommandStates();
        }

        [RelayCommand]
        private void ToggleTheme()
        {
            var nextTheme = ThemeManager.IsDark(_settings.Theme)
                ? AppSettings.ThemeLight
                : AppSettings.ThemeDark;
            _settings.Theme = nextTheme;
            ThemeManager.Apply(nextTheme);
            var status = nextTheme == AppSettings.ThemeDark ? "已切换到深色主题。" : "已切换到浅色主题。";
            try
            {
                _settings.Save();
                StatusText = status;
            }
            catch (Exception ex)
            {
                StatusText = status + " 主题偏好保存失败：" + ex.Message;
            }
        }

        private void UpdateProjectStateText()
        {
            ProjectStateText = !IsProjectLoaded
                ? "未加载项目"
                : IsProjectDirty
                    ? "有未保存的更改"
                    : "项目已保存";
        }

        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommandStates();
        }

        partial void OnIsProjectLoadedChanged(bool value)
        {
            UpdateProjectStateText();
            RefreshCommandStates();
        }

        partial void OnIsProjectDirtyChanged(bool value)
        {
            UpdateProjectStateText();
            RefreshCommandStates();
        }

        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommandStates();
        }

        private void RefreshCommandStates()
        {
            ImportProjectCommand.NotifyCanExecuteChanged();
            OpenProjectCommand.NotifyCanExecuteChanged();
            SaveProjectCommand.NotifyCanExecuteChanged();
            ShowPushCommand.NotifyCanExecuteChanged();
            ShowStatusCommand.NotifyCanExecuteChanged();
            ShowAuditCommand.NotifyCanExecuteChanged();
            ShowSecurityCommand.NotifyCanExecuteChanged();
        }
    }
}
