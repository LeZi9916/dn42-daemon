using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using System;
using System.ComponentModel;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class PeerRowViewModel : ObservableObject
    {
        private BirdPeerDefinition? _definition;

        public PeerRowViewModel(BlockRowViewModel block)
        {
            ArgumentNullException.ThrowIfNull(block);
            Block = block;
            Block.PropertyChanged += OnBlockPropertyChanged;
            Refresh();
        }

        public BlockRowViewModel Block { get; }

        public string Key => Block.Key;

        public bool IsGlobal => Block.IsGlobal;

        public string NodeName => Block.NodeName ?? "全部节点";

        public string ScopeLabel => Block.IsGlobal ? "全局" : NodeName;

        public string BlockKindLabel => Block.KindLabel;

        public bool IsManaged { get; private set; }

        public bool IsRaw => !IsManaged;

        public string ParseWarning { get; private set; } = string.Empty;

        public bool HasParseWarning => ParseWarning.Length > 0;

        [ObservableProperty]
        private string _name = string.Empty;

        [ObservableProperty]
        private string _remoteAddress = "—";

        [ObservableProperty]
        private string _remoteAs = "—";

        [ObservableProperty]
        private string _template = "—";

        public string TemplateLabel => string.IsNullOrWhiteSpace(Template) || Template == "—"
            ? "无模板"
            : "模板 " + Template;

        [ObservableProperty]
        private string _description = string.Empty;

        [ObservableProperty]
        private string _stateText = "未刷新";

        [ObservableProperty]
        private string _sinceText = string.Empty;

        [ObservableProperty]
        private string _sessionInfo = string.Empty;

        [ObservableProperty]
        private bool _isEstablished;

        [ObservableProperty]
        private bool _isPending;

        [ObservableProperty]
        private bool _isDown;

        [ObservableProperty]
        private bool _isUnknown = true;

        public bool Enabled
        {
            get => Block.Enabled;
            set
            {
                if (Block.Enabled != value)
                {
                    Block.Enabled = value;
                }
            }
        }

        public void Refresh()
        {
            var result = BirdPeerConfigParser.Parse(Block.Content);
            if (result.IsSupported && result.Peer is { } peer)
            {
                _definition = peer;
                Name = peer.Name;
                RemoteAddress = ValueOrDash(peer.RemoteAddress);
                RemoteAs = ValueOrDash(peer.RemoteAs);
                Template = ValueOrDash(peer.Template);
                Description = peer.Description;
                IsManaged = true;
                ParseWarning = result.Warnings.Count == 0
                    ? string.Empty
                    : string.Join("；", result.Warnings);
            }
            else
            {
                _definition = null;
                Name = Block.Title;
                RemoteAddress = "—";
                RemoteAs = "—";
                Template = "—";
                Description = string.Empty;
                IsManaged = false;
                ParseWarning = result.Warnings.Count == 0
                    ? "无法识别为单个 protocol bgp 块。"
                    : string.Join("；", result.Warnings);
            }

            OnPropertyChanged(nameof(IsManaged));
            OnPropertyChanged(nameof(IsRaw));
            OnPropertyChanged(nameof(HasParseWarning));
            OnPropertyChanged(nameof(Enabled));
            OnPropertyChanged(nameof(Key));
            OnPropertyChanged(nameof(ScopeLabel));
            OnPropertyChanged(nameof(BlockKindLabel));
            OnPropertyChanged(nameof(TemplateLabel));
            RefreshBlockState();
        }

        public BirdPeerDefinition? GetDefinition()
        {
            return _definition;
        }

        public void UpdateSession(BirdProtocolRow? row)
        {
            if (row is null)
            {
                ApplyState("未部署", established: false, pending: false, down: false, unknown: true);
                SinceText = string.Empty;
                SessionInfo = string.Empty;
                return;
            }

            var state = row.State?.Trim() ?? string.Empty;
            if (state.Equals("up", StringComparison.OrdinalIgnoreCase))
            {
                ApplyState("Established", established: true, pending: false, down: false, unknown: false);
            }
            else if (state.Equals("start", StringComparison.OrdinalIgnoreCase) ||
                     state.Equals("connect", StringComparison.OrdinalIgnoreCase) ||
                     state.Equals("open", StringComparison.OrdinalIgnoreCase) ||
                     state.Equals("active", StringComparison.OrdinalIgnoreCase))
            {
                ApplyState("连接中", established: false, pending: true, down: false, unknown: false);
            }
            else if (state.Equals("down", StringComparison.OrdinalIgnoreCase) ||
                     state.Equals("idle", StringComparison.OrdinalIgnoreCase))
            {
                ApplyState("断开", established: false, pending: false, down: true, unknown: false);
            }
            else if (state.Length == 0)
            {
                ApplyState("未知", established: false, pending: false, down: false, unknown: true);
            }
            else
            {
                ApplyState(state, established: false, pending: false, down: false, unknown: true);
            }

            SinceText = row.Since ?? string.Empty;
            SessionInfo = row.Info ?? string.Empty;
        }

        public void SetNoConnection()
        {
            ApplyState("未连接", established: false, pending: false, down: false, unknown: true);
            SinceText = string.Empty;
            SessionInfo = string.Empty;
        }

        public void SetDisabled()
        {
            SetDisabled("已停用");
        }

        public void SetDisabled(string text)
        {
            ApplyState(text, established: false, pending: false, down: false, unknown: true);
            SinceText = string.Empty;
            SessionInfo = string.Empty;
        }

        public void SetUnrefreshed()
        {
            ApplyState("未刷新", established: false, pending: false, down: false, unknown: true);
            SinceText = string.Empty;
            SessionInfo = string.Empty;
        }

        private void ApplyState(
            string text,
            bool established,
            bool pending,
            bool down,
            bool unknown)
        {
            StateText = text;
            IsEstablished = established;
            IsPending = pending;
            IsDown = down;
            IsUnknown = unknown;
        }

        private void OnBlockPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(BlockRowViewModel.Content) ||
                e.PropertyName == nameof(BlockRowViewModel.Title))
            {
                Refresh();
            }
            else if (e.PropertyName == nameof(BlockRowViewModel.Enabled) ||
                     e.PropertyName == nameof(BlockRowViewModel.StateText))
            {
                OnPropertyChanged(nameof(Enabled));
                RefreshBlockState();
            }
        }

        private void RefreshBlockState()
        {
            if (Block.IsGloballyDisabled)
            {
                SetDisabled("全局停用");
            }
            else if (Block.IsReplacedForSelectedNode)
            {
                SetDisabled("被节点块替换");
            }
            else if (Block.IsDisabledForSelectedNode)
            {
                SetDisabled("本节点停用");
            }
            else if (!Block.Enabled)
            {
                SetDisabled("已停用");
            }
            else
            {
                SetUnrefreshed();
            }
        }

        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }
    }
}
