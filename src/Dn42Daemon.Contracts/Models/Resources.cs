using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    [JsonConverter(typeof(JsonStringEnumConverter<DesiredPresence>))]
    public enum DesiredPresence
    {
        Absent,
        Down,
        Up
    }

    [JsonConverter(typeof(JsonStringEnumConverter<InterfaceKind>))]
    public enum InterfaceKind
    {
        Physical,
        Dummy,
        Anycast
    }

    [JsonConverter(typeof(JsonStringEnumConverter<TunnelKind>))]
    public enum TunnelKind
    {
        WireGuard,
        Gre,
        IpIp
    }

    public sealed class InterfaceAddress
    {
        public required string Cidr { get; init; }

        public bool Owned { get; init; } = true;

        public string? Scope { get; init; }

        public string? Label { get; init; }
    }

    public sealed class InterfaceDesired
    {
        public required string Id { get; init; }

        public required string Name { get; init; }

        public InterfaceKind Kind { get; init; }

        public DesiredPresence DesiredState { get; init; }

        public bool AutoStart { get; init; } = true;

        public int? Mtu { get; init; }

        public List<InterfaceAddress> Addresses { get; init; } = [];

        public bool AdoptExisting { get; init; }
    }

    public sealed class WireGuardPeer
    {
        public required string PublicKey { get; init; }

        public string? PresharedKeyRef { get; init; }

        public string? Endpoint { get; init; }

        public List<string> AllowedIps { get; init; } = [];

        public int? PersistentKeepalive { get; init; }
    }

    public sealed class WireGuardSettings
    {
        public int? ListenPort { get; init; }

        public string? PrivateKeyRef { get; init; }

        public List<WireGuardPeer> Peers { get; init; } = [];
    }

    public sealed class GreSettings
    {
        public required string Local { get; init; }

        public required string Remote { get; init; }

        public int? Ttl { get; init; }

        public uint? Key { get; init; }
    }

    public sealed class IpIpSettings
    {
        public required string Local { get; init; }

        public required string Remote { get; init; }

        public int? Ttl { get; init; }
    }

    public sealed class TunnelDesired
    {
        public required string Id { get; init; }

        public required string Name { get; init; }

        public TunnelKind Kind { get; init; }

        public DesiredPresence DesiredState { get; init; }

        public bool AutoStart { get; init; }

        public int? Mtu { get; init; }

        public List<string> Addresses { get; init; } = [];

        public string? UnderlayInterface { get; init; }

        public WireGuardSettings? WireGuard { get; init; }

        public GreSettings? Gre { get; init; }

        public IpIpSettings? IpIp { get; init; }

        public bool AdoptExisting { get; init; }
    }

    public sealed class SecretDescriptor
    {
        public required string Id { get; init; }

        public required string Label { get; init; }

        public required string Sha256 { get; init; }
    }

    public sealed class DesiredResources
    {
        public List<InterfaceDesired> Interfaces { get; init; } = [];

        public List<TunnelDesired> Tunnels { get; init; } = [];

        public List<SecretDescriptor> Secrets { get; init; } = [];
    }
}
