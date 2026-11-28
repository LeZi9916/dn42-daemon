using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>A read-only snapshot opened from a node's live resource table.</summary>
public sealed class NetworkResourceDetailsViewModel
{
    /// <summary>Gets the window title for the observed resource.</summary>
    public string Title => $"{ResourceLabel} · {Name}";

    /// <summary>Gets the type of resource described by the window.</summary>
    public required string ResourceLabel { get; init; }

    /// <summary>Gets the Linux interface or tunnel name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the node that reported the resource.</summary>
    public required string NodeName { get; init; }

    /// <summary>Gets the resource kind displayed beside the name.</summary>
    public required string KindLabel { get; init; }

    /// <summary>Gets the administrative state reported by the node.</summary>
    public required string StateLabel { get; init; }

    /// <summary>Gets whether the resource is present and up.</summary>
    public bool IsUp { get; init; }

    /// <summary>Gets whether the resource is present and down.</summary>
    public bool IsDown { get; init; }

    /// <summary>Gets the basic resource attributes.</summary>
    public IReadOnlyList<NetworkDetailField> Overview { get; init; } = [];

    /// <summary>Gets the observed addresses and their ownership labels.</summary>
    public IReadOnlyList<NetworkDetailField> Addresses { get; init; } = [];

    /// <summary>Gets whether this resource has any reported or managed addresses.</summary>
    public bool HasAddresses => Addresses.Count > 0;

    /// <summary>Gets the protocol section heading for a tunnel.</summary>
    public string? ProtocolTitle { get; init; }

    /// <summary>Gets whether the protocol panel should be visible.</summary>
    public bool HasProtocol => ProtocolTitle is not null;

    /// <summary>Gets the tunnel protocol attributes.</summary>
    public IReadOnlyList<NetworkDetailField> Protocol { get; init; } = [];

    /// <summary>Gets whether this is a WireGuard tunnel.</summary>
    public bool IsWireGuard { get; init; }

    /// <summary>Gets whether the WireGuard tunnel has any peers.</summary>
    public bool HasPeers => Peers.Count > 0;

    /// <summary>Gets the observed peer records for a WireGuard tunnel.</summary>
    public IReadOnlyList<NetworkPeerDetails> Peers { get; init; } = [];

    /// <summary>Gets the reason the resource cannot be imported, or its availability for import.</summary>
    public required string ImportStatus { get; init; }

    /// <summary>Builds the snapshot for a live interface.</summary>
    /// <param name="nodeName">The node that reported the interface.</param>
    /// <param name="row">The observed interface row.</param>
    /// <returns>The details shown in the resource window.</returns>
    internal static NetworkResourceDetailsViewModel FromInterface(string nodeName, LiveInterfaceRowViewModel row)
    {
        var state = row.State;
        var reported = state.Addresses.ToHashSet(StringComparer.Ordinal);
        var managed = state.ManagedAddresses.ToHashSet(StringComparer.Ordinal);
        return new NetworkResourceDetailsViewModel
        {
            ResourceLabel = "接口详情",
            Name = row.Name,
            NodeName = nodeName,
            KindLabel = row.KindLabel,
            StateLabel = row.StateLabel,
            IsUp = row.IsUp,
            IsDown = row.IsDown,
            Overview =
            [
                Field("链路类型", state.LinkKind ?? state.LinkType),
                Field("运行状态", state.OperationalState),
                Field("MTU", row.MtuLabel),
                Field("来源", row.OriginLabel)
            ],
            Addresses = state.Addresses.Union(state.ManagedAddresses, StringComparer.Ordinal)
                .Select(address => new NetworkDetailField(address, managed.Contains(address)
                    ? (reported.Contains(address) ? "受管" : "受管 · 未回报")
                    : string.Empty)).ToList(),
            ImportStatus = row.ImportIssue ?? "可导入项目"
        };
    }

    /// <summary>Builds the snapshot for a live tunnel and its protocol-specific data.</summary>
    /// <param name="nodeName">The node that reported the tunnel.</param>
    /// <param name="row">The observed tunnel row.</param>
    /// <returns>The details shown in the resource window.</returns>
    internal static NetworkResourceDetailsViewModel FromTunnel(string nodeName, LiveTunnelRowViewModel row)
    {
        var state = row.State;
        var isWireGuard = state.Kind == TunnelKind.WireGuard;
        var protocol = new List<NetworkDetailField>();
        if (isWireGuard)
        {
            protocol.Add(Field("接口公钥", state.WireGuardPublicKey));
            protocol.Add(Field("监听端口", state.WireGuardListenPort?.ToString(CultureInfo.InvariantCulture)));
            protocol.Add(Field("FwMark", state.WireGuardFwMark is { } mark ? $"0x{mark:x}" : null));
        }
        else
        {
            protocol.Add(Field("本地端点", state.LocalEndpoint));
            protocol.Add(Field("远端端点", state.RemoteEndpoint));
            protocol.Add(Field("TTL", state.Ttl?.ToString(CultureInfo.InvariantCulture)));
            protocol.Add(Field("底层接口", state.UnderlayInterface));
            if (state.Kind == TunnelKind.Gre)
            {
                protocol.Add(Field("GRE Key", state.GreKey?.ToString(CultureInfo.InvariantCulture)));
            }
        }

        return new NetworkResourceDetailsViewModel
        {
            ResourceLabel = "隧道详情",
            Name = row.Name,
            NodeName = nodeName,
            KindLabel = row.KindLabel,
            StateLabel = row.StateLabel,
            IsUp = state.Exists && state.Up,
            IsDown = state.Exists && !state.Up,
            Overview = [Field("MTU", row.MtuLabel), Field("来源", row.OriginLabel)],
            Addresses = state.Addresses.Select(static address => new NetworkDetailField(address, string.Empty)).ToList(),
            ProtocolTitle = isWireGuard ? "WireGuard 接口" : "隧道端点",
            Protocol = protocol,
            IsWireGuard = isWireGuard,
            Peers = isWireGuard ? state.Peers.Select(BuildPeer).ToList() : [],
            ImportStatus = row.ImportIssue ?? "可导入项目"
        };
    }

    /// <summary>Formats one peer for detailed display with exact byte counts.</summary>
    /// <param name="peer">The peer reported by WireGuard.</param>
    /// <returns>Its public key and observation fields.</returns>
    private static NetworkPeerDetails BuildPeer(WireGuardPeerState peer)
    {
        var row = new WireGuardPeerRowViewModel(peer);
        var presharedKey = peer.HasPresharedKey switch
        {
            true => "已设置",
            false => "未设置",
            null => "未知"
        };
        return new NetworkPeerDetails(row.PublicKey,
        [
            Field("端点", row.EndpointLabel),
            Field("最近握手", row.HandshakeLabel),
            Field("接收", peer.TransferRx.ToString("N0", CultureInfo.InvariantCulture) + " 字节"),
            Field("发送", peer.TransferTx.ToString("N0", CultureInfo.InvariantCulture) + " 字节"),
            Field("AllowedIPs", row.AllowedIpsLabel),
            Field("保活间隔", peer.PersistentKeepalive?.ToString(CultureInfo.InvariantCulture)),
            Field("预共享密钥", presharedKey)
        ]);
    }

    /// <summary>Creates a detail field with a consistent fallback for missing values.</summary>
    /// <param name="label">The property label.</param>
    /// <param name="value">The value reported by the daemon.</param>
    /// <returns>A field ready for display.</returns>
    private static NetworkDetailField Field(string label, string? value)
    {
        return new NetworkDetailField(label, string.IsNullOrWhiteSpace(value) ? ViewModelFormat.Dash : value);
    }
}

/// <summary>One labeled value displayed in a resource section.</summary>
/// <param name="Label">The property name or CIDR address.</param>
/// <param name="Value">The displayed value or address ownership.</param>
public sealed record NetworkDetailField(string Label, string Value);

/// <summary>One WireGuard peer's complete observable details.</summary>
/// <param name="PublicKey">The peer's full WireGuard public key.</param>
/// <param name="Fields">The endpoint, handshake and traffic data.</param>
public sealed record NetworkPeerDetails(string PublicKey, IReadOnlyList<NetworkDetailField> Fields);
