using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>A network resource row that can participate in a batch operation.</summary>
public abstract partial class NetworkResourceRowViewModel : ObservableObject
{
    /// <summary>Tracks whether the row is selected for a batch operation.</summary>
    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A live resource row with its eligibility for project import.</summary>
/// <param name="importIssue">The reason import is unavailable, or null when import is allowed.</param>
public abstract class LiveResourceRowViewModel(string? importIssue) : NetworkResourceRowViewModel
{
    /// <summary>Gets the reason import is unavailable for this row.</summary>
    public string? ImportIssue { get; } = importIssue;

    /// <summary>Gets whether this row can be imported into the project.</summary>
    public bool CanImport => ImportIssue is null;
}

/// <summary>
/// One desired interface compared against what the node reported. The row is the primary list on
/// the network page: it is editable offline and shows the live diff once state has been fetched.
/// </summary>
public sealed partial class InterfaceRowViewModel : NetworkResourceRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the InterfaceRowViewModel class.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <param name="edit">The optional edit.</param>
    /// <param name="delete">The optional delete.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

    /// <summary>
    /// Gets or sets the desired.
    /// </summary>
    public InterfaceDesired Desired { get; }

    /// <summary>
    /// Gets or sets the edit Command.
    /// </summary>
    public IAsyncRelayCommand EditCommand { get; }

    /// <summary>
    /// Gets or sets the delete Command.
    /// </summary>
    public IAsyncRelayCommand DeleteCommand { get; }

    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public string Id => Desired.Id;

    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    public string Name => Desired.Name;

    /// <summary>
    /// Gets or sets the kind Label.
    /// </summary>
    public string KindLabel => Desired.Kind switch
    {
        InterfaceKind.Physical => "物理",
        InterfaceKind.Dummy => "Dummy",
        InterfaceKind.Anycast => "Anycast",
        _ => Desired.Kind.ToString()
    };

    /// <summary>
    /// Gets or sets the desired State Label.
    /// </summary>
    public string DesiredStateLabel => Desired.DesiredState switch
    {
        DesiredPresence.Absent => "移除",
        DesiredPresence.Down => "down",
        DesiredPresence.Up => "up",
        _ => Desired.DesiredState.ToString()
    };

    /// <summary>Gets whether the configured interface should be up.</summary>
    public bool IsDesiredUp => Desired.DesiredState == DesiredPresence.Up;

    /// <summary>Gets whether the configured interface should remain down.</summary>
    public bool IsDesiredDown => Desired.DesiredState == DesiredPresence.Down;

    /// <summary>
    /// Gets or sets the mtu Label.
    /// </summary>
    public string MtuLabel => Desired.Mtu is { } mtu
        ? mtu.ToString(CultureInfo.InvariantCulture)
        : "默认";

    /// <summary>
    /// Gets or sets the address Summary.
    /// </summary>
    public string AddressSummary => ViewModelFormat.JoinOrDash(Desired.Addresses.Select(static address => address.Cidr));

    /// <summary>
    /// Gets or sets the flags Label.
    /// </summary>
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

    /// <summary>
    /// Backing field for the live Status observable property.
    /// </summary>
    [ObservableProperty]
    private string _liveStatus;

    /// <summary>
    /// Backing field for the live Detail observable property.
    /// </summary>
    [ObservableProperty]
    private string _liveDetail;

    /// <summary>
    /// Backing field for the has Issue observable property.
    /// </summary>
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
public sealed partial class TunnelRowViewModel : NetworkResourceRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the TunnelRowViewModel class.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <param name="edit">The optional edit.</param>
    /// <param name="delete">The optional delete.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

    /// <summary>
    /// Gets or sets the desired.
    /// </summary>
    public TunnelDesired Desired { get; }

    /// <summary>
    /// Gets or sets the edit Command.
    /// </summary>
    public IAsyncRelayCommand EditCommand { get; }

    /// <summary>
    /// Gets or sets the delete Command.
    /// </summary>
    public IAsyncRelayCommand DeleteCommand { get; }

    /// <summary>
    /// Gets or sets the id.
    /// </summary>
    public string Id => Desired.Id;

    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    public string Name => Desired.Name;

    /// <summary>
    /// Gets or sets the kind Label.
    /// </summary>
    public string KindLabel => Desired.Kind switch
    {
        TunnelKind.WireGuard => "WireGuard",
        TunnelKind.Gre => "GRE",
        TunnelKind.IpIp => "IPIP",
        _ => Desired.Kind.ToString()
    };

    /// <summary>
    /// Gets or sets the desired State Label.
    /// </summary>
    public string DesiredStateLabel => Desired.DesiredState switch
    {
        DesiredPresence.Absent => "移除",
        DesiredPresence.Down => "down",
        DesiredPresence.Up => "up",
        _ => Desired.DesiredState.ToString()
    };

    /// <summary>Gets whether the tunnel is configured to be up.</summary>
    public bool IsDesiredUp => Desired.DesiredState == DesiredPresence.Up;

    /// <summary>Gets whether the tunnel is configured to be down.</summary>
    public bool IsDesiredDown => Desired.DesiredState == DesiredPresence.Down;

    /// <summary>
    /// Gets or sets the mtu Label.
    /// </summary>
    public string MtuLabel => Desired.Mtu is { } mtu
        ? mtu.ToString(CultureInfo.InvariantCulture)
        : "默认";

    /// <summary>
    /// Gets or sets the address Summary.
    /// </summary>
    public string AddressSummary => ViewModelFormat.JoinOrDash(Desired.Addresses);

    /// <summary>
    /// Gets or sets the endpoint Summary.
    /// </summary>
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

    /// <summary>
    /// Gets or sets the secret Refs.
    /// </summary>
    public string SecretRefs
    {
        get
        {
            var ids = NetworkResourceValidator.CollectSecretReferences(
                new NodeConfiguration { Name = "row", Tunnels = [Desired] });
            return ViewModelFormat.JoinOrDash(ids);
        }
    }

    /// <summary>
    /// Gets or sets the flags Label.
    /// </summary>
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

    /// <summary>
    /// Backing field for the live Status observable property.
    /// </summary>
    [ObservableProperty]
    private string _liveStatus;

    /// <summary>
    /// Backing field for the live Detail observable property.
    /// </summary>
    [ObservableProperty]
    private string _liveDetail;

    /// <summary>
    /// Backing field for the has Issue observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasIssue;

    /// <summary>
    /// Applies the live.
    /// </summary>
    /// <param name="live">The optional live.</param>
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

/// <summary>Describes a filter for the local value of a secret reference.</summary>
/// <param name="Label">The displayed option.</param>
/// <param name="HasLocalValue">The required local state, or null to show every reference.</param>
public sealed record SecretReferenceFilterOption(string Label, bool? HasLocalValue)
{
    /// <summary>Gets the option that shows every reference.</summary>
    public static SecretReferenceFilterOption All { get; } = new("全部", null);

    /// <summary>Gets the display options in the order shown by the filter.</summary>
    public static IReadOnlyList<SecretReferenceFilterOption> Options { get; } =
        [All, new("未设置", false), new("已设置", true)];
}

/// <summary>
/// Secret reference summary. Values never appear here; only whether a value exists locally, on the
/// node, or on both, plus the short fingerprint prefix.
/// </summary>
public sealed partial class SecretRowViewModel : ObservableObject
{
    /// <summary>
    /// Initializes a new instance of the SecretRowViewModel class.
    /// </summary>
    /// <param name="secretId">The secret Id.</param>
    /// <param name="localFingerprint">The optional local Fingerprint.</param>
    /// <param name="remote">The optional remote.</param>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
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

    /// <summary>
    /// Gets or sets the secret Id.
    /// </summary>
    public string SecretId { get; }

    /// <summary>
    /// Gets or sets the local Fingerprint.
    /// </summary>
    public string? LocalFingerprint { get; }

    /// <summary>
    /// Backing field for the source Label observable property.
    /// </summary>
    [ObservableProperty]
    private string _sourceLabel;

    /// <summary>
    /// Backing field for the has Issue observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasIssue;

    /// <summary>
    /// Gets or sets the fingerprint Label.
    /// </summary>
    public string FingerprintLabel { get; }

    /// <summary>
    /// Gets or sets the remote Fingerprint Label.
    /// </summary>
    public string RemoteFingerprintLabel { get; }

    /// <summary>
    /// Gets a value indicating whether local Value is available.
    /// </summary>
    public bool HasLocalValue => !string.IsNullOrWhiteSpace(LocalFingerprint);

    /// <summary>
    /// Gets or sets the local Value Label.
    /// </summary>
    public string LocalValueLabel => HasLocalValue ? "已设置" : "未设置";
}

/// <summary>A live interface reported by the node, shown in the read-only live section.</summary>
public sealed class LiveInterfaceRowViewModel : LiveResourceRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the LiveInterfaceRowViewModel class.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="isManaged">Whether is Managed should be applied.</param>
    /// <param name="importIssue">The reason the resource cannot be imported, when applicable.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public LiveInterfaceRowViewModel(NetworkInterfaceState state, bool isManaged, string? importIssue = null)
        : base(importIssue)
    {
        ArgumentNullException.ThrowIfNull(state);
        State = state;
        Name = state.Name;
        KindLabel = state.Kind switch
        {
            InterfaceKind.Physical => "物理",
            InterfaceKind.Dummy => "Dummy",
            InterfaceKind.Anycast => "Anycast",
            _ => state.Kind.ToString()
        };
        IsUp = state.Exists && state.Up;
        IsDown = state.Exists && !state.Up;
        StateLabel = IsUp ? "up" : IsDown ? "down" : "不存在";
        MtuLabel = state.Mtu is { } mtu ? mtu.ToString(CultureInfo.InvariantCulture) : ViewModelFormat.Dash;
        AddressSummary = ViewModelFormat.JoinOrDash(state.Addresses);
        ManagedAddressSummary = ViewModelFormat.JoinOrDash(state.ManagedAddresses);
        OriginLabel = isManaged ? "期望中" : "仅节点";
    }

    /// <summary>Gets the full observation from the node.</summary>
    public NetworkInterfaceState State { get; }

    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets or sets the kind Label.
    /// </summary>
    public string KindLabel { get; }

    /// <summary>
    /// Gets or sets the state Label.
    /// </summary>
    public string StateLabel { get; }

    /// <summary>
    /// Gets or sets the mtu Label.
    /// </summary>
    public string MtuLabel { get; }

    /// <summary>
    /// Gets or sets the address Summary.
    /// </summary>
    public string AddressSummary { get; }

    /// <summary>
    /// Gets or sets the managed Address Summary.
    /// </summary>
    public string ManagedAddressSummary { get; }

    /// <summary>
    /// Gets or sets the origin Label.
    /// </summary>
    public string OriginLabel { get; }

    /// <summary>Gets whether the interface exists and is up.</summary>
    public bool IsUp { get; }

    /// <summary>Gets whether the interface exists and is down.</summary>
    public bool IsDown { get; }
}

/// <summary>A live tunnel reported by the node, including WireGuard peer counters.</summary>
public sealed class LiveTunnelRowViewModel : LiveResourceRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the LiveTunnelRowViewModel class.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <param name="isManaged">Whether is Managed should be applied.</param>
    /// <param name="importIssue">The reason the resource cannot be imported, when applicable.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public LiveTunnelRowViewModel(TunnelLiveState state, bool isManaged, string? importIssue = null)
        : base(importIssue)
    {
        ArgumentNullException.ThrowIfNull(state);
        State = state;
        Name = state.Name;
        KindLabel = state.Kind switch
        {
            TunnelKind.WireGuard => "WireGuard",
            TunnelKind.Gre => "GRE",
            TunnelKind.IpIp => "IPIP",
            _ => state.Kind.ToString()
        };
        StateLabel = IsUp ? "up" : IsDown ? "down" : "不存在";
        MtuLabel = state.Mtu is { } mtu ? mtu.ToString(CultureInfo.InvariantCulture) : ViewModelFormat.Dash;
        AddressSummary = ViewModelFormat.JoinOrDash(state.Addresses);
        OriginLabel = isManaged ? "期望中" : "仅节点";
        Peers = [.. state.Peers.Select(static peer => new WireGuardPeerRowViewModel(peer))];
    }

    /// <summary>Gets the full observation from the node.</summary>
    public TunnelLiveState State { get; }

    /// <summary>
    /// Gets a value indicating whether peers is available.
    /// </summary>
    public bool HasPeers => Peers.Count > 0;

    /// <summary>Gets whether the WireGuard tunnel has no reported peers.</summary>
    public bool HasNoWireGuardPeers => State.Kind == TunnelKind.WireGuard && !HasPeers;

    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets or sets the kind Label.
    /// </summary>
    public string KindLabel { get; }

    /// <summary>
    /// Gets or sets the state Label.
    /// </summary>
    public string StateLabel { get; }

    /// <summary>
    /// Gets or sets the mtu Label.
    /// </summary>
    public string MtuLabel { get; }

    /// <summary>
    /// Gets or sets the address Summary.
    /// </summary>
    public string AddressSummary { get; }

    /// <summary>
    /// Gets or sets the origin Label.
    /// </summary>
    public string OriginLabel { get; }

    /// <summary>Gets whether the tunnel exists and is administratively up.</summary>
    public bool IsUp => State.Exists && State.Up;

    /// <summary>Gets whether the tunnel exists and is administratively down.</summary>
    public bool IsDown => State.Exists && !State.Up;

    /// <summary>
    /// Gets or sets the peers.
    /// </summary>
    public IReadOnlyList<WireGuardPeerRowViewModel> Peers { get; }
}

/// <summary>One WireGuard peer as reported by <c>wg show</c>.</summary>
public sealed class WireGuardPeerRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the WireGuardPeerRowViewModel class.
    /// </summary>
    /// <param name="peer">The peer to process.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

    /// <summary>
    /// Gets or sets the public Key.
    /// </summary>
    public string PublicKey { get; }

    /// <summary>
    /// Gets or sets the public Key Label.
    /// </summary>
    public string PublicKeyLabel { get; }

    /// <summary>
    /// Gets or sets the endpoint Label.
    /// </summary>
    public string EndpointLabel { get; }

    /// <summary>
    /// Gets or sets the handshake Label.
    /// </summary>
    public string HandshakeLabel { get; }

    /// <summary>
    /// Gets or sets the transfer Label.
    /// </summary>
    public string TransferLabel { get; }

    /// <summary>
    /// Gets or sets the allowed Ips Label.
    /// </summary>
    public string AllowedIpsLabel { get; }
}

/// <summary>One drift item reported by <c>/v2/state</c>.</summary>
public sealed class DriftRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the DriftRowViewModel class.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

    /// <summary>
    /// Gets or sets the kind Label.
    /// </summary>
    public string KindLabel { get; }

    /// <summary>
    /// Gets or sets the target.
    /// </summary>
    public string Target { get; }

    /// <summary>
    /// Gets or sets the detail.
    /// </summary>
    public string Detail { get; }

    /// <summary>
    /// Gets or sets the remedy.
    /// </summary>
    public string Remedy => KindLabel switch
    {
        "文件缺失" or "文件被改动" => "重新 apply，或点击“立即对账”让 daemon 用当前代次重建受管文件。",
        "接口缺失" or "接口漂移" => "确认接口期望态后重新 apply；autostart 接口可由对账恢复。",
        "隧道缺失" or "隧道漂移" => "确认隧道期望态与密钥值后重新 apply。",
        _ => "核对节点状态后重新 apply 或对账。"
    };
}
