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
    /// <summary>
    /// View model that manages main Window state and user interactions.
    /// </summary>
    public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
    {
        /// <summary>
        /// Backing field that stores the project.
        /// </summary>
        private readonly IProjectService _project;
        /// <summary>
        /// Backing field that stores the settings.
        /// </summary>
        private readonly AppSettings _settings;
        /// <summary>
        /// Backing field that stores the dialogs.
        /// </summary>
        private readonly IDialogService _dialogs;
        /// <summary>
        /// Backing field that stores the connection.
        /// </summary>
        private readonly IConnectionService _connection;
        /// <summary>
        /// Backing field that stores the fleet.
        /// </summary>
        private readonly FleetViewModel _fleet;
        /// <summary>
        /// Backing field that stores the peers.
        /// </summary>
        private readonly PeersViewModel _peers;
        /// <summary>
        /// Backing field that stores the blocks.
        /// </summary>
        private readonly BirdBlocksViewModel _blocks;
        /// <summary>
        /// Backing field that stores the variables.
        /// </summary>
        private readonly NodeVariablesViewModel _variables;
        /// <summary>
        /// Backing field that stores the settings View Model.
        /// </summary>
        private readonly SettingsViewModel _settingsViewModel;
        /// <summary>
        /// Backing field that stores the push.
        /// </summary>
        private readonly PushViewModel _push;
        /// <summary>
        /// Backing field that stores the status.
        /// </summary>
        private readonly StatusViewModel _status;
        /// <summary>
        /// Backing field that stores the network.
        /// </summary>
        private readonly NetworkViewModel _network;
        /// <summary>
        /// Backing field that stores the audit.
        /// </summary>
        private readonly AuditViewModel _audit;
        /// <summary>
        /// Backing field that stores the security.
        /// </summary>
        private readonly SecurityViewModel _security;
        /// <summary>
        /// Backing field that stores the syncing Node Selection.
        /// </summary>
        private bool _syncingNodeSelection;
        /// <summary>
        /// Backing field that stores the disposed.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Defines the supported page Kind values.
        /// </summary>
        private enum PageKind
        {
            /// <summary>
            /// Represents the fleet value.
            /// </summary>
            Fleet,
            /// <summary>
            /// Represents the peers value.
            /// </summary>
            Peers,
            /// <summary>
            /// Represents the blocks value.
            /// </summary>
            Blocks,
            /// <summary>
            /// Represents the variables value.
            /// </summary>
            Variables,
            /// <summary>
            /// Represents the network value.
            /// </summary>
            Network,
            /// <summary>
            /// Represents the push value.
            /// </summary>
            Push,
            /// <summary>
            /// Represents the status value.
            /// </summary>
            Status,
            /// <summary>
            /// Represents the audit value.
            /// </summary>
            Audit,
            /// <summary>
            /// Represents the security value.
            /// </summary>
            Security,
            /// <summary>
            /// Represents the settings value.
            /// </summary>
            Settings
        }

        /// <summary>
        /// Backing field for the current Page observable property.
        /// </summary>
        [ObservableProperty]
        private object? _currentPage;

        /// <summary>
        /// Backing field for the is Fleet Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isFleetSelected = true;

        /// <summary>
        /// Backing field for the is Peers Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isPeersSelected;

        /// <summary>
        /// Backing field for the is Blocks Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isBlocksSelected;

        /// <summary>
        /// Backing field for the is Variables Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isVariablesSelected;

        /// <summary>
        /// Backing field for the is Network Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isNetworkSelected;

        /// <summary>
        /// Backing field for the is Push Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isPushSelected;

        /// <summary>
        /// Backing field for the is Status Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isStatusSelected;

        /// <summary>
        /// Backing field for the is Audit Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isAuditSelected;

        /// <summary>
        /// Backing field for the is Security Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isSecuritySelected;

        /// <summary>
        /// Backing field for the is Settings Selected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isSettingsSelected;

        /// <summary>
        /// Backing field for the is Connected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isConnected;

        /// <summary>
        /// Backing field for the connection Summary observable property.
        /// </summary>
        [ObservableProperty]
        private string _connectionSummary = "未连接 daemon";

        /// <summary>
        /// Backing field for the project Name observable property.
        /// </summary>
        [ObservableProperty]
        private string _projectName = "未加载项目";

        /// <summary>
        /// Backing field for the project Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _projectPath = "请导入 refs 或打开已有项目";

        /// <summary>
        /// Backing field for the status Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusText = "就绪";

        /// <summary>
        /// Backing field for the project State Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _projectStateText = "未加载项目";

        /// <summary>
        /// Backing field for the session Security Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _sessionSecurityText = "未连接 · 本机编辑";

        /// <summary>
        /// Backing field for the is Busy observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isBusy;

        /// <summary>
        /// Backing field for the is Project Loaded observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isProjectLoaded;

        /// <summary>
        /// Backing field for the is Project Dirty observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isProjectDirty;

        /// <summary>
        /// Initializes a new instance of the MainWindowViewModel class.
        /// </summary>
        /// <param name="project">The project to use.</param>
        /// <param name="settings">The settings.</param>
        /// <param name="dialogs">The dialogs.</param>
        /// <param name="connection">The connection.</param>
        /// <param name="fleet">The fleet.</param>
        /// <param name="peers">The peers.</param>
        /// <param name="blocks">The blocks.</param>
        /// <param name="variables">The variables.</param>
        /// <param name="settingsViewModel">The settings View Model.</param>
        /// <param name="push">The push.</param>
        /// <param name="status">The status.</param>
        /// <param name="network">The network.</param>
        /// <param name="audit">The audit.</param>
        /// <param name="security">The security.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

        /// <summary>
        /// Gets or sets the fleet.
        /// </summary>
        public FleetViewModel Fleet => _fleet;

        /// <summary>
        /// Gets or sets the peers.
        /// </summary>
        public PeersViewModel Peers => _peers;

        /// <summary>
        /// Gets or sets the blocks.
        /// </summary>
        public BirdBlocksViewModel Blocks => _blocks;

        /// <summary>
        /// Gets or sets the variables.
        /// </summary>
        public NodeVariablesViewModel Variables => _variables;

        /// <summary>
        /// Gets or sets the settings.
        /// </summary>
        public SettingsViewModel Settings => _settingsViewModel;

        /// <summary>
        /// Gets or sets the push.
        /// </summary>
        public PushViewModel Push => _push;

        /// <summary>
        /// Gets or sets the status.
        /// </summary>
        public StatusViewModel Status => _status;

        /// <summary>
        /// Gets or sets the network.
        /// </summary>
        public NetworkViewModel Network => _network;

        /// <summary>
        /// Gets or sets the audit.
        /// </summary>
        public AuditViewModel Audit => _audit;

        /// <summary>
        /// Gets or sets the security.
        /// </summary>
        public SecurityViewModel Security => _security;

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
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

        /// <summary>
        /// Shows the fleet.
        /// </summary>
        [RelayCommand]
        private void ShowFleet()
        {
            SetCurrentPage(_fleet, PageKind.Fleet);
        }

        /// <summary>
        /// Shows the peers.
        /// </summary>
        [RelayCommand]
        private void ShowPeers()
        {
            SetCurrentPage(_peers, PageKind.Peers);
            _peers.Activate();
        }

        /// <summary>
        /// Shows the blocks.
        /// </summary>
        [RelayCommand]
        private void ShowBlocks()
        {
            SetCurrentPage(_blocks, PageKind.Blocks);
        }

        /// <summary>
        /// Shows the variables.
        /// </summary>
        [RelayCommand]
        private void ShowVariables()
        {
            SetCurrentPage(_variables, PageKind.Variables);
        }

        /// <summary>
        /// Shows the network.
        /// </summary>
        [RelayCommand]
        private void ShowNetwork()
        {
            SetCurrentPage(_network, PageKind.Network);
        }

        /// <summary>
        /// Shows the push.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowPush()
        {
            SetCurrentPage(_push, PageKind.Push);
        }

        /// <summary>
        /// Shows the status.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowStatus()
        {
            SetCurrentPage(_status, PageKind.Status);
        }

        /// <summary>
        /// Shows the audit.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowAudit()
        {
            SetCurrentPage(_audit, PageKind.Audit);
        }

        /// <summary>
        /// Shows the security.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanShowConnectedPage))]
        private void ShowSecurity()
        {
            SetCurrentPage(_security, PageKind.Security);
        }

        /// <summary>
        /// Shows the settings.
        /// </summary>
        [RelayCommand]
        private void ShowSettings()
        {
            SetCurrentPage(_settingsViewModel, PageKind.Settings);
        }

        /// <summary>
        /// Performs import Project.
        /// </summary>
        /// <returns>The task.</returns>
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

        /// <summary>
        /// Opens the project.
        /// </summary>
        /// <returns>The task.</returns>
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

        /// <summary>
        /// Saves the project.
        /// </summary>
        /// <returns>The task.</returns>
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

        /// <summary>
        /// Performs pick Folder Async.
        /// </summary>
        /// <param name="title">The title.</param>
        /// <param name="initialPath">The optional initial Path.</param>
        /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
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

        /// <summary>
        /// Determines whether start Operation.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanStartOperation()
        {
            return !IsBusy;
        }

        /// <summary>
        /// Determines whether save Project.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanSaveProject()
        {
            return _project.IsLoaded && _project.IsDirty && !IsBusy;
        }

        /// <summary>
        /// Determines whether show Connected Page.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanShowConnectedPage()
        {
            return IsConnected && !IsBusy;
        }

        /// <summary>
        /// Performs run Project Operation Async.
        /// </summary>
        /// <param name="operation">The operation.</param>
        /// <param name="workingStatus">The working Status.</param>
        /// <returns>The task&lt;bool&gt;.</returns>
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

        /// <summary>
        /// Attempts to auto Load.
        /// </summary>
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

        /// <summary>
        /// Applies the loaded Project.
        /// </summary>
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

        /// <summary>
        /// Attempts to persist Settings.
        /// </summary>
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

        /// <summary>
        /// Sets the current Page.
        /// </summary>
        /// <param name="page">The page.</param>
        /// <param name="pageKind">The page Kind.</param>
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

        /// <summary>
        /// Handles the peer Open Block Requested event or notification.
        /// </summary>
        /// <param name="block">The block.</param>
        private void OnPeerOpenBlockRequested(BlockRowViewModel block)
        {
            _blocks.SelectedScopeFilter = ScopeFilterOption.Default;
            _blocks.SelectedBlock = block;
            SetCurrentPage(_blocks, PageKind.Blocks);
        }

        /// <summary>
        /// Handles the open Generation Requested event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="generation">The generation.</param>
        private void OnOpenGenerationRequested(object? sender, long generation)
        {
            _audit.SelectGeneration(generation);
            SetCurrentPage(_audit, PageKind.Audit);
        }

        /// <summary>
        /// Handles the fleet Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Handles the blocks Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Handles the variables Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Handles the push Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Handles the blocks Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnBlocksChanged(object? sender, EventArgs e)
        {
            _fleet.Load(_project.Snapshot);
            _push.Load(_project.Snapshot);
            RefreshCommandStates();
        }

        /// <summary>
        /// Handles the nodes Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnNodesChanged(object? sender, EventArgs e)
        {
            _blocks.Load(_project.Snapshot);
            _variables.Load(_project.Snapshot);
            _push.Load(_project.Snapshot);
            _network.Load(_project.Snapshot);
            RefreshCommandStates();
        }

        /// <summary>
        /// Handles the project Saved event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnProjectSaved(object? sender, EventArgs e)
        {
            IsProjectDirty = _project.IsDirty;
            StatusText = _project.StatusMessage;
            _fleet.Load(_project.Snapshot);
            _variables.Load(_project.Snapshot);
            _push.Load(_project.Snapshot);
            RefreshCommandStates();
        }

        /// <summary>
        /// Handles the project Dirty Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnProjectDirtyChanged(object? sender, EventArgs e)
        {
            IsProjectDirty = _project.IsDirty;
            if (_project.IsDirty)
            {
                StatusText = "配置已修改，尚未保存。";
            }

            RefreshCommandStates();
        }

        /// <summary>
        /// Handles the connection Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            UpdateConnectionState();
        }

        /// <summary>
        /// Handles the theme Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnThemeChanged(object? sender, EventArgs e)
        {
            OnPropertyChanged(nameof(IsDarkTheme));
            _settingsViewModel.SyncTheme();
        }

        /// <summary>
        /// Updates the connection State.
        /// </summary>
        private void UpdateConnectionState()
        {
            IsConnected = _connection.IsConnected;
            ConnectionSummary = IsConnected
                ? "已连接 " + (string.IsNullOrWhiteSpace(_connection.NodeName) ? "daemon" : _connection.NodeName)
                : "未连接 daemon";
            SessionSecurityText = IsConnected ? "X25519 · AES-GCM 会话" : "未连接 · 本机编辑";
            RefreshCommandStates();
        }

        /// <summary>
        /// Performs toggle Theme.
        /// </summary>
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

        /// <summary>
        /// Updates the project State Text.
        /// </summary>
        private void UpdateProjectStateText()
        {
            ProjectStateText = !IsProjectLoaded
                ? "未加载项目"
                : IsProjectDirty
                    ? "有未保存的更改"
                    : "项目已保存";
        }

        /// <summary>
        /// Handles the is Busy Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommandStates();
        }

        /// <summary>
        /// Handles the is Project Loaded Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsProjectLoadedChanged(bool value)
        {
            UpdateProjectStateText();
            RefreshCommandStates();
        }

        /// <summary>
        /// Handles the is Project Dirty Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsProjectDirtyChanged(bool value)
        {
            UpdateProjectStateText();
            RefreshCommandStates();
        }

        /// <summary>
        /// Handles the is Connected Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommandStates();
        }

        /// <summary>
        /// Refreshes the command States.
        /// </summary>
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
