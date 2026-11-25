using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Audit and generation page: hash-chained audit entries with chain verification, the stored
    /// generation list, per-generation block content and rollback to a previous generation.
    /// </summary>
    public sealed partial class AuditViewModel : ObservableObject, IDisposable
    {
        private const int MaxBlobHashesPerRequest = 200;

        private readonly IConnectionService _connection;
        private readonly IDialogService _dialogs;
        private bool _disposed;

        [ObservableProperty]
        private string _monthText = DateTime.UtcNow.ToString("yyyyMM", CultureInfo.InvariantCulture);

        [ObservableProperty]
        private string _limitText = "200";

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _connectionSummary = "未连接 daemon";

        [ObservableProperty]
        private string _statusText = "连接 daemon 后可查询审计哈希链与历史代次。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private bool _hasChain;

        [ObservableProperty]
        private bool _chainValid;

        [ObservableProperty]
        private bool _chainInvalid;

        [ObservableProperty]
        private string _chainSummary = "尚未拉取审计。";

        [ObservableProperty]
        private string _auditSummary = "尚未拉取审计。";

        [ObservableProperty]
        private string _generationSummary = "尚未拉取代次。";

        [ObservableProperty]
        private GenerationRowViewModel? _selectedGeneration;

        [ObservableProperty]
        private string _generationDetail = string.Empty;

        [ObservableProperty]
        private bool _hasGenerationDetail;

        [ObservableProperty]
        private string _generationContentSummary = "选择代次后可查看该代次的块内容（/v1/files）。";

        public AuditViewModel(IConnectionService connection, IDialogService dialogs)
        {
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(dialogs);

            _connection = connection;
            _dialogs = dialogs;
            _connection.ConnectionChanged += OnConnectionChanged;
            UpdateConnectionState();
        }

        public ObservableCollection<AuditRowViewModel> AuditEntries { get; } = [];

        public ObservableCollection<GenerationRowViewModel> Generations { get; } = [];

        public ObservableCollection<GenerationFileRowViewModel> GenerationFiles { get; } = [];

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.ConnectionChanged -= OnConnectionChanged;
        }

        /// <summary>
        /// Selects a generation if the list already contains it. Used by cross-page navigation from
        /// the status page history rows.
        /// </summary>
        public void SelectGeneration(long generation)
        {
            var match = Generations.FirstOrDefault(row => row.Generation == generation);
            if (match is not null)
            {
                SelectedGeneration = match;
            }
        }

        [RelayCommand(CanExecute = nameof(CanRefresh))]
        private async Task RefreshAsync()
        {
            IsBusy = true;
            ClearError();
            StatusText = "正在拉取审计与代次 ...";
            var errors = new List<string>();
            try
            {
                await RefreshAuditAsync(errors);
                await RefreshGenerationsAsync(errors);
                if (errors.Count == 0)
                {
                    StatusText = $"已刷新（{DateTime.Now:HH:mm:ss}）。";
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

        [RelayCommand(CanExecute = nameof(CanUseGeneration))]
        private async Task LoadGenerationContentAsync()
        {
            var generation = SelectedGeneration;
            if (generation is null)
            {
                return;
            }

            IsBusy = true;
            ClearError();
            GenerationContentSummary = $"正在读取代次 {generation.GenerationLabel} 的块内容 ...";
            try
            {
                var record = await _connection.GetGenerationAsync(generation.Generation, CancellationToken.None);
                GenerationDetail = DescribeGeneration(record);
                HasGenerationDetail = true;

                var hashes = record.Blocks
                    .Select(static block => block.Sha256)
                    .Concat(record.Assets.Select(static asset => asset.Sha256))
                    .Where(static hash => !string.IsNullOrWhiteSpace(hash))
                    .Distinct(StringComparer.Ordinal)
                    .Take(MaxBlobHashesPerRequest)
                    .ToList();

                GenerationFiles.Clear();
                if (hashes.Count == 0)
                {
                    GenerationContentSummary = "该代次没有可读取的块或资产。";
                    return;
                }

                var blobs = await _connection.GetFilesAsync(hashes, CancellationToken.None);
                foreach (var block in record.Blocks)
                {
                    GenerationFiles.Add(new GenerationFileRowViewModel(
                        block.Id,
                        "块",
                        DecodeBlob(blobs, block.Sha256),
                        block.Sha256));
                }

                foreach (var asset in record.Assets)
                {
                    GenerationFiles.Add(new GenerationFileRowViewModel(
                        asset.Id,
                        "资产",
                        DecodeBlob(blobs, asset.Sha256),
                        asset.Sha256));
                }

                var missing = hashes.Count(hash => !blobs.ContainsKey(hash));
                GenerationContentSummary = missing == 0
                    ? $"已读取 {record.Blocks.Count} 个块与 {record.Assets.Count} 个资产的内容。"
                    : $"有 {missing} 个内容在节点 blob 库中已缺失（无法预览全部内容）。";
                StatusText = "代次内容已加载。";
            }
            catch (Exception exception)
            {
                SetError("读取代次内容失败：" + ConnectionErrors.Describe(exception));
                GenerationContentSummary = "读取失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanRollback))]
        private async Task RollbackToGenerationAsync()
        {
            var generation = SelectedGeneration;
            if (generation is null)
            {
                return;
            }

            var confirmed = await _dialogs.ConfirmAsync(
                "按代次回滚",
                $"将把节点代次 {generation.GenerationLabel} 的块与资源重新 apply 一次。\n\n" +
                "这会生成一个新代次，并可能触发现有接口的 commit-confirm；请确认这是你要回退到的内容。",
                "重新应用该代次",
                "取消");
            if (!confirmed)
            {
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = $"正在以代次 {generation.GenerationLabel} 重新应用 ...";
            try
            {
                var operation = await _connection.RollbackToGenerationAsync(generation.Generation, CancellationToken.None);
                StatusText = $"代次回滚操作 {ViewModelFormat.ShortId(operation.Id)}：{OperationStateLabel(operation.State)}。";
                if (!string.IsNullOrWhiteSpace(operation.Error))
                {
                    SetError("代次回滚返回错误：" + operation.Error);
                }

                await RefreshAsync();
            }
            catch (Exception exception)
            {
                SetError("代次回滚失败：" + ConnectionErrors.Describe(exception));
                StatusText = "代次回滚失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        partial void OnSelectedGenerationChanged(GenerationRowViewModel? value)
        {
            HasGenerationDetail = false;
            GenerationDetail = string.Empty;
            GenerationFiles.Clear();
            GenerationContentSummary = value is null
                ? "选择代次后可查看该代次的块内容（/v1/files）。"
                : "点击“读取块内容”后通过 /v1/files 拉取该代次的块与资产。";
            RefreshCommands();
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

        private bool CanUseGeneration()
        {
            return IsConnected && !IsBusy && SelectedGeneration is not null;
        }

        private bool CanRollback()
        {
            return CanUseGeneration();
        }

        private void RefreshCommands()
        {
            RefreshCommand.NotifyCanExecuteChanged();
            LoadGenerationContentCommand.NotifyCanExecuteChanged();
            RollbackToGenerationCommand.NotifyCanExecuteChanged();
        }

        private async Task RefreshAuditAsync(List<string> errors)
        {
            try
            {
                var limit = ParseLimit(LimitText, 200);
                var month = NormalizeMonth(MonthText);
                var response = await _connection.GetAuditAsync(month, limit, CancellationToken.None);
                AuditEntries.Clear();
                foreach (var entry in response.Entries)
                {
                    AuditEntries.Add(new AuditRowViewModel(entry));
                }

                HasChain = true;
                ChainValid = response.ChainValid;
                ChainInvalid = !response.ChainValid;
                ChainSummary = response.ChainValid
                    ? $"哈希链校验通过 · {response.ChainLength.ToString(CultureInfo.InvariantCulture)} 行"
                    : "哈希链校验失败：" + (string.IsNullOrWhiteSpace(response.ChainError) ? "检测到行被篡改或缺失。" : response.ChainError);
                AuditSummary = response.Entries.Count == 0
                    ? $"月份 {month} 没有审计记录。"
                    : $"月份 {month} · {response.Entries.Count.ToString(CultureInfo.InvariantCulture)} 条";
            }
            catch (Exception exception)
            {
                errors.Add("审计：" + ConnectionErrors.Describe(exception));
                ChainSummary = "审计不可用：" + ConnectionErrors.Describe(exception);
            }
        }

        private async Task RefreshGenerationsAsync(List<string> errors)
        {
            try
            {
                var generations = await _connection.GetGenerationsAsync(limit: 50, CancellationToken.None);
                var previous = SelectedGeneration?.Generation;
                Generations.Clear();
                foreach (var summary in generations)
                {
                    Generations.Add(new GenerationRowViewModel(summary));
                }

                SelectedGeneration = previous is { } value
                    ? Generations.FirstOrDefault(row => row.Generation == value) ?? Generations.FirstOrDefault()
                    : Generations.FirstOrDefault();
                GenerationSummary = Generations.Count == 0
                    ? "节点上没有保存的代次。"
                    : $"共 {Generations.Count.ToString(CultureInfo.InvariantCulture)} 个代次（最新 {Generations[0].GenerationLabel}）";
            }
            catch (Exception exception)
            {
                errors.Add("代次：" + ConnectionErrors.Describe(exception));
                GenerationSummary = "代次不可用：" + ConnectionErrors.Describe(exception);
            }
        }

        private static string DescribeGeneration(GenerationRecord record)
        {
            var builder = new StringBuilder();
            builder.Append("代次：        ").Append(record.Generation.ToString(CultureInfo.InvariantCulture)).AppendLine();
            builder.Append("代次 ID：     ").AppendLine(record.GenerationId);
            builder.Append("创建时间：    ").AppendLine(ViewModelFormat.Time(record.CreatedAt));
            builder.Append("操作者：      ").AppendLine(record.Actor);
            builder.Append("bird.conf：   ").AppendLine(record.BirdConfHash);
            builder.Append("块 / 资产：   ")
                .Append(record.Blocks.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" / ")
                .Append(record.Assets.Count.ToString(CultureInfo.InvariantCulture))
                .AppendLine();
            if (record.DisabledGlobalBlockIds.Count > 0)
            {
                builder.Append("禁用全局块：  ").AppendLine(string.Join(", ", record.DisabledGlobalBlockIds));
            }

            builder.Append("接口 / 隧道： ")
                .Append(record.Resources.Interfaces.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" / ")
                .Append(record.Resources.Tunnels.Count.ToString(CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        private static string DecodeBlob(IReadOnlyDictionary<string, byte[]> blobs, string sha256)
        {
            if (string.IsNullOrWhiteSpace(sha256) || !blobs.TryGetValue(sha256, out var content))
            {
                return "（内容缺失）";
            }

            try
            {
                return Encoding.UTF8.GetString(content);
            }
            catch (DecoderFallbackException)
            {
                return "（二进制内容，无法预览）";
            }
        }

        private static string NormalizeMonth(string text)
        {
            var trimmed = text.Trim();
            if (DateTime.TryParseExact(
                    trimmed,
                    "yyyyMM",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out var parsed))
            {
                return parsed.ToString("yyyyMM", CultureInfo.InvariantCulture);
            }

            return DateTime.UtcNow.ToString("yyyyMM", CultureInfo.InvariantCulture);
        }

        private static int ParseLimit(string text, int fallback)
        {
            return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? Math.Clamp(value, 1, 1000)
                : fallback;
        }

        private static string OperationStateLabel(OperationState state)
        {
            return state switch
            {
                OperationState.Queued => "排队中",
                OperationState.Validating => "校验中",
                OperationState.Applying => "应用中",
                OperationState.AwaitingConfirmation => "等待确认",
                OperationState.Succeeded => "成功",
                OperationState.Failed => "失败",
                OperationState.RolledBack => "已回滚",
                OperationState.RollbackFailed => "回滚失败",
                _ => state.ToString()
            };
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
                StatusText = "连接已断开，无法查询审计与代次。";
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
    }
}
