using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using System;
using System.ComponentModel;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// View model that manages peer Row state and user interactions.
    /// </summary>
    public sealed partial class PeerRowViewModel : ObservableObject
    {
        /// <summary>
        /// Backing field that stores the definition.
        /// </summary>
        private BirdPeerDefinition? _definition;

        /// <summary>
        /// Initializes a new instance of the PeerRowViewModel class.
        /// </summary>
        /// <param name="block">The block.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public PeerRowViewModel(BlockRowViewModel block)
        {
            ArgumentNullException.ThrowIfNull(block);
            Block = block;
            Block.PropertyChanged += OnBlockPropertyChanged;
            Refresh();
        }

        /// <summary>
        /// Gets or sets the block.
        /// </summary>
        public BlockRowViewModel Block { get; }

        /// <summary>
        /// Gets or sets the key.
        /// </summary>
        public string Key => Block.Key;

        /// <summary>
        /// Gets a value indicating whether global is active.
        /// </summary>
        public bool IsGlobal => Block.IsGlobal;

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        public string NodeName => Block.NodeName ?? "全部节点";

        /// <summary>
        /// Gets or sets the scope Label.
        /// </summary>
        public string ScopeLabel => Block.IsGlobal ? "全局" : NodeName;

        /// <summary>
        /// Gets or sets the block Kind Label.
        /// </summary>
        public string BlockKindLabel => Block.KindLabel;

        /// <summary>
        /// Gets a value indicating whether managed is active.
        /// </summary>
        public bool IsManaged { get; private set; }

        /// <summary>
        /// Gets a value indicating whether raw is active.
        /// </summary>
        public bool IsRaw => !IsManaged;

        /// <summary>
        /// Gets or sets the parse Warning.
        /// </summary>
        public string ParseWarning { get; private set; } = string.Empty;

        /// <summary>
        /// Gets a value indicating whether parse Warning is available.
        /// </summary>
        public bool HasParseWarning => ParseWarning.Length > 0;

        /// <summary>
        /// Backing field for the name observable property.
        /// </summary>
        [ObservableProperty]
        private string _name = string.Empty;

        /// <summary>
        /// Backing field for the remote Address observable property.
        /// </summary>
        [ObservableProperty]
        private string _remoteAddress = "—";

        /// <summary>
        /// Backing field for the remote As observable property.
        /// </summary>
        [ObservableProperty]
        private string _remoteAs = "—";

        /// <summary>
        /// Backing field for the template observable property.
        /// </summary>
        [ObservableProperty]
        private string _template = "—";

        /// <summary>
        /// Gets or sets the template Label.
        /// </summary>
        public string TemplateLabel => string.IsNullOrWhiteSpace(Template) || Template == "—"
            ? "无模板"
            : "模板 " + Template;

        /// <summary>
        /// Backing field for the description observable property.
        /// </summary>
        [ObservableProperty]
        private string _description = string.Empty;

        /// <summary>
        /// Backing field for the state Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _stateText = "未刷新";

        /// <summary>
        /// Backing field for the since Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _sinceText = string.Empty;

        /// <summary>
        /// Backing field for the session Info observable property.
        /// </summary>
        [ObservableProperty]
        private string _sessionInfo = string.Empty;

        /// <summary>
        /// Backing field for the is Established observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isEstablished;

        /// <summary>
        /// Backing field for the is Pending observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isPending;

        /// <summary>
        /// Backing field for the is Down observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isDown;

        /// <summary>
        /// Backing field for the is Unknown observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isUnknown = true;

        /// <summary>
        /// Gets or sets a value indicating whether enabled.
        /// </summary>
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

        /// <summary>
        /// Refreshes the the value.
        /// </summary>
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

        /// <summary>
        /// Gets the definition.
        /// </summary>
        /// <returns>The resulting bird Peer Definition, or `null` when unavailable.</returns>
        public BirdPeerDefinition? GetDefinition()
        {
            return _definition;
        }

        /// <summary>
        /// Updates the session.
        /// </summary>
        /// <param name="row">The optional row.</param>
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

        /// <summary>
        /// Sets the no Connection.
        /// </summary>
        public void SetNoConnection()
        {
            ApplyState("未连接", established: false, pending: false, down: false, unknown: true);
            SinceText = string.Empty;
            SessionInfo = string.Empty;
        }

        /// <summary>
        /// Sets the disabled.
        /// </summary>
        public void SetDisabled()
        {
            SetDisabled("已停用");
        }

        /// <summary>
        /// Sets the disabled.
        /// </summary>
        /// <param name="text">The text.</param>
        public void SetDisabled(string text)
        {
            ApplyState(text, established: false, pending: false, down: false, unknown: true);
            SinceText = string.Empty;
            SessionInfo = string.Empty;
        }

        /// <summary>
        /// Sets the unrefreshed.
        /// </summary>
        public void SetUnrefreshed()
        {
            ApplyState("未刷新", established: false, pending: false, down: false, unknown: true);
            SinceText = string.Empty;
            SessionInfo = string.Empty;
        }

        /// <summary>
        /// Applies the state.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="established">Whether established should be applied.</param>
        /// <param name="pending">Whether pending should be applied.</param>
        /// <param name="down">Whether down should be applied.</param>
        /// <param name="unknown">Whether unknown should be applied.</param>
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

        /// <summary>
        /// Handles the block Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Refreshes the block State.
        /// </summary>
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

        /// <summary>
        /// Performs value Or Dash.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The string.</returns>
        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }
    }
}
