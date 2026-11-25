using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// One desired interface compared against what the node reported. The row is the primary list on
    /// the network page: it is editable offline and shows the live diff once state has been fetched.
    /// </summary>
    public sealed partial class InterfaceRowViewModel : ObservableObject
    {
        public InterfaceRowViewModel(
            InterfaceDesired desired,
            Func<InterfaceRowViewModel, Task>? edit = null,
            Func<InterfaceRowViewModel, Task>? delete = null)
        {
            ArgumentNullException.ThrowIfNull(desired);
            Desired = desired;
            LiveStatus = "未拉取实况";
            LiveDetail = ViewModelFormat.Dash;
            EditCommand = new AsyncRelayCommand(() => edit?.Invoke(this) ?? Task.CompletedTask);
            DeleteCommand = new AsyncRelayCommand(() => delete?.Invoke(this) ?? Task.CompletedTask);
        }

        public InterfaceDesired Desired { get; }

        public IAsyncRelayCommand EditCommand { get; }

        public IAsyncRelayCommand DeleteCommand { get; }

        public string Id => Desired.Id;

        public string Name => Desired.Name;

        public string KindLabel => Desired.Kind switch
        {
            InterfaceKind.Physical => "物理",
            InterfaceKind.Dummy => "Dummy",
            InterfaceKind.Anycast => "Anycast",
            _ => Desired.Kind.ToString()
        };

        public string DesiredStateLabel => Desired.DesiredState switch
        {
            DesiredPresence.Absent => "移除",
            DesiredPresence.Down => "down",
            DesiredPresence.Up => "up",
            _ => Desired.DesiredState.ToString()
        };

        public string MtuLabel => Desired.Mtu is { } mtu
            ? mtu.ToString(CultureInfo.InvariantCulture)
            : "默认";

        public string AddressSummary => ViewModelFormat.JoinOrDash(Desired.Addresses.Select(static address => address.Cidr));

        public string FlagsLabel
        {
            get
            {
                var flags = new List<string>(2);
                if (Desired.AutoStart)
                {
                    flags.Add("自动启动");
                }

                if (Desired.AdoptExisting)
                {
                    flags.Add("接管现有");
                }

                return flags.Count == 0 ? ViewModelFormat.Dash : string.Join(" · ", flags);
            }
        }

        [ObservableProperty]
        private string _liveStatus;

        [ObservableProperty]
        private string _liveDetail;

        [ObservableProperty]
        private bool _hasIssue;

        /// <summary>
        /// Recomputes the diff against the node's live interface. <paramref name="live"/> is null when
        /// the daemon did not report the name at all.
        /// </summary>
        public void ApplyLive(NetworkInterfaceState? live)
        {
            if (live is null || !live.Exists)
            {
                HasIssue = Desired.DesiredState != DesiredPresence.Absent;
                LiveStatus = Desired.DesiredState == DesiredPresence.Absent ? "已不存在" : "节点上不存在";
                LiveDetail = Desired.DesiredState == DesiredPresence.Absent
                    ? ViewModelFormat.Dash
                    : "推送后由 daemon 创建。";
                return;
            }

            var issues = new List<string>(3);
            var expectedUp = Desired.DesiredState == DesiredPresence.Up;
            if (live.Up != expectedUp)
            {
                issues.Add(expectedUp ? "接口是 down" : "接口是 up");
            }

            if (Desired.Mtu is { } mtu && live.Mtu != mtu)
            {
                issues.Add($"MTU {live.Mtu?.ToString(CultureInfo.InvariantCulture) ?? "—"} ≠ {mtu.ToString(CultureInfo.InvariantCulture)}");
            }

            var missing = Desired.Addresses
                .Select(static address => address.Cidr)
                .Where(cidr => !live.Addresses.Contains(cidr, StringComparer.Ordinal))
                .ToList();
            if (missing.Count > 0)
            {
                issues.Add("缺少地址 " + string.Join(", ", missing));
            }

            HasIssue = issues.Count > 0;
            LiveStatus = issues.Count == 0 ? "一致" : "不一致";
            LiveDetail = issues.Count == 0
                ? $"up={live.Up} · MTU {live.Mtu?.ToString(CultureInfo.InvariantCulture) ?? "—"} · {ViewModelFormat.JoinOrDash(live.Addresses)}"
                : string.Join("；", issues);
        }
    }

    /// <summary>One desired tunnel compared against the node's live link.</summary>
    public sealed partial class TunnelRowViewModel : ObservableObject
    {
        public TunnelRowViewModel(
            TunnelDesired desired,
            Func<TunnelRowViewModel, Task>? edit = null,
            Func<TunnelRowViewModel, Task>? delete = null)
        {
            ArgumentNullException.ThrowIfNull(desired);
            Desired = desired;
            LiveStatus = "未拉取实况";
            LiveDetail = ViewModelFormat.Dash;
            EditCommand = new AsyncRelayCommand(() => edit?.Invoke(this) ?? Task.CompletedTask);
            DeleteCommand = new AsyncRelayCommand(() => delete?.Invoke(this) ?? Task.CompletedTask);
        }

        public TunnelDesired Desired { get; }

        public IAsyncRelayCommand EditCommand { get; }

        public IAsyncRelayCommand DeleteCommand { get; }

        public string Id => Desired.Id;

        public string Name => Desired.Name;

        public string KindLabel => Desired.Kind switch
        {
            TunnelKind.WireGuard => "WireGuard",
            TunnelKind.Gre => "GRE",
            TunnelKind.IpIp => "IPIP",
            _ => Desired.Kind.ToString()
        };

        public string DesiredStateLabel => Desired.DesiredState switch
        {
            DesiredPresence.Absent => "移除",
            DesiredPresence.Down => "down",
            DesiredPresence.Up => "up",
            _ => Desired.DesiredState.ToString()
        };

        public string MtuLabel => Desired.Mtu is { } mtu
            ? mtu.ToString(CultureInfo.InvariantCulture)
            : "默认";

        public string AddressSummary => ViewModelFormat.JoinOrDash(Desired.Addresses);

        public string EndpointSummary
        {
            get
            {
                return Desired.Kind switch
                {
                    TunnelKind.WireGuard => Desired.WireGuard is { } wireGuard
                        ? $"{wireGuard.Peers.Count} 个 peer · 端口 {wireGuard.ListenPort?.ToString(CultureInfo.InvariantCulture) ?? "随机"}"
                        : ViewModelFormat.Dash,
                    TunnelKind.Gre => Desired.Gre is { } gre ? $"{gre.Local} → {gre.Remote}" : ViewModelFormat.Dash,
                    TunnelKind.IpIp => Desired.IpIp is { } ipip ? $"{ipip.Local} → {ipip.Remote}" : ViewModelFormat.Dash,
                    _ => ViewModelFormat.Dash
                };
            }
        }

        public string SecretRefs
        {
            get
            {
                var ids = NetworkResourceValidator.CollectSecretReferences(
                    new NodeConfiguration { Name = "row", Tunnels = [Desired] });
                return ViewModelFormat.JoinOrDash(ids);
            }
        }

        public string FlagsLabel
        {
            get
            {
                var flags = new List<string>(2);
                if (Desired.AutoStart)
                {
                    flags.Add("自动启动");
                }

                if (Desired.AdoptExisting)
                {
                    flags.Add("接管现有");
                }

                return flags.Count == 0 ? ViewModelFormat.Dash : string.Join(" · ", flags);
            }
        }

        [ObservableProperty]
        private string _liveStatus;

        [ObservableProperty]
        private string _liveDetail;

        [ObservableProperty]
        private bool _hasIssue;

        public void ApplyLive(TunnelLiveState? live)
        {
            if (live is null || !live.Exists)
            {
                HasIssue = Desired.DesiredState != DesiredPresence.Absent;
                LiveStatus = Desired.DesiredState == DesiredPresence.Absent ? "已不存在" : "节点上不存在";
                LiveDetail = Desired.DesiredState == DesiredPresence.Absent
                    ? ViewModelFormat.Dash
                    : "推送后由 daemon 创建。";
                return;
            }

            var issues = new List<string>(3);
            var expectedUp = Desired.DesiredState == DesiredPresence.Up;
            if (live.Up != expectedUp)
            {
                issues.Add(expectedUp ? "链路是 down" : "链路是 up");
            }

            if (Desired.Mtu is { } mtu && live.Mtu != mtu)
            {
                issues.Add($"MTU {live.Mtu?.ToString(CultureInfo.InvariantCulture) ?? "—"} ≠ {mtu.ToString(CultureInfo.InvariantCulture)}");
            }

            var missing = Desired.Addresses
                .Where(address => !live.Addresses.Contains(address, StringComparer.Ordinal))
                .ToList();
            if (missing.Count > 0)
            {
                issues.Add("缺少地址 " + string.Join(", ", missing));
            }

            HasIssue = issues.Count > 0;
            LiveStatus = issues.Count == 0 ? "一致" : "不一致";
            LiveDetail = issues.Count == 0
                ? $"up={live.Up} · MTU {live.Mtu?.ToString(CultureInfo.InvariantCulture) ?? "—"} · peer {live.Peers.Count}"
                : string.Join("；", issues);
        }
    }

    /// <summary>
    /// Secret reference summary. Values never appear here; only whether a value exists locally, on the
    /// node, or on both, plus the short fingerprint prefix.
    /// </summary>
    public sealed partial class SecretRowViewModel : ObservableObject
    {
        public SecretRowViewModel(string secretId, string? localFingerprint, SecretDescriptor? remote)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(secretId);
            SecretId = secretId;
            LocalFingerprint = localFingerprint;

            if (!string.IsNullOrWhiteSpace(localFingerprint) && remote is not null &&
                string.Equals(remote.Sha256, localFingerprint, StringComparison.Ordinal))
            {
                SourceLabel = "本地值与节点一致";
                HasIssue = false;
            }
            else if (!string.IsNullOrWhiteSpace(localFingerprint) && remote is not null)
            {
                SourceLabel = "本地值与节点不同，推送时会上传";
                HasIssue = false;
            }
            else if (!string.IsNullOrWhiteSpace(localFingerprint))
            {
                SourceLabel = "仅本地有值，推送时会上传";
                HasIssue = false;
            }
            else if (remote is not null)
            {
                SourceLabel = "仅节点有值（本地缺失）";
                HasIssue = true;
            }
            else
            {
                SourceLabel = "本地与节点都缺少值";
                HasIssue = true;
            }

            FingerprintLabel = string.IsNullOrWhiteSpace(localFingerprint)
                ? ViewModelFormat.Dash
                : ViewModelFormat.ShortHash(localFingerprint, 8);
            RemoteFingerprintLabel = remote is null ? ViewModelFormat.Dash : ViewModelFormat.ShortHash(remote.Sha256, 8);
        }

        public string SecretId { get; }

        public string? LocalFingerprint { get; }

        [ObservableProperty]
        private string _sourceLabel;

        [ObservableProperty]
        private bool _hasIssue;

        public string FingerprintLabel { get; }

        public string RemoteFingerprintLabel { get; }

        public bool HasLocalValue => !string.IsNullOrWhiteSpace(LocalFingerprint);

        public string LocalValueLabel => HasLocalValue ? "已设置" : "未设置";
    }

    /// <summary>A live interface reported by the node, shown in the read-only live section.</summary>
    public sealed class LiveInterfaceRowViewModel
    {
        public LiveInterfaceRowViewModel(NetworkInterfaceState state, bool isManaged)
        {
            ArgumentNullException.ThrowIfNull(state);
            Name = state.Name;
            KindLabel = state.Kind switch
            {
                InterfaceKind.Physical => "物理",
                InterfaceKind.Dummy => "Dummy",
                InterfaceKind.Anycast => "Anycast",
                _ => state.Kind.ToString()
            };
            StateLabel = state.Exists ? (state.Up ? "up" : "down") : "不存在";
            MtuLabel = state.Mtu is { } mtu ? mtu.ToString(CultureInfo.InvariantCulture) : ViewModelFormat.Dash;
            AddressSummary = ViewModelFormat.JoinOrDash(state.Addresses);
            ManagedAddressSummary = ViewModelFormat.JoinOrDash(state.ManagedAddresses);
            OriginLabel = isManaged ? "期望中" : "仅节点";
            HasIssue = !isManaged || !state.Exists;
        }

        public string Name { get; }

        public string KindLabel { get; }

        public string StateLabel { get; }

        public string MtuLabel { get; }

        public string AddressSummary { get; }

        public string ManagedAddressSummary { get; }

        public string OriginLabel { get; }

        public bool HasIssue { get; }
    }

    /// <summary>A live tunnel reported by the node, including WireGuard peer counters.</summary>
    public sealed class LiveTunnelRowViewModel
    {
        public LiveTunnelRowViewModel(TunnelLiveState state, bool isManaged)
        {
            ArgumentNullException.ThrowIfNull(state);
            Name = state.Name;
            KindLabel = state.Kind switch
            {
                TunnelKind.WireGuard => "WireGuard",
                TunnelKind.Gre => "GRE",
                TunnelKind.IpIp => "IPIP",
                _ => state.Kind.ToString()
            };
            StateLabel = state.Exists ? (state.Up ? "up" : "down") : "不存在";
            MtuLabel = state.Mtu is { } mtu ? mtu.ToString(CultureInfo.InvariantCulture) : ViewModelFormat.Dash;
            AddressSummary = ViewModelFormat.JoinOrDash(state.Addresses);
            OriginLabel = isManaged ? "期望中" : "仅节点";
            HasIssue = !isManaged || !state.Exists;
            Peers = [.. state.Peers.Select(static peer => new WireGuardPeerRowViewModel(peer))];
        }

        public bool HasPeers => Peers.Count > 0;

        public string Name { get; }

        public string KindLabel { get; }

        public string StateLabel { get; }

        public string MtuLabel { get; }

        public string AddressSummary { get; }

        public string OriginLabel { get; }

        public bool HasIssue { get; }

        public IReadOnlyList<WireGuardPeerRowViewModel> Peers { get; }
    }

    /// <summary>One WireGuard peer as reported by <c>wg show</c>.</summary>
    public sealed class WireGuardPeerRowViewModel
    {
        public WireGuardPeerRowViewModel(WireGuardPeerState peer)
        {
            ArgumentNullException.ThrowIfNull(peer);
            PublicKeyLabel = ViewModelFormat.ShortHash(peer.PublicKey, 16);
            PublicKey = peer.PublicKey;
            EndpointLabel = string.IsNullOrWhiteSpace(peer.Endpoint) ? ViewModelFormat.Dash : peer.Endpoint;
            HandshakeLabel = string.IsNullOrWhiteSpace(peer.LatestHandshake) ? "从未" : peer.LatestHandshake;
            TransferLabel = $"{ViewModelFormat.Bytes(peer.TransferRx)} ↓ · {ViewModelFormat.Bytes(peer.TransferTx)} ↑";
            AllowedIpsLabel = ViewModelFormat.JoinOrDash(peer.AllowedIps);
        }

        public string PublicKey { get; }

        public string PublicKeyLabel { get; }

        public string EndpointLabel { get; }

        public string HandshakeLabel { get; }

        public string TransferLabel { get; }

        public string AllowedIpsLabel { get; }
    }

    /// <summary>One drift item reported by <c>/v1/state</c>.</summary>
    public sealed class DriftRowViewModel
    {
        public DriftRowViewModel(DriftItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            KindLabel = item.Kind switch
            {
                "missing_file" => "文件缺失",
                "changed_file" => "文件被改动",
                "missing_interface" => "接口缺失",
                "changed_interface" => "接口漂移",
                "missing_tunnel" => "隧道缺失",
                "changed_tunnel" => "隧道漂移",
                _ => item.Kind
            };
            Target = item.Target;
            Detail = item.Detail;
        }

        public string KindLabel { get; }

        public string Target { get; }

        public string Detail { get; }

        public string Remedy => KindLabel switch
        {
            "文件缺失" or "文件被改动" => "重新 apply，或点击“立即对账”让 daemon 用当前代次重建受管文件。",
            "接口缺失" or "接口漂移" => "确认接口期望态后重新 apply；autostart 接口可由对账恢复。",
            "隧道缺失" or "隧道漂移" => "确认隧道期望态与密钥值后重新 apply。",
            _ => "核对节点状态后重新 apply 或对账。"
        };
    }
}
