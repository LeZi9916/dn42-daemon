using Dn42Daemon.Contracts.Protocol;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    [JsonConverter(typeof(JsonStringEnumConverter<IdentitySource>))]
    public enum IdentitySource
    {
        Form,
        File
    }

    public sealed class InetIdentity
    {
        public bool Member { get; init; }

        public string OwnIpv4 { get; init; } = string.Empty;

        public string OwnIpv6 { get; init; } = string.Empty;
    }

    public sealed class NodeIdentity
    {
        public IdentitySource Source { get; init; } = IdentitySource.File;

        public string OwnIpv4 { get; init; } = string.Empty;

        public string OwnIpv6 { get; init; } = string.Empty;

        public uint InternalAsn { get; init; }

        public InetIdentity Inet { get; init; } = new();

        public int NodeId { get; init; }

        public int Region { get; init; }

        public int Country { get; init; }

        public int MinBandwidth { get; init; }

        public string RouteOriginLargeCommunity { get; init; } = "(4242423377, 1, NODE_ID)";

        public string RouteRegionLargeCommunity { get; init; } = "(4242423377, 644, 145)";

        public string NodeOwnIpLargeCommunity { get; init; } = "(4242423377, 2, 1)";

        public Dictionary<string, string> ExtraDefines { get; init; } = [];

        public string RouterId { get; init; } = "OWNIP";
    }

    public sealed class NodeConnectionSettings
    {
        public string BaseUrl { get; init; } = string.Empty;

        public bool UseSshTunnel { get; init; }

        public string SshHost { get; init; } = string.Empty;

        public string SshUser { get; init; } = string.Empty;

        public int SshPort { get; init; } = 22;

        public int RemotePort { get; init; } = 8787;

        public AuthenticationMethod AuthenticationMethod { get; init; } = AuthenticationMethod.OpenPgp;

        public string PinnedPgpFingerprint { get; init; } = string.Empty;

        public string PinnedPgpPublicKeyArmored { get; init; } = string.Empty;

        public string ClientPgpSecretKeyPath { get; init; } = string.Empty;

        public string ClientSshPrincipal { get; init; } = string.Empty;

        public string ClientSshPrivateKeyPath { get; init; } = string.Empty;
    }

    public sealed class NodeConfiguration
    {
        public int SchemaVersion { get; init; } = 2;

        public required string Name { get; init; }

        public NodeIdentity Identity { get; init; } = new();

        public NodeConnectionSettings? Connection { get; init; }

        public Dictionary<string, string> Variables { get; init; } = [];

        public List<InterfaceDesired> Interfaces { get; init; } = [];

        public List<TunnelDesired> Tunnels { get; init; } = [];
    }

    public sealed class ManifestOptions
    {
        public bool Force { get; init; }

        public bool AllowDangerous { get; init; }

        public int? CommitConfirmSeconds { get; init; }
    }

    public sealed class ApplyManifest
    {
        public int SchemaVersion { get; init; } = 1;

        public required string NodeName { get; init; }

        public long BaseGeneration { get; init; }

        public required string RequestId { get; init; }

        public BirdDesiredState Bird { get; init; } = new();

        public DesiredResources Resources { get; init; } = new();

        public Dictionary<string, byte[]> Blobs { get; init; } = [];

        public Dictionary<string, string> SecretValues { get; init; } = [];

        public ManifestOptions Options { get; init; } = new();
    }
}
