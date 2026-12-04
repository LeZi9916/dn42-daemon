using Dn42Daemon.Contracts.Protocol;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Models;


/// <summary>
/// Kinds of read-only BIRD commands exposed by the API.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<BirdCommandKind>))]
public enum BirdCommandKind
{
    /// <summary>Reads BIRD status.</summary>
    Status,
    /// <summary>Lists protocols in brief form.</summary>
    Protocols,
    /// <summary>Lists protocols with details.</summary>
    ProtocolsAll,
    /// <summary>Shows detailed information for one protocol.</summary>
    ProtocolDetail,
    /// <summary>Lists routes.</summary>
    Routes,
    /// <summary>Shows routes for one prefix.</summary>
    RouteFor,
    /// <summary>Lists interfaces known to BIRD.</summary>
    Interfaces,
    /// <summary>Reads BIRD memory statistics.</summary>
    Memory
}

/// <summary>
/// Severity levels for manifest validation messages.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ValidationSeverity>))]
public enum ValidationSeverity
{
    /// <summary>A non-blocking validation concern.</summary>
    Warning,
    /// <summary>A blocking validation error.</summary>
    Error
}

/// <summary>
/// Response describing daemon health.
/// </summary>
public sealed class HealthResponse
{
    /// <summary>
    /// Gets or initializes the health status text.
    /// </summary>
    public string Status { get; init; } = "ok";

    /// <summary>
    /// Gets or initializes the version string.
    /// </summary>
    public required string Version { get; init; }
}

/// <summary>
/// Describes the node and the caller authorized on the SSH channel.
/// </summary>
public sealed class DaemonInfoResponse
{
    /// <summary>Gets or initializes the configured node name.</summary>
    public required string NodeName { get; init; }

    /// <summary>Gets or initializes the daemon software version.</summary>
    public required string DaemonVersion { get; init; }

    /// <summary>Gets or initializes the management protocol version.</summary>
    public required int ProtocolVersion { get; init; }

    /// <summary>Gets or initializes the authenticated actor recorded in audit entries.</summary>
    public required string Actor { get; init; }

    /// <summary>Gets or initializes the role of the authenticated actor.</summary>
    public required TrustRole Role { get; init; }
}

/// <summary>
/// Request for the current node state snapshot.
/// </summary>
public sealed class StateRequest
{
}

/// <summary>
/// Response containing the current node state and generated BIRD configuration.
/// </summary>
public sealed class StateResponse
{
    /// <summary>
    /// Gets or initializes the current state.
    /// </summary>
    public required StateSnapshot State { get; init; }

    /// <summary>
    /// Gets or initializes the generated BIRD configuration text.
    /// </summary>
    public string GeneratedBirdConf { get; init; } = string.Empty;
}

/// <summary>
/// Request for blob contents identified by hash.
/// </summary>
public sealed class FilesRequest
{
    /// <summary>
    /// Gets or initializes the hashes of the blobs to fetch.
    /// </summary>
    public List<string> Hashes { get; init; } = [];
}

/// <summary>
/// Response containing requested blob contents.
/// </summary>
public sealed class FilesResponse
{
    /// <summary>
    /// Gets or initializes a mapping from blob hash to contents.
    /// </summary>
    public Dictionary<string, byte[]> Blobs { get; init; } = [];
}

/// <summary>
/// Request to compute a deployment plan for a manifest.
/// </summary>
public sealed class PlanRequest
{
    /// <summary>
    /// Gets or initializes the apply manifest.
    /// </summary>
    public required ApplyManifest Manifest { get; init; }
}

/// <summary>
/// Response containing a computed deployment plan.
/// </summary>
public sealed class PlanResponse
{
    /// <summary>
    /// Gets or initializes the deployment plan.
    /// </summary>
    public required PlanResult Plan { get; init; }
}

/// <summary>
/// Request to validate a manifest without applying it.
/// </summary>
public sealed class ValidateRequest
{
    /// <summary>
    /// Gets or initializes the apply manifest.
    /// </summary>
    public required ApplyManifest Manifest { get; init; }
}

/// <summary>
/// One message produced while validating a manifest.
/// </summary>
public sealed class ValidationMessage
{
    /// <summary>
    /// Gets or initializes the severity of the message.
    /// </summary>
    public required string Severity { get; init; }

    /// <summary>
    /// Gets or initializes the message text.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Gets or initializes the target of the message. For a diagnostic mapped to a BIRD block,
    /// this is <c>block-id:line</c> with a one-based line in the rendered block. An optional
    /// <c>:column</c> overrides the diagnostic's UTF-8 byte column if include expansion shifted it.
    /// </summary>
    public string? Target { get; init; }
}

/// <summary>
/// Response containing the result of manifest validation.
/// </summary>
public sealed class ValidateResponse
{
    /// <summary>
    /// Gets or initializes whether the input is valid.
    /// </summary>
    public bool Valid { get; init; }

    /// <summary>
    /// Gets or initializes the validation messages.
    /// </summary>
    public List<ValidationMessage> Messages { get; init; } = [];

    /// <summary>
    /// Gets or initializes the hash of the BIRD configuration that would be generated.
    /// </summary>
    public string GeneratedBirdConfHash { get; init; } = string.Empty;
}

/// <summary>
/// Request to apply a manifest to a node.
/// </summary>
public sealed class ApplyRequest
{
    /// <summary>Gets or initializes the stable identifier used to deduplicate this apply attempt.</summary>
    public string OperationId { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the apply manifest.
    /// </summary>
    public required ApplyManifest Manifest { get; init; }
}

/// <summary>
/// Response containing the started apply operation.
/// </summary>
public sealed class ApplyResponse
{
    /// <summary>
    /// Gets or initializes the operation snapshot.
    /// </summary>
    public required OperationSnapshot Operation { get; init; }
}

/// <summary>
/// Request for the current state of an operation.
/// </summary>
public sealed class OperationRequest
{
    /// <summary>
    /// Gets or initializes the identifier of the operation.
    /// </summary>
    public required string OperationId { get; init; }
}

/// <summary>
/// Response containing the current state of an operation.
/// </summary>
public sealed class OperationResponse
{
    /// <summary>
    /// Gets or initializes the operation snapshot.
    /// </summary>
    public required OperationSnapshot Operation { get; init; }
}

/// <summary>
/// Request to confirm a pending commit-confirm operation.
/// </summary>
public sealed class ConfirmRequest
{
    /// <summary>
    /// Gets or initializes the identifier of the operation.
    /// </summary>
    public required string OperationId { get; init; }
}

/// <summary>
/// Request to roll back an operation or generation.
/// </summary>
public sealed class RollbackRequest
{
    /// <summary>
    /// Gets or initializes the identifier of the operation.
    /// </summary>
    public string? OperationId { get; init; }

    /// <summary>
    /// Gets or initializes the generation number to roll back to, when applicable.
    /// </summary>
    public long? Generation { get; init; }
}

/// <summary>
/// Response containing the rollback operation.
/// </summary>
public sealed class RollbackResponse
{
    /// <summary>
    /// Gets or initializes the operation snapshot.
    /// </summary>
    public required OperationSnapshot Operation { get; init; }
}

/// <summary>
/// Request for a page of operation history entries.
/// </summary>
public sealed class HistoryRequest
{
    /// <summary>Gets or initializes the number of newer entries to skip.</summary>
    public int Offset { get; init; }

    /// <summary>
    /// Gets or initializes the maximum number of items to return.
    /// </summary>
    public int Limit { get; init; } = 20;
}

/// <summary>
/// Response containing a page of operation history entries.
/// </summary>
public sealed class HistoryResponse
{
    /// <summary>Gets or initializes the offset for the next page, when one is available.</summary>
    public int? NextOffset { get; init; }

    /// <summary>
    /// Gets or initializes the operation history entries.
    /// </summary>
    public List<HistoryEntry> Entries { get; init; } = [];
}

/// <summary>
/// Request for BIRD status information.
/// </summary>
public sealed class BirdStatusRequest
{
}

/// <summary>
/// Snapshot of the BIRD status reported by the daemon.
/// </summary>
public sealed class BirdStatusSnapshot
{
    /// <summary>
    /// Gets or initializes the BIRD version.
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// Gets or initializes the BIRD router ID.
    /// </summary>
    public required string RouterId { get; init; }

    /// <summary>
    /// Gets or initializes the server time reported by BIRD.
    /// </summary>
    public string ServerTime { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the time of the last BIRD reconfiguration.
    /// </summary>
    public string LastReconfiguration { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the BIRD uptime.
    /// </summary>
    public string Uptime { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the raw status output.
    /// </summary>
    public string Raw { get; init; } = string.Empty;
}

/// <summary>
/// Response containing a BIRD status snapshot.
/// </summary>
public sealed class BirdStatusResponse
{
    /// <summary>
    /// Gets or initializes the BIRD status snapshot.
    /// </summary>
    public required BirdStatusSnapshot Status { get; init; }

    /// <summary>Gets the UTC completion time of the sample, when requested and available.</summary>
    public DateTimeOffset? SampledAt { get; init; }

    /// <summary>Gets whether a more recent refresh failed, when snapshot metadata was requested.</summary>
    public bool? Stale { get; init; }
}

/// <summary>
/// One row in the output of a BIRD protocols query.
/// </summary>
public sealed class BirdProtocolRow
{
    /// <summary>
    /// Gets or initializes the protocol name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets or initializes the protocol implementation.
    /// </summary>
    public string Proto { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the routing table associated with the protocol.
    /// </summary>
    public string Table { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the protocol state.
    /// </summary>
    public string State { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the time since the current state began.
    /// </summary>
    public string Since { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes additional protocol information.
    /// </summary>
    public string Info { get; init; } = string.Empty;

    /// <summary>Gets the BGP neighbor address, including its interface scope if present.</summary>
    public string? NeighborAddress { get; init; }

    /// <summary>Gets the BGP neighbor autonomous system number when reported by BIRD.</summary>
    public uint? NeighborAsn { get; init; }

    /// <summary>Gets the BGP session state when reported by BIRD.</summary>
    public string? BgpState { get; init; }
}

/// <summary>
/// Request for BIRD protocol information.
/// </summary>
public sealed class BirdProtocolsRequest
{
    /// <summary>
    /// Gets or initializes whether all protocol details are included.
    /// </summary>
    public bool IncludeAll { get; init; }

    /// <summary>
    /// Gets or initializes the name of a single protocol to query, if any.
    /// </summary>
    public string? ProtocolName { get; init; }
}

/// <summary>
/// Response containing BIRD protocol information.
/// </summary>
public sealed class BirdProtocolsResponse
{
    /// <summary>
    /// Gets or initializes the BIRD protocol rows.
    /// </summary>
    public List<BirdProtocolRow> Protocols { get; init; } = [];

    /// <summary>
    /// Gets or initializes the raw command output.
    /// </summary>
    public string Raw { get; init; } = string.Empty;

    /// <summary>Gets the UTC completion time of the sample, when requested and available.</summary>
    public DateTimeOffset? SampledAt { get; init; }

    /// <summary>Gets whether a more recent refresh failed, when snapshot metadata was requested.</summary>
    public bool? Stale { get; init; }
}

/// <summary>
/// Request for routes from a BIRD routing table.
/// </summary>
public sealed class BirdRoutesRequest
{
    /// <summary>
    /// Gets or initializes the routing table to query.
    /// </summary>
    public string Table { get; init; } = "master4";

    /// <summary>
    /// Gets or initializes an optional prefix to filter by.
    /// </summary>
    public string? Prefix { get; init; }

    /// <summary>
    /// Gets or initializes the maximum number of routes to return.
    /// </summary>
    public int Limit { get; init; } = 200;
}

/// <summary>
/// One route in the output of a BIRD routes query.
/// </summary>
public sealed class BirdRouteRow
{
    /// <summary>
    /// Gets or initializes the route prefix.
    /// </summary>
    public required string Prefix { get; init; }

    /// <summary>
    /// Gets or initializes the route type.
    /// </summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the time since the current state began.
    /// </summary>
    public string Since { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the route metric.
    /// </summary>
    public string Metric { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the route's next hop.
    /// </summary>
    public string NextHop { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the route's AS path.
    /// </summary>
    public string AsPath { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the route's BGP communities.
    /// </summary>
    public string Communities { get; init; } = string.Empty;
}

/// <summary>
/// Response containing BIRD routes.
/// </summary>
public sealed class BirdRoutesResponse
{
    /// <summary>
    /// Gets or initializes the BIRD route rows.
    /// </summary>
    public List<BirdRouteRow> Routes { get; init; } = [];

    /// <summary>
    /// Gets or initializes the raw command output.
    /// </summary>
    public string Raw { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes whether the output was truncated.
    /// </summary>
    public bool Truncated { get; init; }
}

/// <summary>
/// Request to run a read-only BIRD command.
/// </summary>
public sealed class BirdRawRequest
{
    /// <summary>
    /// Gets or initializes the read-only BIRD command to run.
    /// </summary>
    public BirdCommandKind Command { get; init; }

    /// <summary>
    /// Gets or initializes the optional command argument.
    /// </summary>
    public string? Argument { get; init; }
}

/// <summary>
/// Response containing the raw output of a BIRD command.
/// </summary>
public sealed class BirdRawResponse
{
    /// <summary>
    /// Gets or initializes the BIRD command that was run.
    /// </summary>
    public string Command { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the raw command output.
    /// </summary>
    public string Raw { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes whether the output was truncated.
    /// </summary>
    public bool Truncated { get; init; }

    /// <summary>Gets the UTC completion time of the sample, when requested and available.</summary>
    public DateTimeOffset? SampledAt { get; init; }

    /// <summary>Gets whether a more recent refresh failed, when snapshot metadata was requested.</summary>
    public bool? Stale { get; init; }
}

/// <summary>
/// Response containing the currently generated BIRD configuration.
/// </summary>
public sealed class GeneratedBirdConfResponse
{
    /// <summary>
    /// Gets or initializes the generated configuration text or a placeholder for node-local inputs.
    /// </summary>
    public string Content { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the SHA-256 hash of the generated configuration.
    /// </summary>
    public string Sha256 { get; init; } = string.Empty;
}

/// <summary>
/// Observed state of one network interface.
/// </summary>
public sealed class NetworkInterfaceState
{
    /// <summary>
    /// Gets or initializes the interface name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets or initializes the interface kind.
    /// </summary>
    public InterfaceKind Kind { get; init; }

    /// <summary>
    /// Gets or initializes whether the item exists on the node.
    /// </summary>
    public bool Exists { get; init; }

    /// <summary>
    /// Gets or initializes whether the interface is administratively up.
    /// </summary>
    public bool Up { get; init; }

    /// <summary>
    /// Gets or initializes the maximum transmission unit, if set.
    /// </summary>
    public int? Mtu { get; init; }

    /// <summary>Gets the kernel link kind, such as dummy, vlan, or wireguard.</summary>
    public string? LinkKind { get; init; }

    /// <summary>Gets the kernel link-layer type, such as ether or loopback.</summary>
    public string? LinkType { get; init; }

    /// <summary>Gets the operational state reported by the kernel.</summary>
    public string? OperationalState { get; init; }

    /// <summary>
    /// Gets or initializes all addresses assigned to the interface.
    /// </summary>
    public List<string> Addresses { get; init; } = [];

    /// <summary>
    /// Gets or initializes the addresses managed by the daemon.
    /// </summary>
    public List<string> ManagedAddresses { get; init; } = [];
}

/// <summary>
/// Observed state of one WireGuard peer.
/// </summary>
public sealed class WireGuardPeerState
{
    /// <summary>
    /// Gets or initializes the peer's public key.
    /// </summary>
    public required string PublicKey { get; init; }

    /// <summary>
    /// Gets or initializes the peer's endpoint, if known.
    /// </summary>
    public string? Endpoint { get; init; }

    /// <summary>
    /// Gets or initializes the timestamp of the latest handshake.
    /// </summary>
    public string LatestHandshake { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the number of bytes received from the peer.
    /// </summary>
    public long TransferRx { get; init; }

    /// <summary>
    /// Gets or initializes the number of bytes transmitted to the peer.
    /// </summary>
    public long TransferTx { get; init; }

    /// <summary>
    /// Gets or initializes the peer's allowed IP ranges.
    /// </summary>
    public List<string> AllowedIps { get; init; } = [];

    /// <summary>Gets the configured keepalive interval in seconds when reported.</summary>
    public int? PersistentKeepalive { get; init; }

    /// <summary>Gets whether a preshared key is configured, when known.</summary>
    public bool? HasPresharedKey { get; init; }
}

/// <summary>
/// Observed state of one tunnel interface.
/// </summary>
public sealed class TunnelLiveState
{
    /// <summary>
    /// Gets or initializes the tunnel name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets or initializes the tunnel protocol.
    /// </summary>
    public TunnelKind Kind { get; init; }

    /// <summary>
    /// Gets or initializes whether the item exists on the node.
    /// </summary>
    public bool Exists { get; init; }

    /// <summary>
    /// Gets or initializes whether the interface is administratively up.
    /// </summary>
    public bool Up { get; init; }

    /// <summary>
    /// Gets or initializes the maximum transmission unit, if set.
    /// </summary>
    public int? Mtu { get; init; }

    /// <summary>
    /// Gets or initializes the assigned addresses.
    /// </summary>
    public List<string> Addresses { get; init; } = [];

    /// <summary>Gets the local IP tunnel endpoint.</summary>
    public string? LocalEndpoint { get; init; }

    /// <summary>Gets the remote IP tunnel endpoint.</summary>
    public string? RemoteEndpoint { get; init; }

    /// <summary>Gets the IP tunnel time-to-live, or null when inherited or unavailable.</summary>
    public int? Ttl { get; init; }

    /// <summary>Gets the interface carrying the outer tunnel packets, when bound.</summary>
    public string? UnderlayInterface { get; init; }

    /// <summary>Gets the shared GRE key when both directions use the same key.</summary>
    public uint? GreKey { get; init; }

    /// <summary>Gets whether the observed configuration uses options the project cannot express.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasUnsupportedOptions { get; init; }

    /// <summary>Gets the WireGuard interface public key when reported.</summary>
    public string? WireGuardPublicKey { get; init; }

    /// <summary>Gets the WireGuard listen port, or null when the configuration could not be read.</summary>
    public int? WireGuardListenPort { get; init; }

    /// <summary>Gets the active WireGuard outgoing packet firewall mark, if present.</summary>
    public uint? WireGuardFwMark { get; init; }

    /// <summary>
    /// Gets or initializes the observed WireGuard peer states.
    /// </summary>
    public List<WireGuardPeerState> Peers { get; init; } = [];
}

/// <summary>
/// Response containing observed network interface and tunnel state.
/// </summary>
public sealed class NetworkStateResponse
{
    /// <summary>
    /// Gets or initializes the network interfaces.
    /// </summary>
    public List<NetworkInterfaceState> Interfaces { get; init; } = [];

    /// <summary>
    /// Gets or initializes the network tunnels.
    /// </summary>
    public List<TunnelLiveState> Tunnels { get; init; } = [];
}

/// <summary>
/// Standard error payload returned by the API.
/// </summary>
public sealed class ErrorResponse
{
    /// <summary>
    /// Gets or initializes the machine-readable error code.
    /// </summary>
    public required string Code { get; init; }

    /// <summary>
    /// Gets or initializes the human-readable error message.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// Gets or initializes the identifier of the failed request.
    /// </summary>
    public required string RequestId { get; init; }

    /// <summary>
    /// Gets or initializes additional error details.
    /// </summary>
    public List<string> Details { get; init; } = [];
}
