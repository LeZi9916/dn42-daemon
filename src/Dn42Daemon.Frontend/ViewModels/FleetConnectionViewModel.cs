using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Connection controls embedded in the Fleet page. It resolves the selected node's
    /// connection settings, creates a transient client identity, and keeps the passphrase
    /// out of persisted project/settings data.
    /// </summary>
    public sealed partial class FleetConnectionViewModel : ObservableObject, IDisposable
    {
        /// <summary>
        /// Backing field that stores the project.
        /// </summary>
        private readonly IProjectService _project;
        /// <summary>
        /// Backing field that stores the connection.
        /// </summary>
        private readonly IConnectionService _connection;
        /// <summary>
        /// Backing field that stores the profiles.
        /// </summary>
        private readonly ConnectionProfileStore _profiles;
        /// <summary>
        /// Backing field that stores the settings.
        /// </summary>
        private readonly AppSettings _settings;
        /// <summary>
        /// Backing field that stores the disposed.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the FleetConnectionViewModel class.
        /// </summary>
        /// <param name="project">The project to use.</param>
        /// <param name="connection">The connection.</param>
        /// <param name="profiles">The profiles.</param>
        /// <param name="settings">The settings.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public FleetConnectionViewModel(
            IProjectService project,
            IConnectionService connection,
            ConnectionProfileStore profiles,
            AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(profiles);
            ArgumentNullException.ThrowIfNull(settings);

            _project = project;
            _connection = connection;
            _profiles = profiles;
            _settings = settings;
            _connection.ConnectionChanged += OnConnectionChanged;
        }

        /// <summary>
        /// Backing field for the selected Node observable property.
        /// </summary>
        [ObservableProperty]
        private NodeItemViewModel? _selectedNode;

        /// <summary>
        /// Backing field for the passphrase observable property.
        /// </summary>
        [ObservableProperty]
        private string _passphrase = string.Empty;

        /// <summary>
        /// Backing field for the status Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusText = "选择一个节点查看连接配置。";

        /// <summary>
        /// Backing field for the error Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _errorText = string.Empty;

        /// <summary>
        /// Backing field for the has Error observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasError;

        /// <summary>
        /// Backing field for the is Busy observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isBusy;

        /// <summary>
        /// Backing field for the is Connected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isConnected;

        /// <summary>
        /// Backing field for the has Node observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasNode;

        /// <summary>
        /// Backing field for the is Pgp observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isPgp;

        /// <summary>
        /// Backing field for the can Connect observable property.
        /// </summary>
        [ObservableProperty]
        private bool _canConnect;

        /// <summary>
        /// Backing field for the connection State Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _connectionStateText = "未连接";

        /// <summary>
        /// Backing field for the address Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _addressText = "—";

        /// <summary>
        /// Backing field for the fingerprint Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _fingerprintText = "—";

        /// <summary>
        /// Backing field for the key Source Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _keySourceText = "—";

        /// <summary>
        /// Backing field for the configuration Source Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _configurationSourceText = "—";

        /// <summary>
        /// Backing field that stores the resolution.
        /// </summary>
        private NodeConnectionResolution? _resolution;

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        public string NodeName => SelectedNode?.Name ?? "未选择节点";

        /// <summary>
        /// Gets or sets the authentication Text.
        /// </summary>
        public string AuthenticationText => _resolution?.Profile.AuthenticationMethod == AuthenticationMethod.Ssh
            ? "SSH"
            : "OpenPGP";

        /// <summary>
        /// Loads the the value.
        /// </summary>
        /// <param name="node">The node to process.</param>
        public void Load(NodeItemViewModel? node)
        {
            SelectedNode = node;
            Passphrase = string.Empty;
            ClearError();
            _resolution = null;

            HasNode = node is not null;
            if (node is null || _project.Snapshot is null ||
                !_project.Snapshot.Nodes.TryGetValue(node.Name, out var configuration))
            {
                IsConnected = false;
                CanConnect = false;
                ConnectionStateText = "未连接";
                AddressText = "—";
                FingerprintText = "—";
                KeySourceText = "—";
                ConfigurationSourceText = "—";
                StatusText = "选择一节点查看连接配置。";
                NotifyDisplayProperties();
                RefreshCommands();
                return;
            }

            var legacy = _profiles.Find(node.Name);
            _resolution = NodeConnectionResolver.Resolve(configuration, legacy, _settings);
            IsConnected = _connection.IsNodeConnected(node.Name);
            if (IsConnected)
            {
                _connection.SetActiveNode(node.Name);
            }

            IsPgp = _resolution.Profile.AuthenticationMethod != AuthenticationMethod.Ssh;
            ConnectionStateText = IsConnected ? "已连接" : "未连接";
            AddressText = DescribeAddress(_resolution.Profile);
            FingerprintText = Shorten(_resolution.Profile.PinnedPgpFingerprint);
            KeySourceText = DescribeKeySource(_resolution);
            ConfigurationSourceText = legacy is not null ? "节点配置 + 旧本地配置" : "节点配置 + 全局默认";
            StatusText = _resolution.HasErrors
                ? "连接配置不完整，请编辑节点。"
                : IsConnected
                    ? "当前节点已连接。"
                    : "填写节点连接信息后即可连接。";
            CanConnect = !_resolution.HasErrors && !IsConnected;
            SetResolutionIssues(_resolution);
            NotifyDisplayProperties();
            RefreshCommands();
        }

        /// <summary>
        /// Performs connect Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanConnectCommand))]
        private async Task ConnectAsync()
        {
            if (!TryCreateProfile(out var profile) || profile is null)
            {
                return;
            }

            if (!ClientIdentityFactory.TryCreate(profile, Passphrase, out var identity, out var identityError))
            {
                SetError(identityError ?? "无法创建客户端身份。");
                Passphrase = string.Empty;
                return;
            }

            IsBusy = true;
            StatusText = "正在连接 " + NodeName + " ...";
            try
            {
                await _connection.ConnectAsync(
                    profile,
                    identity!,
                    CancellationToken.None,
                    persistLegacyProfile: false);
                _connection.SetActiveNode(NodeName);
                ClearError();
                StatusText = "已连接 " + NodeName + "。";
            }
            catch (Exception exception)
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "连接失败。";
            }
            finally
            {
                Passphrase = string.Empty;
                IsBusy = false;
                RefreshConnectionState();
                RefreshCommands();
            }
        }

        /// <summary>
        /// Performs test Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanTestCommand))]
        private async Task TestAsync()
        {
            if (!TryCreateProfile(out var profile) || profile is null)
            {
                return;
            }

            if (!ClientIdentityFactory.TryCreate(profile, Passphrase, out var identity, out var identityError))
            {
                SetError(identityError ?? "无法创建客户端身份。");
                Passphrase = string.Empty;
                return;
            }

            IsBusy = true;
            StatusText = "正在测试 " + NodeName + " ...";
            try
            {
                await _connection.TestAsync(
                    profile,
                    identity!,
                    CancellationToken.None,
                    persistLegacyProfile: false);
                ClearError();
                StatusText = "连接测试通过：" + NodeName + "。";
            }
            catch (Exception exception)
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "连接测试失败。";
            }
            finally
            {
                Passphrase = string.Empty;
                IsBusy = false;
                RefreshCommands();
            }
        }

        /// <summary>
        /// Performs disconnect Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanDisconnectCommand))]
        private async Task DisconnectAsync()
        {
            if (SelectedNode is null)
            {
                return;
            }

            IsBusy = true;
            StatusText = "正在断开 " + NodeName + " ...";
            try
            {
                await _connection.DisconnectAsync(NodeName);
                ClearError();
                StatusText = "已断开 " + NodeName + "。";
            }
            catch (Exception exception)
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "断开连接失败。";
            }
            finally
            {
                Passphrase = string.Empty;
                IsBusy = false;
                RefreshConnectionState();
                RefreshCommands();
            }
        }

        /// <summary>
        /// Determines whether connect Command.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanConnectCommand()
        {
            return HasNode && CanConnect && !IsBusy;
        }

        /// <summary>
        /// Determines whether test Command.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanTestCommand()
        {
            return HasNode && !IsBusy && _resolution is { HasErrors: false };
        }

        /// <summary>
        /// Determines whether disconnect Command.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanDisconnectCommand()
        {
            return HasNode && IsConnected && !IsBusy;
        }

        /// <summary>
        /// Attempts to create Profile.
        /// </summary>
        /// <param name="profile">The optional profile.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private bool TryCreateProfile(out ConnectionProfileModel? profile)
        {
            profile = _resolution?.Profile;
            if (profile is null || _resolution is null)
            {
                SetError("没有可用的连接配置，请先编辑节点。");
                return false;
            }

            if (_resolution.HasErrors)
            {
                SetError(string.Join(Environment.NewLine, _resolution.Errors.Select(static issue => issue.Message)));
                return false;
            }

            ClearError();
            return true;
        }

        /// <summary>
        /// Refreshes the connection State.
        /// </summary>
        private void RefreshConnectionState()
        {
            if (SelectedNode is null)
            {
                IsConnected = false;
                ConnectionStateText = "未连接";
            }
            else
            {
                IsConnected = _connection.IsNodeConnected(SelectedNode.Name);
                ConnectionStateText = IsConnected ? "已连接" : "未连接";
            }

            CanConnect = HasNode && !IsConnected && _resolution is { HasErrors: false };
            NotifyDisplayProperties();
        }

        /// <summary>
        /// Handles the connection Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            RefreshConnectionState();
            RefreshCommands();
        }

        /// <summary>
        /// Handles the selected Node Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedNodeChanged(NodeItemViewModel? value)
        {
            Load(value);
        }

        /// <summary>
        /// Handles the passphrase Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnPassphraseChanged(string value)
        {
            OnPropertyChanged(nameof(AuthenticationText));
        }

        /// <summary>
        /// Handles the is Busy Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommands();
        }

        /// <summary>
        /// Handles the is Connected Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommands();
        }

        /// <summary>
        /// Raises the display Properties notification.
        /// </summary>
        private void NotifyDisplayProperties()
        {
            OnPropertyChanged(nameof(NodeName));
            OnPropertyChanged(nameof(AuthenticationText));
            OnPropertyChanged(nameof(IsPgp));
        }

        /// <summary>
        /// Refreshes the commands.
        /// </summary>
        private void RefreshCommands()
        {
            ConnectCommand.NotifyCanExecuteChanged();
            TestCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// Sets the resolution Issues.
        /// </summary>
        /// <param name="resolution">The resolution.</param>
        private void SetResolutionIssues(NodeConnectionResolution resolution)
        {
            var errors = resolution.Errors;
            if (errors.Count > 0)
            {
                ErrorText = string.Join(Environment.NewLine, errors.Select(static issue => issue.Message));
                HasError = true;
            }
            else
            {
                ClearError();
            }
        }

        /// <summary>
        /// Sets the error.
        /// </summary>
        /// <param name="message">The message.</param>
        private void SetError(string message)
        {
            ErrorText = message;
            HasError = true;
        }

        /// <summary>
        /// Clears the error.
        /// </summary>
        private void ClearError()
        {
            ErrorText = string.Empty;
            HasError = false;
        }

        /// <summary>
        /// Performs describe Address.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <returns>The string.</returns>
        private static string DescribeAddress(ConnectionProfileModel profile)
        {
            return NodeEndpoint.Describe(profile);
        }

        /// <summary>
        /// Performs describe Key Source.
        /// </summary>
        /// <param name="resolution">The resolution.</param>
        /// <returns>The string.</returns>
        private static string DescribeKeySource(NodeConnectionResolution resolution)
        {
            var pgp = resolution.IsInheritedFromSettings(ConnectionProfileFields.AdminSecretKeyPath)
                ? "PGP 使用全局默认"
                : "PGP 使用节点配置";
            var ssh = resolution.IsInheritedFromSettings(ConnectionProfileFields.SshPrivateKeyPath)
                ? "SSH 使用全局默认"
                : "SSH 使用节点配置";
            return pgp + " · " + ssh;
        }

        /// <summary>
        /// Performs shorten.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The string.</returns>
        private static string Shorten(string value)
        {
            var normalized = value.Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace(":", string.Empty, StringComparison.Ordinal)
                .ToUpperInvariant();
            return normalized.Length <= 16 ? normalized : normalized[..8] + "…" + normalized[^8..];
        }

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
            _connection.ConnectionChanged -= OnConnectionChanged;
        }
    }
}
