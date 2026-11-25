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
        private Func<string, bool> _idTaken = static _ => false;
        private string _originalId = string.Empty;
        private ISecretVault? _vault;
        private string _nodeName = string.Empty;

        public TunnelEditorViewModel()
        {
            Peers.CollectionChanged += OnPeersChanged;
        }

        [ObservableProperty]
        private string _title = "新增隧道";

        [ObservableProperty]
        private string _tunnelId = string.Empty;

        [ObservableProperty]
        private string _name = string.Empty;

        [ObservableProperty]
        private TunnelKindOption _selectedKind = NetworkOptions.TunnelKindOf(TunnelKind.WireGuard);

        [ObservableProperty]
        private DesiredStateOption _selectedState = NetworkOptions.DesiredStateOf(DesiredPresence.Up);

        [ObservableProperty]
        private string _mtuText = string.Empty;

        [ObservableProperty]
        private string _underlayInterface = string.Empty;

        [ObservableProperty]
        private string _addressesText = string.Empty;

        [ObservableProperty]
        private bool _autoStart = true;

        [ObservableProperty]
        private bool _adoptExisting;

        // WireGuard
        [ObservableProperty]
        private string _listenPortText = string.Empty;

        [ObservableProperty]
        private string _privateKeyRef = string.Empty;

        [ObservableProperty]
        private string _secretHint = "私钥值只保存在本机密钥库，不会写入项目或日志。";

        // GRE / IPIP
        [ObservableProperty]
        private string _localAddress = string.Empty;

        [ObservableProperty]
        private string _remoteAddress = string.Empty;

        [ObservableProperty]
        private string _ttlText = string.Empty;

        [ObservableProperty]
        private string _greKeyText = string.Empty;

        [ObservableProperty]
        private string _problemText = string.Empty;

        [ObservableProperty]
        private bool _hasProblems;

        public ObservableCollection<WireGuardPeerEditorViewModel> Peers { get; } = [];

        public bool HasPeers => Peers.Count > 0;

        public IReadOnlyList<TunnelKindOption> Kinds { get; } = NetworkOptions.TunnelKinds;

        public IReadOnlyList<DesiredStateOption> States { get; } = NetworkOptions.DesiredStates;

        public bool IsEditing { get; private set; }

        /// <summary>Set by <see cref="SaveCommand"/>; the hosting window reads it as its dialog result.</summary>
        public TunnelDesired? BuiltResult { get; private set; }

        public event EventHandler? SaveRequested;

        public event EventHandler? CloseRequested;

        private void OnPeersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            OnPropertyChanged(nameof(HasPeers));
        }

        public bool IsWireGuard => SelectedKind.Kind == TunnelKind.WireGuard;

        public bool IsGre => SelectedKind.Kind == TunnelKind.Gre;

        public bool IsIpIp => SelectedKind.Kind == TunnelKind.IpIp;

        public bool IsPointToPoint => !IsWireGuard;

        public string HeaderHint { get; } =
            "隧道由 daemon 用 ip/wg 创建；WireGuard 需要在本机密钥库提供私钥值，推送时上传。";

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

        [RelayCommand]
        private void AddPeer()
        {
            var row = new WireGuardPeerEditorViewModel();
            AttachPeer(row);
            Peers.Add(row);
        }

        private void AttachPeer(WireGuardPeerEditorViewModel row)
        {
            row.Removed += OnPeerRemoved;
            row.PresharedKeyRequested += OnPeerPresharedKeyRequested;
        }

        private void OnPeerRemoved(WireGuardPeerEditorViewModel peer)
        {
            Peers.Remove(peer);
        }

        private void OnPeerPresharedKeyRequested(WireGuardPeerEditorViewModel peer)
        {
            GeneratePresharedKey(peer);
        }

        [RelayCommand]
        private void RemovePeer(WireGuardPeerEditorViewModel? peer)
        {
            if (peer is not null)
            {
                Peers.Remove(peer);
            }
        }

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

        [RelayCommand]
        private void Cancel()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        partial void OnSelectedKindChanged(TunnelKindOption value)
        {
            NotifyKindFlags();
        }

        private void NotifyKindFlags()
        {
            OnPropertyChanged(nameof(IsWireGuard));
            OnPropertyChanged(nameof(IsGre));
            OnPropertyChanged(nameof(IsIpIp));
            OnPropertyChanged(nameof(IsPointToPoint));
        }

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

        private void ShowProblems(List<string> problems)
        {
            ProblemText = string.Join(Environment.NewLine, problems);
            HasProblems = problems.Count > 0;
        }

        private void ClearProblems()
        {
            ProblemText = string.Empty;
            HasProblems = false;
        }
    }
}
