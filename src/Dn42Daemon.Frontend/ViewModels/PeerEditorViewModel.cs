using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class PeerEditorViewModel : ObservableObject
    {
        private static readonly string[] s_previewFields =
        [
            nameof(Name),
            nameof(Template),
            nameof(RemoteAddress),
            nameof(RemoteAs),
            nameof(LocalAs),
            nameof(SourceAddress),
            nameof(Description),
            nameof(Passive),
            nameof(Multihop),
            nameof(MultihopHops),
            nameof(Bfd),
            nameof(HoldTime),
            nameof(KeepaliveTime),
            nameof(Ipv4Enabled),
            nameof(Ipv4Table),
            nameof(Ipv4Import),
            nameof(Ipv4Export),
            nameof(Ipv4Extra),
            nameof(Ipv6Enabled),
            nameof(Ipv6Table),
            nameof(Ipv6Import),
            nameof(Ipv6Export),
            nameof(Ipv6Extra),
            nameof(ExtraConfig)
        ];

        private PeerRowViewModel? _peer;
        private BirdPeerValidationContext _context = new();
        private IReadOnlyList<string> _templates = [];
        private bool _isUpdatingPreview;

        public PeerEditorViewModel()
        {
            _isUpdatingPreview = true;
            try
            {
                ClearDraft();
            }
            finally
            {
                _isUpdatingPreview = false;
            }
        }

        public event EventHandler? Saved;

        public event EventHandler? DeleteRequested;

        public event EventHandler? CloseRequested;

        [ObservableProperty]
        private bool _hasPeer;

        [ObservableProperty]
        private bool _isManaged;

        [ObservableProperty]
        private bool _isGlobal;

        [ObservableProperty]
        private string _scopeLabel = string.Empty;

        [ObservableProperty]
        private string _name = string.Empty;

        [ObservableProperty]
        private string? _template;

        [ObservableProperty]
        private bool _enabled;

        [ObservableProperty]
        private string _remoteAddress = string.Empty;

        [ObservableProperty]
        private string _remoteAs = string.Empty;

        [ObservableProperty]
        private string _localAs = string.Empty;

        [ObservableProperty]
        private string _sourceAddress = string.Empty;

        [ObservableProperty]
        private string _description = string.Empty;

        [ObservableProperty]
        private bool _passive;

        [ObservableProperty]
        private bool _multihop;

        [ObservableProperty]
        private string _multihopHops = string.Empty;

        [ObservableProperty]
        private bool _bfd;

        [ObservableProperty]
        private string _holdTime = string.Empty;

        [ObservableProperty]
        private string _keepaliveTime = string.Empty;

        [ObservableProperty]
        private bool _ipv4Enabled;

        [ObservableProperty]
        private string _ipv4Table = string.Empty;

        [ObservableProperty]
        private string _ipv4Import = string.Empty;

        [ObservableProperty]
        private string _ipv4Export = string.Empty;

        [ObservableProperty]
        private string _ipv4Extra = string.Empty;

        [ObservableProperty]
        private bool _ipv6Enabled;

        [ObservableProperty]
        private string _ipv6Table = string.Empty;

        [ObservableProperty]
        private string _ipv6Import = string.Empty;

        [ObservableProperty]
        private string _ipv6Export = string.Empty;

        [ObservableProperty]
        private string _ipv6Extra = string.Empty;

        [ObservableProperty]
        private string _extraConfig = string.Empty;

        [ObservableProperty]
        private string _parseWarning = string.Empty;

        [ObservableProperty]
        private string _statusMessage = "请选择一个 Peer。";

        [ObservableProperty]
        private IReadOnlyList<BirdPeerValidationIssue> _issues = [];

        [ObservableProperty]
        private bool _hasIssues;

        [ObservableProperty]
        private bool _hasErrors;

        [ObservableProperty]
        private bool _isDeleteConfirmVisible;

        [ObservableProperty]
        private string _protocolPreviewText = string.Empty;

        [ObservableProperty]
        private string _protocolPreviewStatus = "填写名称后生成 protocol 预览。";

        [ObservableProperty]
        private string _protocolDiagnosticsText = string.Empty;

        [ObservableProperty]
        private bool _hasProtocolPreviewError;

        public IReadOnlyList<string> Templates => _templates;

        public string LocalAsHint => _context.DefaultLocalAsn is uint value && value > 0
            ? $"留空则继承节点 AS{value}"
            : "留空则继承模板或节点身份";

        public string SourceAddressHint => string.IsNullOrWhiteSpace(_context.DefaultSourceAddress4)
            ? "留空则不显式指定源地址"
            : $"留空则由 BIRD 选择；节点 IPv4 为 {_context.DefaultSourceAddress4}";

        public bool CanApply => HasPeer && IsManaged;

        public bool IsRaw => HasPeer && !IsManaged;

        public string EnabledLabel => IsGlobal ? "全局启用（所有节点）" : "启用此 Peer";

        public void Load(
            PeerRowViewModel? peer,
            BirdPeerValidationContext context,
            IReadOnlyList<string> templates)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(templates);

            _isUpdatingPreview = true;
            try
            {
                _peer = peer;
                _context = context;
                _templates = templates;
                OnPropertyChanged(nameof(Templates));
                OnPropertyChanged(nameof(LocalAsHint));
                OnPropertyChanged(nameof(SourceAddressHint));

                Issues = [];
                HasIssues = false;
                HasErrors = false;
                IsDeleteConfirmVisible = false;

                HasPeer = peer is not null;
                IsManaged = peer?.IsManaged == true;
                IsGlobal = peer?.IsGlobal == true;
                ScopeLabel = peer?.ScopeLabel ?? string.Empty;
                ParseWarning = peer?.ParseWarning ?? string.Empty;
                Enabled = peer?.Block.Enabled ?? false;

                if (peer is null)
                {
                    ClearDraft();
                    StatusMessage = "请选择一个 Peer。";
                    ApplyCommand.NotifyCanExecuteChanged();
                    return;
                }

                if (!IsManaged)
                {
                    ClearDraft();
                    Name = peer.Name;
                    StatusMessage = "该块无法结构化解析，请到 Bird 配置块页面编辑原始内容。";
                    ApplyCommand.NotifyCanExecuteChanged();
                    return;
                }

                LoadDefinition(peer.GetDefinition()!);
                StatusMessage = "修改字段后点击“应用 Peer”。";
                ApplyCommand.NotifyCanExecuteChanged();
            }
            finally
            {
                _isUpdatingPreview = false;
            }

            RefreshProtocolPreview();
        }

        public BirdPeerDefinition BuildDefinition()
        {
            return new BirdPeerDefinition
            {
                Name = Name.Trim(),
                Template = Template?.Trim() ?? string.Empty,
                RemoteAddress = RemoteAddress.Trim(),
                RemoteAs = RemoteAs.Trim(),
                LocalAs = LocalAs.Trim(),
                SourceAddress = SourceAddress.Trim(),
                Description = Description.Trim(),
                Passive = Passive,
                Multihop = Multihop,
                MultihopHops = ParseNullableInt(MultihopHops),
                Bfd = Bfd,
                HoldTime = ParseNullableInt(HoldTime),
                KeepaliveTime = ParseNullableInt(KeepaliveTime),
                Ipv4 = new BirdPeerChannel
                {
                    Enabled = Ipv4Enabled,
                    Table = Ipv4Table.Trim(),
                    Import = Ipv4Import.Trim(),
                    Export = Ipv4Export.Trim(),
                    Extra = Ipv4Extra
                },
                Ipv6 = new BirdPeerChannel
                {
                    Enabled = Ipv6Enabled,
                    Table = Ipv6Table.Trim(),
                    Import = Ipv6Import.Trim(),
                    Export = Ipv6Export.Trim(),
                    Extra = Ipv6Extra
                },
                ExtraConfig = ExtraConfig
            };
        }

        [RelayCommand(CanExecute = nameof(CanApplyCommand))]
        private void Apply()
        {
            if (_peer is null || !_peer.IsManaged)
            {
                return;
            }

            if (!TryParseOptionalNumber(MultihopHops, "多跳跳数", out _) ||
                !TryParseOptionalNumber(HoldTime, "Hold time", out _) ||
                !TryParseOptionalNumber(KeepaliveTime, "Keepalive time", out _))
            {
                return;
            }

            var definition = BuildDefinition();
            var issues = BirdPeerConfigValidator.Validate(definition, _context);
            Issues = issues;
            HasIssues = issues.Count > 0;
            HasErrors = issues.Any(static issue => issue.Severity == BirdPeerValidationSeverity.Error);
            if (HasErrors)
            {
                StatusMessage = "存在 " + issues.Count(static issue => issue.Severity == BirdPeerValidationSeverity.Error) +
                    " 个错误，修正后才能应用。";
                return;
            }

            try
            {
                var content = BirdPeerConfigWriter.Write(definition);
                _peer.Block.Content = content;
                _peer.Block.Enabled = Enabled;
                _peer.Refresh();
                StatusMessage = "已应用到项目；点击顶部“保存项目”写入磁盘。";
                Saved?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                StatusMessage = "应用失败：" + ex.Message;
            }
        }

        [RelayCommand]
        private void Reset()
        {
            if (_peer is null)
            {
                return;
            }

            Load(_peer, _context, _templates);
            StatusMessage = "已还原为当前块内容。";
        }

        [RelayCommand]
        private void ClearTemplate()
        {
            Template = null;
        }

        [RelayCommand(CanExecute = nameof(CanRequestDeleteCommand))]
        private void RequestDelete()
        {
            IsDeleteConfirmVisible = true;
        }

        [RelayCommand]
        private void CancelDelete()
        {
            IsDeleteConfirmVisible = false;
        }

        [RelayCommand]
        private void ConfirmDelete()
        {
            IsDeleteConfirmVisible = false;
            DeleteRequested?.Invoke(this, EventArgs.Empty);
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        private void Close()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Regenerates the protocol preview from the current draft. The preview is peer scoped and
        /// rendered with the selected node's variables, so it always matches what applying the form
        /// would write into the block.
        /// </summary>
        private void RefreshProtocolPreview()
        {
            if (_isUpdatingPreview)
            {
                return;
            }

            if (!HasPeer || _peer is null)
            {
                ProtocolPreviewText = string.Empty;
                ProtocolPreviewStatus = "选择一个 Peer 后生成 protocol 预览。";
                ProtocolDiagnosticsText = string.Empty;
                HasProtocolPreviewError = false;
                return;
            }

            var definition = IsManaged ? BuildDefinition() : null;
            var preview = PeerProtocolPreviewBuilder.Build(definition, _peer.Block.Content, _context.Variables);
            ProtocolPreviewText = preview.Success ? preview.ProtocolText : string.Empty;
            ProtocolPreviewStatus = preview.StatusText;
            ProtocolDiagnosticsText = string.IsNullOrWhiteSpace(preview.IssuesText)
                ? preview.SyntaxText
                : preview.IssuesText + Environment.NewLine + preview.SyntaxText;
            HasProtocolPreviewError = !preview.Success;
        }

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);

            if (_isUpdatingPreview || e.PropertyName is null)
            {
                return;
            }

            if (Array.IndexOf(s_previewFields, e.PropertyName) >= 0)
            {
                RefreshProtocolPreview();
            }
        }

        private void LoadDefinition(BirdPeerDefinition peer)
        {
            Name = peer.Name;
            Template = string.IsNullOrWhiteSpace(peer.Template) ? null : peer.Template;
            RemoteAddress = peer.RemoteAddress;
            RemoteAs = peer.RemoteAs;
            LocalAs = peer.LocalAs;
            SourceAddress = peer.SourceAddress;
            Description = peer.Description;
            Passive = peer.Passive;
            Multihop = peer.Multihop;
            MultihopHops = FormatNullable(peer.MultihopHops);
            Bfd = peer.Bfd;
            HoldTime = FormatNullable(peer.HoldTime);
            KeepaliveTime = FormatNullable(peer.KeepaliveTime);
            Ipv4Enabled = peer.Ipv4.Enabled;
            Ipv4Table = peer.Ipv4.Table;
            Ipv4Import = peer.Ipv4.Import;
            Ipv4Export = peer.Ipv4.Export;
            Ipv4Extra = peer.Ipv4.Extra;
            Ipv6Enabled = peer.Ipv6.Enabled;
            Ipv6Table = peer.Ipv6.Table;
            Ipv6Import = peer.Ipv6.Import;
            Ipv6Export = peer.Ipv6.Export;
            Ipv6Extra = peer.Ipv6.Extra;
            ExtraConfig = peer.ExtraConfig;
        }

        private void ClearDraft()
        {
            Name = string.Empty;
            Template = null;
            RemoteAddress = string.Empty;
            RemoteAs = string.Empty;
            LocalAs = string.Empty;
            SourceAddress = string.Empty;
            Description = string.Empty;
            Passive = false;
            Multihop = false;
            MultihopHops = string.Empty;
            Bfd = false;
            HoldTime = string.Empty;
            KeepaliveTime = string.Empty;
            Ipv4Enabled = false;
            Ipv4Table = string.Empty;
            Ipv4Import = string.Empty;
            Ipv4Export = string.Empty;
            Ipv4Extra = string.Empty;
            Ipv6Enabled = false;
            Ipv6Table = string.Empty;
            Ipv6Import = string.Empty;
            Ipv6Export = string.Empty;
            Ipv6Extra = string.Empty;
            ExtraConfig = string.Empty;
        }

        private bool TryParseOptionalNumber(string text, string label, out int? value)
        {
            value = ParseNullableInt(text);
            if (value is null && !string.IsNullOrWhiteSpace(text))
            {
                Issues =
                [
                    new BirdPeerValidationIssue
                    {
                        Severity = BirdPeerValidationSeverity.Error,
                        Field = label,
                        Message = label + "必须是整数。"
                    }
                ];
                HasIssues = true;
                HasErrors = true;
                StatusMessage = label + "必须是整数。";
                return false;
            }

            return true;
        }

        private static int? ParseNullableInt(string text)
        {
            return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }

        private static string FormatNullable(int? value)
        {
            return value is null ? string.Empty : value.Value.ToString(CultureInfo.InvariantCulture);
        }

        private bool CanApplyCommand() => CanApply;

        private bool CanRequestDeleteCommand() => HasPeer;

        partial void OnHasPeerChanged(bool value)
        {
            OnPropertyChanged(nameof(IsRaw));
            ApplyCommand.NotifyCanExecuteChanged();
            RequestDeleteCommand.NotifyCanExecuteChanged();
        }

        partial void OnIsManagedChanged(bool value)
        {
            OnPropertyChanged(nameof(IsRaw));
            OnPropertyChanged(nameof(CanApply));
            ApplyCommand.NotifyCanExecuteChanged();
        }

        partial void OnIsGlobalChanged(bool value)
        {
            OnPropertyChanged(nameof(EnabledLabel));
        }
    }
}
