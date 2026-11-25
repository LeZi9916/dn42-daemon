using Dn42Daemon.Contracts.Protocol;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    /// <summary>
    /// Source from which a node's identity values were obtained.
    /// </summary>
    [JsonConverter(typeof(JsonStringEnumConverter<IdentitySource>))]
    public enum IdentitySource
    {
        /// <summary>Values were entered directly in the editor form.</summary>
        Form,
        /// <summary>Values were imported from a file.</summary>
        File
    }

    /// <summary>
    /// Membership and address information for the dn42 network.
    /// </summary>
    public sealed class InetIdentity
    {
        /// <summary>
        /// Gets or initializes whether the node is a dn42 member.
        /// </summary>
        public bool Member { get; init; }

        /// <summary>
        /// Gets or initializes the member's own IPv4 address.
        /// </summary>
        public string OwnIpv4 { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the member's own IPv6 address.
        /// </summary>
        public string OwnIpv6 { get; init; } = string.Empty;
    }

    /// <summary>
    /// Identity values used when generating BIRD configuration for a node.
    /// </summary>
    public sealed class NodeIdentity
    {
        /// <summary>
        /// Gets or initializes where the identity values came from.
        /// </summary>
        public IdentitySource Source { get; init; } = IdentitySource.File;

        /// <summary>
        /// Gets or initializes the node's own IPv4 address.
        /// </summary>
        public string OwnIpv4 { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the node's own IPv6 address.
        /// </summary>
        public string OwnIpv6 { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the node's internal autonomous system number.
        /// </summary>
        public uint InternalAsn { get; init; }

        /// <summary>
        /// Gets or initializes the dn42 membership identity.
        /// </summary>
        public InetIdentity Inet { get; init; } = new();

        /// <summary>
        /// Gets or initializes the numeric node identifier.
        /// </summary>
        public int NodeId { get; init; }

        /// <summary>
        /// Gets or initializes the numeric region identifier.
        /// </summary>
        public int Region { get; init; }

        /// <summary>
        /// Gets or initializes the numeric country identifier.
        /// </summary>
        public int Country { get; init; }

        /// <summary>
        /// Gets or initializes the minimum bandwidth value used in generated configuration.
        /// </summary>
        public int MinBandwidth { get; init; }

        /// <summary>
        /// Gets or initializes the large community template for route origin.
        /// </summary>
        public string RouteOriginLargeCommunity { get; init; } = "(4242423377, 1, NODE_ID)";

        /// <summary>
        /// Gets or initializes the large community for the route region.
        /// </summary>
        public string RouteRegionLargeCommunity { get; init; } = "(4242423377, 644, 145)";

        /// <summary>
        /// Gets or initializes the large community for the node's own IP.
        /// </summary>
        public string NodeOwnIpLargeCommunity { get; init; } = "(4242423377, 2, 1)";

        /// <summary>
        /// Gets or initializes additional BIRD define name and value pairs.
        /// </summary>
        public Dictionary<string, string> ExtraDefines { get; init; } = [];

        /// <summary>
        /// Gets or initializes the BIRD router ID expression.
        /// </summary>
        public string RouterId { get; init; } = "OWNIP";
    }

    /// <summary>
    /// Connection and authentication settings for a node.
    /// </summary>
    public sealed class NodeConnectionSettings
    {
        /// <summary>
        /// Gets or initializes the base URL of the daemon API.
        /// </summary>
        public string BaseUrl { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes whether an SSH tunnel is used to reach the daemon.
        /// </summary>
        public bool UseSshTunnel { get; init; }

        /// <summary>
        /// Gets or initializes the SSH tunnel host.
        /// </summary>
        public string SshHost { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the SSH tunnel user.
        /// </summary>
        public string SshUser { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the SSH port.
        /// </summary>
        public int SshPort { get; init; } = 22;

        /// <summary>
        /// Gets or initializes the remote daemon port forwarded through the SSH tunnel.
        /// </summary>
        public int RemotePort { get; init; } = 8787;

        /// <summary>
        /// Gets or initializes the authentication method.
        /// </summary>
        public AuthenticationMethod AuthenticationMethod { get; init; } = AuthenticationMethod.OpenPgp;

        /// <summary>
        /// Gets or initializes the pinned PGP fingerprint of the daemon.
        /// </summary>
        public string PinnedPgpFingerprint { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the pinned armored PGP public key of the daemon.
        /// </summary>
        public string PinnedPgpPublicKeyArmored { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the path to the client's PGP secret key.
        /// </summary>
        public string ClientPgpSecretKeyPath { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the client's SSH principal.
        /// </summary>
        public string ClientSshPrincipal { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the path to the client's SSH private key.
        /// </summary>
        public string ClientSshPrivateKeyPath { get; init; } = string.Empty;
    }

    /// <summary>
    /// Configuration document for one node.
    /// </summary>
    public sealed class NodeConfiguration
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 2;

        /// <summary>
        /// Gets or initializes the node name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the node identity values.
        /// </summary>
        public NodeIdentity Identity { get; init; } = new();

        /// <summary>
        /// Gets or initializes the connection settings, if configured.
        /// </summary>
        public NodeConnectionSettings? Connection { get; init; }

        /// <summary>
        /// Gets or initializes the node variables.
        /// </summary>
        public Dictionary<string, string> Variables { get; init; } = [];

        /// <summary>
        /// Gets or initializes the network interfaces.
        /// </summary>
        public List<InterfaceDesired> Interfaces { get; init; } = [];

        /// <summary>
        /// Gets or initializes the network tunnels.
        /// </summary>
        public List<TunnelDesired> Tunnels { get; init; } = [];
    }

    /// <summary>
    /// Options that modify how an apply manifest is processed.
    /// </summary>
    public sealed class ManifestOptions
    {
        /// <summary>
        /// Gets or initializes whether safety checks are bypassed.
        /// </summary>
        public bool Force { get; init; }

        /// <summary>
        /// Gets or initializes whether potentially dangerous changes are allowed.
        /// </summary>
        public bool AllowDangerous { get; init; }

        /// <summary>
        /// Gets or initializes the commit-confirm timeout in seconds.
        /// </summary>
        public int? CommitConfirmSeconds { get; init; }
    }

    /// <summary>
    /// Manifest describing a desired state to apply to a node.
    /// </summary>
    public sealed class ApplyManifest
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the name of the node to apply to.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets or initializes the generation the operation starts from.
        /// </summary>
        public long BaseGeneration { get; init; }

        /// <summary>
        /// Gets or initializes the identifier of the apply request.
        /// </summary>
        public required string RequestId { get; init; }

        /// <summary>
        /// Gets or initializes the desired BIRD configuration state.
        /// </summary>
        public BirdDesiredState Bird { get; init; } = new();

        /// <summary>
        /// Gets or initializes the desired network resources.
        /// </summary>
        public DesiredResources Resources { get; init; } = new();

        /// <summary>
        /// Gets or initializes the blobs keyed by their hash.
        /// </summary>
        public Dictionary<string, byte[]> Blobs { get; init; } = [];

        /// <summary>
        /// Gets or initializes the secret values keyed by secret identifier.
        /// </summary>
        public Dictionary<string, string> SecretValues { get; init; } = [];

        /// <summary>
        /// Gets or initializes the processing options.
        /// </summary>
        public ManifestOptions Options { get; init; } = new();
    }
}
