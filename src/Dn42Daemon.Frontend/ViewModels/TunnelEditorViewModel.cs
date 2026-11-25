using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Modal editor for one desired tunnel (WireGuard/GRE/IPIP). WireGuard private keys and preshared
    /// keys are written to the local <see cref="ISecretVault"/> as soon as they are generated; the
    /// project only keeps the reference id, never the value.
    /// </summary>
    public sealed partial class TunnelEditorViewModel : ObservableObject
    {
        /// <summary>
        /// Backing field that stores the id Taken.
        /// </summary>
        private Func<string, bool> _idTaken = static _ => false;
        /// <summary>
        /// Backing field that stores the original Id.
        /// </summary>
        private string _originalId = string.Empty;
        /// <summary>
        /// Backing field that stores the vault.
        /// </summary>
        private ISecretVault? _vault;
        /// <summary>
        /// Backing field that stores the node Name.
        /// </summary>
        private string _nodeName = string.Empty;

        /// <summary>
        /// Initializes a new instance of the TunnelEditorViewModel class.
        /// </summary>
        public TunnelEditorViewModel()
        {
            Peers.CollectionChanged += OnPeersChanged;
        }

        /// <summary>
        /// Backing field for the title observable property.
        /// </summary>
        [ObservableProperty]
        private string _title = "新增隧道";

        /// <summary>
        /// Backing field for the tunnel Id observable property.
        /// </summary>
        [ObservableProperty]
        private string _tunnelId = string.Empty;

        /// <summary>
        /// Backing field for the name observable property.
        /// </summary>
        [ObservableProperty]
        private string _name = string.Empty;

        /// <summary>
        /// Backing field for the selected Kind observable property.
        /// </summary>
        [ObservableProperty]
        private TunnelKindOption _selectedKind = NetworkOptions.TunnelKindOf(TunnelKind.WireGuard);

        /// <summary>
        /// Backing field for the selected State observable property.
        /// </summary>
        [ObservableProperty]
        private DesiredStateOption _selectedState = NetworkOptions.DesiredStateOf(DesiredPresence.Up);

        /// <summary>
        /// Backing field for the mtu Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _mtuText = string.Empty;

        /// <summary>
        /// Backing field for the underlay Interface observable property.
        /// </summary>
        [ObservableProperty]
        private string _underlayInterface = string.Empty;

        /// <summary>
        /// Backing field for the addresses Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _addressesText = string.Empty;

        /// <summary>
        /// Backing field for the auto Start observable property.
        /// </summary>
        [ObservableProperty]
        private bool _autoStart = true;

        /// <summary>
        /// Backing field for the adopt Existing observable property.
        /// </summary>
        [ObservableProperty]
        private bool _adoptExisting;

        // WireGuard
        /// <summary>
        /// Backing field for the listen Port Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _listenPortText = string.Empty;

        /// <summary>
        /// Backing field for the private Key Ref observable property.
        /// </summary>
        [ObservableProperty]
        private string _privateKeyRef = string.Empty;

        /// <summary>
        /// Backing field for the secret Hint observable property.
        /// </summary>
        [ObservableProperty]
        private string _secretHint = "私钥值只保存在本机密钥库，不会写入项目或日志。";

        // GRE / IPIP
        /// <summary>
        /// Backing field for the local Address observable property.
        /// </summary>
        [ObservableProperty]
        private string _localAddress = string.Empty;

        /// <summary>
        /// Backing field for the remote Address observable property.
        /// </summary>
        [ObservableProperty]
        private string _remoteAddress = string.Empty;

        /// <summary>
        /// Backing field for the ttl Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _ttlText = string.Empty;

        /// <summary>
        /// Backing field for the gre Key Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _greKeyText = string.Empty;

        /// <summary>
        /// Backing field for the problem Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _problemText = string.Empty;

        /// <summary>
        /// Backing field for the has Problems observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasProblems;

        /// <summary>
        /// Gets or sets the peers.
        /// </summary>
        public ObservableCollection<WireGuardPeerEditorViewModel> Peers { get; } = [];

        /// <summary>
        /// Gets a value indicating whether peers is available.
        /// </summary>
        public bool HasPeers => Peers.Count > 0;

        /// <summary>
        /// Gets or sets the kinds.
        /// </summary>
        public IReadOnlyList<TunnelKindOption> Kinds { get; } = NetworkOptions.TunnelKinds;

        /// <summary>
        /// Gets or sets the states.
        /// </summary>
        public IReadOnlyList<DesiredStateOption> States { get; } = NetworkOptions.DesiredStates;

        /// <summary>
        /// Gets a value indicating whether editing is active.
        /// </summary>
        public bool IsEditing { get; private set; }

        /// <summary>Set by <see cref="SaveCommand"/>; the hosting window reads it as its dialog result.</summary>
        public TunnelDesired? BuiltResult { get; private set; }

        /// <summary>
        /// Raised when save Requested occurs.
        /// </summary>
        public event EventHandler? SaveRequested;

        /// <summary>
        /// Raised when close Requested occurs.
        /// </summary>
        public event EventHandler? CloseRequested;

        /// <summary>
        /// Handles the peers Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnPeersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(HasPeers));
        }

        /// <summary>
        /// Gets a value indicating whether wire Guard is active.
        /// </summary>
        public bool IsWireGuard => SelectedKind.Kind == TunnelKind.WireGuard;

        /// <summary>
        /// Gets a value indicating whether gre is active.
        /// </summary>
        public bool IsGre => SelectedKind.Kind == TunnelKind.Gre;

        /// <summary>
        /// Gets a value indicating whether ip Ip is active.
        /// </summary>
        public bool IsIpIp => SelectedKind.Kind == TunnelKind.IpIp;

        /// <summary>
        /// Gets a value indicating whether point To Point is active.
        /// </summary>
        public bool IsPointToPoint => !IsWireGuard;

        /// <summary>
        /// Gets or sets the header Hint.
        /// </summary>
        public string HeaderHint { get; } =
            "隧道由 daemon 用 ip/wg 创建；WireGuard 需要在本机密钥库提供私钥值，推送时上传。";

        /// <summary>
        /// Loads the the value.
        /// </summary>
        /// <param name="existing">The optional existing.</param>
        /// <param name="idTaken">The id Taken.</param>
        /// <param name="vault">The optional vault.</param>
        /// <param name="nodeName">The optional node Name.</param>
        /// <param name="suggestedId">The optional suggested Id.</param>
        /// <param name="suggestedName">The optional suggested Name.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public void Load(
            TunnelDesired? existing,
            Func<string, bool> idTaken,
            ISecretVault? vault,
            string? nodeName,
            string? suggestedId = null,
            string? suggestedName = null)
        {
            ArgumentNullException.ThrowIfNull(idTaken);
            _idTaken = idTaken;
            _vault = vault;
            _nodeName = nodeName?.Trim() ?? string.Empty;
            Peers.Clear();

            if (existing is null)
            {
                IsEditing = false;
                _originalId = string.Empty;
                Title = "新增隧道";
                TunnelId = string.IsNullOrWhiteSpace(suggestedId) ? "tunnel-new" : suggestedId;
                Name = string.IsNullOrWhiteSpace(suggestedName) ? "wg0" : suggestedName;
                SelectedKind = NetworkOptions.TunnelKindOf(TunnelKind.WireGuard);
                SelectedState = NetworkOptions.DesiredStateOf(DesiredPresence.Up);
                MtuText = string.Empty;
                UnderlayInterface = string.Empty;
                AddressesText = string.Empty;
                AutoStart = true;
                AdoptExisting = false;
                ListenPortText = string.Empty;
                PrivateKeyRef = TunnelId + "-key";
                LocalAddress = string.Empty;
                RemoteAddress = string.Empty;
                TtlText = string.Empty;
                GreKeyText = string.Empty;
            }
            else
            {
                IsEditing = true;
                _originalId = existing.Id;
                Title = "编辑隧道 " + existing.Name;
                TunnelId = existing.Id;
                Name = existing.Name;
                SelectedKind = NetworkOptions.TunnelKindOf(existing.Kind);
                SelectedState = NetworkOptions.DesiredStateOf(existing.DesiredState);
                MtuText = existing.Mtu?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                UnderlayInterface = existing.UnderlayInterface ?? string.Empty;
                AddressesText = TextLineList.Format(existing.Addresses);
                AutoStart = existing.AutoStart;
                AdoptExisting = existing.AdoptExisting;
                ListenPortText = existing.WireGuard?.ListenPort?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                PrivateKeyRef = existing.WireGuard?.PrivateKeyRef ?? string.Empty;
                LocalAddress = existing.Gre?.Local ?? existing.IpIp?.Local ?? string.Empty;
                RemoteAddress = existing.Gre?.Remote ?? existing.IpIp?.Remote ?? string.Empty;
                TtlText = (existing.Gre?.Ttl ?? existing.IpIp?.Ttl)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                GreKeyText = existing.Gre?.Key?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
                foreach (var peer in existing.WireGuard?.Peers ?? [])
                {
                    var row = new WireGuardPeerEditorViewModel(peer);
                    AttachPeer(row);
                    Peers.Add(row);
                }
            }

            ClearProblems();
            NotifyKindFlags();
        }

        /// <summary>
        /// Attempts to build.
        /// </summary>
        /// <param name="ok">Whether ok should be applied.</param>
        /// <returns>The resulting tunnel Desired, or `null` when unavailable.</returns>
        public TunnelDesired? TryBuild(out bool ok)
        {
            ok = false;
            var problems = new List<string>();
            var id = TunnelId.Trim();
            var name = Name.Trim();

            if (id.Length == 0)
            {
                problems.Add("隧道 ID 不能为空。");
            }
            else if (!string.Equals(id, _originalId, StringComparison.Ordinal) && _idTaken(id))
            {
                problems.Add($"隧道 ID“{id}”已被使用。");
            }

            if (name.Length == 0)
            {
                problems.Add("隧道名不能为空。");
            }

            var mtu = ParseOptionalInt(MtuText, "MTU", problems);
            var tunnel = new TunnelDesired
            {
                Id = id,
                Name = name,
                Kind = SelectedKind.Kind,
                DesiredState = SelectedState.State,
                AutoStart = AutoStart,
                AdoptExisting = AdoptExisting,
                Mtu = mtu,
                UnderlayInterface = string.IsNullOrWhiteSpace(UnderlayInterface) ? null : UnderlayInterface.Trim(),
                Addresses = TextLineList.Parse(AddressesText)
            };

            switch (SelectedKind.Kind)
            {
                case TunnelKind.WireGuard:
                    tunnel = new TunnelDesired
                    {
                        Id = tunnel.Id,
                        Name = tunnel.Name,
                        Kind = tunnel.Kind,
                        DesiredState = tunnel.DesiredState,
                        AutoStart = tunnel.AutoStart,
                        AdoptExisting = tunnel.AdoptExisting,
                        Mtu = tunnel.Mtu,
                        UnderlayInterface = tunnel.UnderlayInterface,
                        Addresses = tunnel.Addresses,
                        WireGuard = BuildWireGuard(problems)
                    };
                    break;
                case TunnelKind.Gre:
                    tunnel = new TunnelDesired
                    {
                        Id = tunnel.Id,
                        Name = tunnel.Name,
                        Kind = tunnel.Kind,
                        DesiredState = tunnel.DesiredState,
                        AutoStart = tunnel.AutoStart,
                        AdoptExisting = tunnel.AdoptExisting,
                        Mtu = tunnel.Mtu,
                        UnderlayInterface = tunnel.UnderlayInterface,
                        Addresses = tunnel.Addresses,
                        Gre = new GreSettings
                        {
                            Local = LocalAddress.Trim(),
                            Remote = RemoteAddress.Trim(),
                            Ttl = ParseOptionalInt(TtlText, "TTL", problems),
                            Key = ParseOptionalUInt(GreKeyText, "GRE Key", problems)
                        }
                    };
                    break;
                case TunnelKind.IpIp:
                    tunnel = new TunnelDesired
                    {
                        Id = tunnel.Id,
                        Name = tunnel.Name,
                        Kind = tunnel.Kind,
                        DesiredState = tunnel.DesiredState,
                        AutoStart = tunnel.AutoStart,
                        AdoptExisting = tunnel.AdoptExisting,
                        Mtu = tunnel.Mtu,
                        UnderlayInterface = tunnel.UnderlayInterface,
                        Addresses = tunnel.Addresses,
                        IpIp = new IpIpSettings
                        {
                            Local = LocalAddress.Trim(),
                            Remote = RemoteAddress.Trim(),
                            Ttl = ParseOptionalInt(TtlText, "TTL", problems)
                        }
                    };
                    break;
            }

            problems.AddRange(NetworkResourceValidator.ValidateTunnels([tunnel]));
            if (problems.Count > 0)
            {
                ShowProblems(problems);
                return null;
            }

            ClearProblems();
            ok = true;
            return tunnel;
        }

        /// <summary>
        /// Generates a WireGuard key pair, stores the private key in the local vault and points
        /// <see cref="PrivateKeyRef"/> at it. The public key is shown so it can be shared with the peer.
        /// </summary>
        [RelayCommand]
        private void GenerateKeyPair()
        {
            var secretId = string.IsNullOrWhiteSpace(PrivateKeyRef) ? TunnelId.Trim() + "-key" : PrivateKeyRef.Trim();
            var (privateKey, publicKey) = WireGuardKeyGenerator.Generate();
            if (!TryStoreSecret(secretId, privateKey))
            {
                return;
            }

            PrivateKeyRef = secretId;
            SecretHint = "已生成密钥并写入本地密钥库：" + secretId + " · 公钥 " + publicKey;
        }

        /// <summary>
        /// Performs generate Preshared Key.
        /// </summary>
        /// <param name="peer">The peer to process.</param>
        [RelayCommand]
        private void GeneratePresharedKey(WireGuardPeerEditorViewModel? peer)
        {
            if (peer is null)
            {
                return;
            }

            var secretId = string.IsNullOrWhiteSpace(peer.PresharedKeyRef)
                ? TunnelId.Trim() + "-psk" + (Peers.IndexOf(peer) + 1).ToString(CultureInfo.InvariantCulture)
                : peer.PresharedKeyRef.Trim();
            var (presharedKey, _) = WireGuardKeyGenerator.Generate();
            if (!TryStoreSecret(secretId, presharedKey))
            {
                return;
            }

            peer.PresharedKeyRef = secretId;
            SecretHint = "已生成预共享密钥并写入本地密钥库：" + secretId;
        }

        /// <summary>
        /// Adds the peer.
        /// </summary>
        [RelayCommand]
        private void AddPeer()
        {
            var row = new WireGuardPeerEditorViewModel();
            AttachPeer(row);
            Peers.Add(row);
        }

        /// <summary>
        /// Performs attach Peer.
        /// </summary>
        /// <param name="row">The row.</param>
        private void AttachPeer(WireGuardPeerEditorViewModel row)
        {
            row.Removed += OnPeerRemoved;
            row.PresharedKeyRequested += OnPeerPresharedKeyRequested;
        }

        /// <summary>
        /// Handles the peer Removed event or notification.
        /// </summary>
        /// <param name="peer">The peer to process.</param>
        private void OnPeerRemoved(WireGuardPeerEditorViewModel peer)
        {
            Peers.Remove(peer);
        }

        /// <summary>
        /// Handles the peer Preshared Key Requested event or notification.
        /// </summary>
        /// <param name="peer">The peer to process.</param>
        private void OnPeerPresharedKeyRequested(WireGuardPeerEditorViewModel peer)
        {
            GeneratePresharedKey(peer);
        }

        /// <summary>
        /// Removes the peer.
        /// </summary>
        /// <param name="peer">The peer to process.</param>
        [RelayCommand]
        private void RemovePeer(WireGuardPeerEditorViewModel? peer)
        {
            if (peer is not null)
            {
                Peers.Remove(peer);
            }
        }

        /// <summary>
        /// Saves the the value.
        /// </summary>
        [RelayCommand]
        private void Save()
        {
            var result = TryBuild(out var ok);
            if (!ok || result is null)
            {
                return;
            }

            BuiltResult = result;
            SaveRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Determines whether cel.
        /// </summary>
        [RelayCommand]
        private void Cancel()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Handles the selected Kind Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedKindChanged(TunnelKindOption value)
        {
            NotifyKindFlags();
        }

        /// <summary>
        /// Raises the kind Flags notification.
        /// </summary>
        private void NotifyKindFlags()
        {
            OnPropertyChanged(nameof(IsWireGuard));
            OnPropertyChanged(nameof(IsGre));
            OnPropertyChanged(nameof(IsIpIp));
            OnPropertyChanged(nameof(IsPointToPoint));
        }

        /// <summary>
        /// Builds the wire Guard.
        /// </summary>
        /// <param name="problems">The problems.</param>
        /// <returns>The resulting wire Guard Settings.</returns>
        private WireGuardSettings BuildWireGuard(List<string> problems)
        {
            var listenPort = ParseOptionalInt(ListenPortText, "监听端口", problems);
            return new WireGuardSettings
            {
                ListenPort = listenPort,
                PrivateKeyRef = string.IsNullOrWhiteSpace(PrivateKeyRef) ? null : PrivateKeyRef.Trim(),
                Peers = [.. Peers.Select(static peer => peer.ToModel())]
            };
        }

        /// <summary>
        /// Attempts to store Secret.
        /// </summary>
        /// <param name="secretId">The secret Id.</param>
        /// <param name="value">The value to assign.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
        private bool TryStoreSecret(string secretId, string value)
        {
            if (_vault is null || string.IsNullOrWhiteSpace(_nodeName))
            {
                ShowProblems(["未配置本地密钥库，无法保存密钥值。"]);
                return false;
            }

            try
            {
                _vault.SetValue(_nodeName, secretId, value);
                ClearProblems();
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
            {
                ShowProblems(["写入本地密钥库失败：" + exception.Message]);
                return false;
            }
        }

        /// <summary>
        /// Performs parse Optional Int.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="label">The label.</param>
        /// <param name="problems">The problems.</param>
        /// <returns>The resulting int, or `null` when unavailable.</returns>
        private static int? ParseOptionalInt(string text, string label, List<string> problems)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                return value;
            }

            problems.Add(label + "必须是整数。");
            return null;
        }

        /// <summary>
        /// Performs parse Optional U Int.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="label">The label.</param>
        /// <param name="problems">The problems.</param>
        /// <returns>The resulting uint, or `null` when unavailable.</returns>
        private static uint? ParseOptionalUInt(string text, string label, List<string> problems)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return null;
            }

            if (uint.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
            {
                return value;
            }

            problems.Add(label + "必须是非负整数。");
            return null;
        }

        /// <summary>
        /// Shows the problems.
        /// </summary>
        /// <param name="problems">The problems.</param>
        private void ShowProblems(List<string> problems)
        {
            ProblemText = string.Join(Environment.NewLine, problems);
            HasProblems = problems.Count > 0;
        }

        /// <summary>
        /// Clears the problems.
        /// </summary>
        private void ClearProblems()
        {
            ProblemText = string.Empty;
            HasProblems = false;
        }
    }
}
