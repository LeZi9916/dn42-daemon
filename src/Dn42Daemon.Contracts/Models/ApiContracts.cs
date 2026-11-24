using Dn42Daemon.Contracts.Protocol;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models
{

    [JsonConverter(typeof(JsonStringEnumConverter<BirdCommandKind>))]
    public enum BirdCommandKind
    {
        Status,
        Protocols,
        ProtocolsAll,
        ProtocolDetail,
        Routes,
        RouteFor,
        Interfaces,
        Memory
    }

    [JsonConverter(typeof(JsonStringEnumConverter<ValidationSeverity>))]
    public enum ValidationSeverity
    {
        Warning,
        Error
    }

    public sealed class HealthResponse
    {
        public string Status { get; init; } = "ok";

        public required string Version { get; init; }
    }

    public sealed class IdentityResponse
    {
        public required string NodeName { get; init; }

        public required string DaemonVersion { get; init; }

        public int ProtocolVersion { get; init; } = ProtocolConstants.Version;

        public required string ApiVersion { get; init; }

        public required string PgpFingerprint { get; init; }

        public required string PgpPublicKeyArmored { get; init; }

        public List<AuthenticationMethod> AuthMethods { get; init; } = [];

        public int BlockSchemaVersion { get; init; } = 1;
    }

    public sealed class StateRequest
    {
    }

    public sealed class StateResponse
    {
        public required StateSnapshot State { get; init; }

        public string GeneratedBirdConf { get; init; } = string.Empty;
    }

    public sealed class FilesRequest
    {
        public List<string> Hashes { get; init; } = [];
    }

    public sealed class FilesResponse
    {
        public Dictionary<string, byte[]> Blobs { get; init; } = [];
    }

    public sealed class PlanRequest
    {
        public required ApplyManifest Manifest { get; init; }
    }

    public sealed class PlanResponse
    {
        public required PlanResult Plan { get; init; }
    }

    public sealed class ValidateRequest
    {
        public required ApplyManifest Manifest { get; init; }
    }

    public sealed class ValidationMessage
    {
        public required string Severity { get; init; }

        public required string Message { get; init; }

        public string? Target { get; init; }
    }

    public sealed class ValidateResponse
    {
        public bool Valid { get; init; }

        public List<ValidationMessage> Messages { get; init; } = [];

        public string GeneratedBirdConfHash { get; init; } = string.Empty;
    }

    public sealed class ApplyRequest
    {
        public required ApplyManifest Manifest { get; init; }
    }

    public sealed class ApplyResponse
    {
        public required OperationSnapshot Operation { get; init; }
    }

    public sealed class OperationRequest
    {
        public required string OperationId { get; init; }
    }

    public sealed class OperationResponse
    {
        public required OperationSnapshot Operation { get; init; }
    }

    public sealed class ConfirmRequest
    {
        public required string OperationId { get; init; }
    }

    public sealed class RollbackRequest
    {
        public string? OperationId { get; init; }

        public long? Generation { get; init; }
    }

    public sealed class RollbackResponse
    {
        public required OperationSnapshot Operation { get; init; }
    }

    public sealed class HistoryRequest
    {
        public int Limit { get; init; } = 20;
    }

    public sealed class HistoryResponse
    {
        public List<HistoryEntry> Entries { get; init; } = [];
    }

    public sealed class BirdStatusRequest
    {
    }

    public sealed class BirdStatusSnapshot
    {
        public required string Version { get; init; }

        public required string RouterId { get; init; }

        public string ServerTime { get; init; } = string.Empty;

        public string LastReconfiguration { get; init; } = string.Empty;

        public string Uptime { get; init; } = string.Empty;

        public string Raw { get; init; } = string.Empty;
    }

    public sealed class BirdStatusResponse
    {
        public required BirdStatusSnapshot Status { get; init; }
    }

    public sealed class BirdProtocolRow
    {
        public required string Name { get; init; }

        public string Proto { get; init; } = string.Empty;

        public string Table { get; init; } = string.Empty;

        public string State { get; init; } = string.Empty;

        public string Since { get; init; } = string.Empty;

        public string Info { get; init; } = string.Empty;
    }

    public sealed class BirdProtocolsRequest
    {
        public bool IncludeAll { get; init; }

        public string? ProtocolName { get; init; }
    }

    public sealed class BirdProtocolsResponse
    {
        public List<BirdProtocolRow> Protocols { get; init; } = [];

        public string Raw { get; init; } = string.Empty;
    }

    public sealed class BirdRoutesRequest
    {
        public string Table { get; init; } = "master4";

        public string? Prefix { get; init; }

        public int Limit { get; init; } = 200;
    }

    public sealed class BirdRouteRow
    {
        public required string Prefix { get; init; }

        public string Type { get; init; } = string.Empty;

        public string Since { get; init; } = string.Empty;

        public string Metric { get; init; } = string.Empty;

        public string NextHop { get; init; } = string.Empty;

        public string AsPath { get; init; } = string.Empty;

        public string Communities { get; init; } = string.Empty;
    }

    public sealed class BirdRoutesResponse
    {
        public List<BirdRouteRow> Routes { get; init; } = [];

        public string Raw { get; init; } = string.Empty;

        public bool Truncated { get; init; }
    }

    public sealed class BirdRawRequest
    {
        public BirdCommandKind Command { get; init; }

        public string? Argument { get; init; }
    }

    public sealed class BirdRawResponse
    {
        public string Command { get; init; } = string.Empty;

        public string Raw { get; init; } = string.Empty;

        public bool Truncated { get; init; }
    }

    public sealed class GeneratedBirdConfResponse
    {
        public string Content { get; init; } = string.Empty;

        public string Sha256 { get; init; } = string.Empty;
    }

    public sealed class NetworkInterfaceState
    {
        public required string Name { get; init; }

        public InterfaceKind Kind { get; init; }

        public bool Exists { get; init; }

        public bool Up { get; init; }

        public int? Mtu { get; init; }

        public List<string> Addresses { get; init; } = [];

        public List<string> ManagedAddresses { get; init; } = [];
    }

    public sealed class WireGuardPeerState
    {
        public required string PublicKey { get; init; }

        public string? Endpoint { get; init; }

        public string LatestHandshake { get; init; } = string.Empty;

        public long TransferRx { get; init; }

        public long TransferTx { get; init; }

        public List<string> AllowedIps { get; init; } = [];
    }

    public sealed class TunnelLiveState
    {
        public required string Name { get; init; }

        public TunnelKind Kind { get; init; }

        public bool Exists { get; init; }

        public bool Up { get; init; }

        public int? Mtu { get; init; }

        public List<string> Addresses { get; init; } = [];

        public List<WireGuardPeerState> Peers { get; init; } = [];
    }

    public sealed class NetworkStateResponse
    {
        public List<NetworkInterfaceState> Interfaces { get; init; } = [];

        public List<TunnelLiveState> Tunnels { get; init; } = [];
    }

    public sealed class ErrorResponse
    {
        public required string Code { get; init; }

        public required string Message { get; init; }

        public required string RequestId { get; init; }

        public List<string> Details { get; init; } = [];
    }
}
