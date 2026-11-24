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
        private readonly IProjectService _project;
        private readonly IConnectionService _connection;
        private readonly ConnectionProfileStore _profiles;
        private readonly AppSettings _settings;
        private bool _disposed;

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

        [ObservableProperty]
        private NodeItemViewModel? _selectedNode;

        [ObservableProperty]
        private string _passphrase = string.Empty;

        [ObservableProperty]
        private string _statusText = "选择一个节点查看连接配置。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _hasNode;

        [ObservableProperty]
        private bool _isPgp;

        [ObservableProperty]
        private bool _canConnect;

        [ObservableProperty]
        private string _connectionStateText = "未连接";

        [ObservableProperty]
        private string _addressText = "—";

        [ObservableProperty]
        private string _fingerprintText = "—";

        [ObservableProperty]
        private string _keySourceText = "—";

        [ObservableProperty]
        private string _configurationSourceText = "—";

        private NodeConnectionResolution? _resolution;

        public string NodeName => SelectedNode?.Name ?? "未选择节点";

        public string AuthenticationText => _resolution?.Profile.AuthenticationMethod == AuthenticationMethod.Ssh
            ? "SSH"
            : "OpenPGP";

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

        private bool CanConnectCommand()
        {
            return HasNode && CanConnect && !IsBusy;
        }

        private bool CanTestCommand()
        {
            return HasNode && !IsBusy && _resolution is { HasErrors: false };
        }

        private bool CanDisconnectCommand()
        {
            return HasNode && IsConnected && !IsBusy;
        }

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

        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            RefreshConnectionState();
            RefreshCommands();
        }

        partial void OnSelectedNodeChanged(NodeItemViewModel? value)
        {
            Load(value);
        }

        partial void OnPassphraseChanged(string value)
        {
            OnPropertyChanged(nameof(AuthenticationText));
        }

        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommands();
        }

        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommands();
        }

        private void NotifyDisplayProperties()
        {
            OnPropertyChanged(nameof(NodeName));
            OnPropertyChanged(nameof(AuthenticationText));
            OnPropertyChanged(nameof(IsPgp));
        }

        private void RefreshCommands()
        {
            ConnectCommand.NotifyCanExecuteChanged();
            TestCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
        }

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

        private void SetError(string message)
        {
            ErrorText = message;
            HasError = true;
        }

        private void ClearError()
        {
            ErrorText = string.Empty;
            HasError = false;
        }

        private static string DescribeAddress(ConnectionProfileModel profile)
        {
            return profile.UseSshTunnel
                ? $"{profile.SshUser}@{profile.SshHost}:{profile.SshPort} → 127.0.0.1:{profile.RemotePort}"
                : profile.BaseUrl;
        }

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

        private static string Shorten(string value)
        {
            var normalized = value.Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace(":", string.Empty, StringComparison.Ordinal)
                .ToUpperInvariant();
            return normalized.Length <= 16 ? normalized : normalized[..8] + "…" + normalized[^8..];
        }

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
