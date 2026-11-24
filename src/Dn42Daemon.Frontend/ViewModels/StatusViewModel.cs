using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class StatusViewModel : ObservableObject, IDisposable
    {
        private readonly IDaemonConnection _connection;
        private bool _disposed;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _connectionSummary = "未连接 daemon";

        [ObservableProperty]
        private string _statusText = "连接 daemon 后可查看 BIRD 运行状态、协议与历史。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private bool _hasBirdStatus;

        [ObservableProperty]
        private string _birdVersion = "—";

        [ObservableProperty]
        private string _routerId = "—";

        [ObservableProperty]
        private string _serverTime = "—";

        [ObservableProperty]
        private string _lastReconfiguration = "—";

        [ObservableProperty]
        private string _uptime = "—";

        [ObservableProperty]
        private string _birdRaw = string.Empty;

        [ObservableProperty]
        private bool _hasBirdRaw;

        [ObservableProperty]
        private bool _showBirdRaw;

        [ObservableProperty]
        private string _protocolSummary = "尚未拉取协议。";

        [ObservableProperty]
        private string _historySummary = "尚未拉取历史。";

        public StatusViewModel(IDaemonConnection connection)
        {
            ArgumentNullException.ThrowIfNull(connection);
            _connection = connection;
            _connection.ConnectionChanged += OnConnectionChanged;
            UpdateConnectionState();
        }

        public ObservableCollection<ProtocolRowViewModel> Protocols { get; } = [];

        public ObservableCollection<HistoryRowViewModel> History { get; } = [];

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.ConnectionChanged -= OnConnectionChanged;
        }

        [RelayCommand(CanExecute = nameof(CanRefresh))]
        private async Task RefreshAsync()
        {
            if (!IsConnected)
            {
                SetError("尚未连接 daemon，请先在“连接 daemon”页面建立连接。");
                return;
            }

            IsBusy = true;
            var errors = new List<string>();
            StatusText = "正在刷新运行状态 ...";
            try
            {
                await RefreshBirdStatusAsync(errors);
                await RefreshProtocolsAsync(errors);
                await RefreshHistoryAsync(errors);

                if (errors.Count == 0)
                {
                    ClearError();
                    StatusText = $"已刷新运行状态（{DateTime.Now:HH:mm:ss}）。";
                }
                else
                {
                    SetError(string.Join(Environment.NewLine, errors));
                    StatusText = "刷新完成，但部分数据获取失败。";
                }
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommands();
        }

        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommands();
        }

        private bool CanRefresh()
        {
            return IsConnected && !IsBusy;
        }

        private void RefreshCommands()
        {
            RefreshCommand.NotifyCanExecuteChanged();
        }

        private async Task RefreshBirdStatusAsync(List<string> errors)
        {
            try
            {
                var status = await _connection.GetBirdStatusAsync(CancellationToken.None);
                BirdVersion = ValueOrDash(status.Version);
                RouterId = ValueOrDash(status.RouterId);
                ServerTime = ValueOrDash(status.ServerTime);
                LastReconfiguration = ValueOrDash(status.LastReconfiguration);
                Uptime = ValueOrDash(status.Uptime);
                BirdRaw = status.Raw;
                HasBirdRaw = !string.IsNullOrWhiteSpace(status.Raw);
                HasBirdStatus = true;
            }
            catch (Exception exception)
            {
                errors.Add("BIRD 状态：" + ConnectionErrors.Describe(exception));
            }
        }

        private async Task RefreshProtocolsAsync(List<string> errors)
        {
            try
            {
                var protocols = await _connection.GetBirdProtocolsAsync(
                    includeAll: false,
                    protocolName: null,
                    CancellationToken.None);
                Protocols.Clear();
                foreach (var protocol in protocols)
                {
                    Protocols.Add(new ProtocolRowViewModel(protocol));
                }

                ProtocolSummary = protocols.Count == 0
                    ? "BIRD 未返回协议。"
                    : $"{protocols.Count} 个协议 · 其中 {protocols.Count(static protocol => string.Equals(protocol.State, "up", StringComparison.OrdinalIgnoreCase))} 个 up";
            }
            catch (Exception exception)
            {
                errors.Add("协议列表：" + ConnectionErrors.Describe(exception));
            }
        }

        private async Task RefreshHistoryAsync(List<string> errors)
        {
            try
            {
                var history = await _connection.GetHistoryAsync(limit: 20, CancellationToken.None);
                History.Clear();
                foreach (var entry in history)
                {
                    History.Add(new HistoryRowViewModel(entry));
                }

                HistorySummary = history.Count == 0
                    ? "暂无操作历史。"
                    : $"最近 {history.Count} 条操作记录";
            }
            catch (Exception exception)
            {
                errors.Add("操作历史：" + ConnectionErrors.Describe(exception));
            }
        }

        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            UpdateConnectionState();
        }

        private void UpdateConnectionState()
        {
            IsConnected = _connection.IsConnected;
            ConnectionSummary = IsConnected
                ? "已连接 " + (string.IsNullOrWhiteSpace(_connection.NodeName) ? "daemon" : _connection.NodeName)
                : "未连接 daemon";
            if (!IsConnected)
            {
                StatusText = "连接已断开，无法刷新运行状态。";
            }

            RefreshCommands();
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

        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }
    }
}
