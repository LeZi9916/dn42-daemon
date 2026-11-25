using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    /// <summary>
    /// Desired presence and administrative state of a network resource.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<DesiredPresence>))]
    public enum DesiredPresence
    {
        /// <summary>The resource should not exist.</summary>
        Absent,
        /// <summary>The resource should exist but be administratively down.</summary>
        Down,
        /// <summary>The resource should exist and be up.</summary>
        Up
    }

    /// <summary>
    /// Kinds of network interfaces managed by the daemon.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<InterfaceKind>))]
    public enum InterfaceKind
    {
        /// <summary>A pre-existing physical interface.</summary>
        Physical,
        /// <summary>A managed dummy interface.</summary>
        Dummy,
        /// <summary>A managed anycast interface.</summary>
        Anycast
    }

    /// <summary>
    /// Tunnel protocols supported by the daemon.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<TunnelKind>))]
    public enum TunnelKind
    {
        /// <summary>A WireGuard tunnel.</summary>
        WireGuard,
        /// <summary>A GRE tunnel.</summary>
        Gre,
        /// <summary>An IP-in-IP tunnel.</summary>
        IpIp
    }

    /// <summary>
    /// An address assigned to a desired network interface.
    /// </summary>
    public sealed class InterfaceAddress
    {
        /// <summary>
        /// Gets or initializes the address in CIDR notation.
        /// </summary>
        public required string Cidr { get; init; }

        /// <summary>
        /// Gets or initializes whether the address is managed by the daemon.
        /// </summary>
        public bool Owned { get; init; } = true;

        /// <summary>
        /// Gets or initializes the optional scope.
        /// </summary>
        public string? Scope { get; init; }

        /// <summary>
        /// Gets or initializes the optional address label.
        /// </summary>
        public string? Label { get; init; }
    }

    /// <summary>
    /// Desired state of a network interface.
    /// </summary>
    public sealed class InterfaceDesired
    {
        /// <summary>
        /// Gets or initializes the unique identifier of the interface.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the interface name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the interface kind.
        /// </summary>
        public InterfaceKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the desired presence and administrative state.
        /// </summary>
        public DesiredPresence DesiredState { get; init; }

        /// <summary>
        /// Gets or initializes whether the resource starts automatically.
        /// </summary>
        public bool AutoStart { get; init; } = true;

        /// <summary>
        /// Gets or initializes the maximum transmission unit, if set.
        /// </summary>
        public int? Mtu { get; init; }

        /// <summary>
        /// Gets or initializes the assigned addresses.
        /// </summary>
        public List<InterfaceAddress> Addresses { get; init; } = [];

        /// <summary>
        /// Gets or initializes whether an existing resource is adopted instead of recreated.
        /// </summary>
        public bool AdoptExisting { get; init; }
    }

    /// <summary>
    /// One peer in a WireGuard tunnel.
    /// </summary>
    public sealed class WireGuardPeer
    {
        /// <summary>
        /// Gets or initializes the peer's WireGuard public key.
        /// </summary>
        public required string PublicKey { get; init; }

        /// <summary>
        /// Gets or initializes the reference to the preshared key secret, if set.
        /// </summary>
        public string? PresharedKeyRef { get; init; }

        /// <summary>
        /// Gets or initializes the peer's endpoint, if set.
        /// </summary>
        public string? Endpoint { get; init; }

        /// <summary>
        /// Gets or initializes the peer's allowed IP ranges.
        /// </summary>
        public List<string> AllowedIps { get; init; } = [];

        /// <summary>
        /// Gets or initializes the persistent keepalive interval in seconds, if set.
        /// </summary>
        public int? PersistentKeepalive { get; init; }
    }

    /// <summary>
    /// WireGuard-specific tunnel settings.
    /// </summary>
    public sealed class WireGuardSettings
    {
        /// <summary>
        /// Gets or initializes the WireGuard listening port, if set.
        /// </summary>
        public int? ListenPort { get; init; }

        /// <summary>
        /// Gets or initializes the reference to the private key secret, if set.
        /// </summary>
        public string? PrivateKeyRef { get; init; }

        /// <summary>
        /// Gets or initializes the WireGuard peers.
        /// </summary>
        public List<WireGuardPeer> Peers { get; init; } = [];
    }

    /// <summary>
    /// GRE-specific tunnel settings.
    /// </summary>
    public sealed class GreSettings
    {
        /// <summary>
        /// Gets or initializes the local tunnel endpoint address.
        /// </summary>
        public required string Local { get; init; }

        /// <summary>
        /// Gets or initializes the remote tunnel endpoint address.
        /// </summary>
        public required string Remote { get; init; }

        /// <summary>
        /// Gets or initializes the time-to-live value, if set.
        /// </summary>
        public int? Ttl { get; init; }

        /// <summary>
        /// Gets or initializes the optional GRE key.
        /// </summary>
        public uint? Key { get; init; }
    }

    /// <summary>
    /// IPIP-specific tunnel settings.
    /// </summary>
    public sealed class IpIpSettings
    {
        /// <summary>
        /// Gets or initializes the local tunnel endpoint address.
        /// </summary>
        public required string Local { get; init; }

        /// <summary>
        /// Gets or initializes the remote tunnel endpoint address.
        /// </summary>
        public required string Remote { get; init; }

        /// <summary>
        /// Gets or initializes the time-to-live value, if set.
        /// </summary>
        public int? Ttl { get; init; }
    }

    /// <summary>
    /// Desired state of a tunnel interface.
    /// </summary>
    public sealed class TunnelDesired
    {
        /// <summary>
        /// Gets or initializes the unique identifier of the tunnel.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the tunnel interface name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the tunnel protocol.
        /// </summary>
        public TunnelKind Kind { get; init; }

        /// <summary>
        /// Gets or initializes the desired presence and administrative state.
        /// </summary>
        public DesiredPresence DesiredState { get; init; }

        /// <summary>
        /// Gets or initializes whether the resource starts automatically.
        /// </summary>
        public bool AutoStart { get; init; }

        /// <summary>
        /// Gets or initializes the maximum transmission unit, if set.
        /// </summary>
        public int? Mtu { get; init; }

        /// <summary>
        /// Gets or initializes the assigned addresses.
        /// </summary>
        public List<string> Addresses { get; init; } = [];

        /// <summary>
        /// Gets or initializes the underlying interface used by the tunnel, if set.
        /// </summary>
        public string? UnderlayInterface { get; init; }

        /// <summary>
        /// Gets or initializes the WireGuard-specific settings, if applicable.
        /// </summary>
        public WireGuardSettings? WireGuard { get; init; }

        /// <summary>
        /// Gets or initializes the GRE-specific settings, if applicable.
        /// </summary>
        public GreSettings? Gre { get; init; }

        /// <summary>
        /// Gets or initializes the IPIP-specific settings, if applicable.
        /// </summary>
        public IpIpSettings? IpIp { get; init; }

        /// <summary>
        /// Gets or initializes whether an existing resource is adopted instead of recreated.
        /// </summary>
        public bool AdoptExisting { get; init; }
    }

    /// <summary>
    /// Descriptor for a stored secret without exposing its value.
    /// </summary>
    public sealed class SecretDescriptor
    {
        /// <summary>
        /// Gets or initializes the unique identifier of the secret.
        /// </summary>
        public required string Id { get; init; }

        /// <summary>
        /// Gets or initializes the human-readable label of the secret.
        /// </summary>
        public required string Label { get; init; }

        /// <summary>
        /// Gets or initializes the SHA-256 hash of the secret value.
        /// </summary>
        public required string Sha256 { get; init; }
    }

    /// <summary>
    /// Desired network resources for a node.
    /// </summary>
    public sealed class DesiredResources
    {
        /// <summary>
        /// Gets or initializes the network interfaces.
        /// </summary>
        public List<InterfaceDesired> Interfaces { get; init; } = [];

        /// <summary>
        /// Gets or initializes the network tunnels.
        /// </summary>
        public List<TunnelDesired> Tunnels { get; init; } = [];

        /// <summary>
        /// Gets or initializes the secret descriptors.
        /// </summary>
        public List<SecretDescriptor> Secrets { get; init; } = [];
    }
}
