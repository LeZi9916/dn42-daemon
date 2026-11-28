using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Globalization;

namespace Dn42Daemon.Frontend.Services;

/// <summary>Converts observed links and stored node declarations to project resources.</summary>
internal static class LiveResourceImport
{
    /// <summary>Builds an interface declaration from an observation or the applied settings.</summary>
    /// <param name="live">The observed interface.</param>
    /// <param name="applied">The declaration already applied on the node, if available.</param>
    /// <param name="id">The unique project resource identifier.</param>
    /// <returns>The declaration to validate and stage in the project.</returns>
    internal static InterfaceDesired CreateInterface(NetworkInterfaceState live, InterfaceDesired? applied, string id)
    {
        return new InterfaceDesired
        {
            Id = id,
            Name = live.Name,
            Kind = live.Kind,
            DesiredState = live.Up ? DesiredPresence.Up : DesiredPresence.Down,
            AutoStart = applied?.AutoStart ?? false,
            Mtu = live.Mtu,
            Addresses = applied?.Addresses ?? [.. live.Addresses
                .Where(address => live.Kind == InterfaceKind.Physical || IsConfigurableAddress(address))
                .Select(address => new InterfaceAddress { Cidr = address, Owned = live.Kind != InterfaceKind.Physical })],
            AdoptExisting = true
        };
    }

    /// <summary>Builds a tunnel declaration with public settings and references to required secrets.</summary>
    /// <param name="live">The observed tunnel.</param>
    /// <param name="applied">The declaration already applied on the node, if available.</param>
    /// <param name="id">The unique project resource identifier.</param>
    /// <returns>The declaration to validate and stage in the project.</returns>
    internal static TunnelDesired CreateTunnel(TunnelLiveState live, TunnelDesired? applied, string id)
    {
        var local = live.LocalEndpoint;
        var remote = live.RemoteEndpoint;
        var hasEndpoints = NetworkRules.TryParseAddress(local, out _) && NetworkRules.TryParseAddress(remote, out _);
        return new TunnelDesired
        {
            Id = id,
            Name = live.Name,
            Kind = live.Kind,
            DesiredState = live.Up ? DesiredPresence.Up : DesiredPresence.Down,
            AutoStart = applied?.AutoStart ?? false,
            Mtu = live.Mtu,
            Addresses = applied?.Addresses ?? [.. live.Addresses.Where(IsConfigurableAddress)],
            UnderlayInterface = applied?.UnderlayInterface ?? live.UnderlayInterface,
            WireGuard = applied?.WireGuard ?? (live.Kind == TunnelKind.WireGuard ? CreateWireGuard(live, id) : null),
            Gre = applied?.Gre ?? (live.Kind == TunnelKind.Gre && hasEndpoints
                ? new GreSettings { Local = local!, Remote = remote!, Key = live.GreKey, Ttl = live.Ttl }
                : null),
            IpIp = applied?.IpIp ?? (live.Kind == TunnelKind.IpIp && hasEndpoints
                ? new IpIpSettings { Local = local!, Remote = remote!, Ttl = live.Ttl }
                : null),
            AdoptExisting = applied?.AdoptExisting ?? true
        };
    }

    /// <summary>Copies an interface with a new administrative state.</summary>
    /// <param name="source">The current interface declaration.</param>
    /// <param name="presence">The new project state.</param>
    /// <returns>A replacement declaration with the remaining settings copied.</returns>
    internal static InterfaceDesired WithPresence(InterfaceDesired source, DesiredPresence presence)
    {
        return new InterfaceDesired
        {
            Id = source.Id,
            Name = source.Name,
            Kind = source.Kind,
            DesiredState = presence,
            AutoStart = source.AutoStart,
            Mtu = source.Mtu,
            Addresses = source.Addresses,
            AdoptExisting = source.AdoptExisting
        };
    }

    /// <summary>Copies a tunnel with a new administrative state.</summary>
    /// <param name="source">The current tunnel declaration.</param>
    /// <param name="presence">The new project state.</param>
    /// <returns>A replacement declaration with the remaining settings copied.</returns>
    internal static TunnelDesired WithPresence(TunnelDesired source, DesiredPresence presence)
    {
        return new TunnelDesired
        {
            Id = source.Id,
            Name = source.Name,
            Kind = source.Kind,
            DesiredState = presence,
            AutoStart = source.AutoStart,
            Mtu = source.Mtu,
            Addresses = source.Addresses,
            UnderlayInterface = source.UnderlayInterface,
            WireGuard = source.WireGuard,
            Gre = source.Gre,
            IpIp = source.IpIp,
            AdoptExisting = source.AdoptExisting
        };
    }

    /// <summary>Maps WireGuard peers and assigns unique vault references to their secrets.</summary>
    /// <param name="live">The observed WireGuard state.</param>
    /// <param name="id">The project identifier used to name vault references.</param>
    /// <returns>The WireGuard settings, or null when the available data is incomplete.</returns>
    private static WireGuardSettings? CreateWireGuard(TunnelLiveState live, string id)
    {
        if (live.WireGuardListenPort is not { } port || live.Peers.Any(static peer => peer.HasPresharedKey is null))
        {
            return null;
        }

        return new WireGuardSettings
        {
            ListenPort = port == 0 ? null : port,
            FwMark = live.WireGuardFwMark,
            PrivateKeyRef = id + "-private",
            Peers = [.. live.Peers.Select((peer, index) => new WireGuardPeer
            {
                PublicKey = peer.PublicKey,
                Endpoint = peer.Endpoint,
                AllowedIps = peer.AllowedIps,
                PersistentKeepalive = peer.PersistentKeepalive,
                PresharedKeyRef = peer.HasPresharedKey == true
                    ? id + "-psk-" + (index + 1).ToString(CultureInfo.InvariantCulture)
                    : null
            })]
        };
    }

    /// <summary>Determines whether an address belongs in an explicit virtual link configuration.</summary>
    /// <param name="cidr">The observed interface address.</param>
    /// <returns>Whether the address is valid and is not an automatic IPv6 link-local address.</returns>
    private static bool IsConfigurableAddress(string cidr)
    {
        return NetworkRules.TryParseCidr(cidr, out var network) && !network.BaseAddress.IsIPv6LinkLocal;
    }
}
