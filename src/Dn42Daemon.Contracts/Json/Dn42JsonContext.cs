using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Json
{

    /// <summary>
    /// Source-generated JSON serialization context for all daemon contract types.
    /// </summary>
    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false)]
    [JsonSerializable(typeof(BirdBlockDefinition))]
    [JsonSerializable(typeof(BirdBlockSet))]
    [JsonSerializable(typeof(ProjectDefinition))]
    [JsonSerializable(typeof(BirdBlockDescriptor))]
    [JsonSerializable(typeof(BirdAssetDefinition))]
    [JsonSerializable(typeof(BirdAssetDescriptor))]
    [JsonSerializable(typeof(BirdProjectDocument))]
    [JsonSerializable(typeof(BirdDesiredState))]
    [JsonSerializable(typeof(InterfaceAddress))]
    [JsonSerializable(typeof(InterfaceDesired))]
    [JsonSerializable(typeof(WireGuardPeer))]
    [JsonSerializable(typeof(WireGuardSettings))]
    [JsonSerializable(typeof(GreSettings))]
    [JsonSerializable(typeof(IpIpSettings))]
    [JsonSerializable(typeof(TunnelDesired))]
    [JsonSerializable(typeof(SecretDescriptor))]
    [JsonSerializable(typeof(DesiredResources))]
    [JsonSerializable(typeof(InetIdentity))]
    [JsonSerializable(typeof(NodeIdentity))]
    [JsonSerializable(typeof(NodeConnectionSettings))]
    [JsonSerializable(typeof(NodeConfiguration))]
    [JsonSerializable(typeof(ManifestOptions))]
    [JsonSerializable(typeof(ApplyManifest))]
    [JsonSerializable(typeof(DaemonConfiguration))]
    [JsonSerializable(typeof(StateSnapshot))]
    [JsonSerializable(typeof(GenerationRecord))]
    [JsonSerializable(typeof(AuditEntry))]
    [JsonSerializable(typeof(AuditRequest))]
    [JsonSerializable(typeof(AuditResponse))]
    [JsonSerializable(typeof(AuditAnchorOptions))]
    [JsonSerializable(typeof(AuditAnchorPayload))]
    [JsonSerializable(typeof(AuditAnchorDocument))]
    [JsonSerializable(typeof(PendingConfirmation))]
    [JsonSerializable(typeof(LastApplySummary))]
    [JsonSerializable(typeof(DriftItem))]
    [JsonSerializable(typeof(PlanOperation))]
    [JsonSerializable(typeof(PlanResult))]
    [JsonSerializable(typeof(ApplyResult))]
    [JsonSerializable(typeof(OperationSnapshot))]
    [JsonSerializable(typeof(HistoryEntry))]
    [JsonSerializable(typeof(AckResponse))]
    [JsonSerializable(typeof(EmptyRequest))]
    [JsonSerializable(typeof(HealthResponse))]
    [JsonSerializable(typeof(IdentityResponse))]
    [JsonSerializable(typeof(StateRequest))]
    [JsonSerializable(typeof(StateResponse))]
    [JsonSerializable(typeof(FilesRequest))]
    [JsonSerializable(typeof(FilesResponse))]
    [JsonSerializable(typeof(PlanRequest))]
    [JsonSerializable(typeof(PlanResponse))]
    [JsonSerializable(typeof(ValidateRequest))]
    [JsonSerializable(typeof(ValidationMessage))]
    [JsonSerializable(typeof(ValidateResponse))]
    [JsonSerializable(typeof(ApplyRequest))]
    [JsonSerializable(typeof(ApplyResponse))]
    [JsonSerializable(typeof(OperationRequest))]
    [JsonSerializable(typeof(OperationResponse))]
    [JsonSerializable(typeof(ConfirmRequest))]
    [JsonSerializable(typeof(RollbackRequest))]
    [JsonSerializable(typeof(RollbackResponse))]
    [JsonSerializable(typeof(HistoryRequest))]
    [JsonSerializable(typeof(HistoryResponse))]
    [JsonSerializable(typeof(BirdStatusRequest))]
    [JsonSerializable(typeof(BirdStatusSnapshot))]
    [JsonSerializable(typeof(BirdStatusResponse))]
    [JsonSerializable(typeof(BirdProtocolRow))]
    [JsonSerializable(typeof(BirdProtocolsRequest))]
    [JsonSerializable(typeof(BirdProtocolsResponse))]
    [JsonSerializable(typeof(BirdRoutesRequest))]
    [JsonSerializable(typeof(BirdRouteRow))]
    [JsonSerializable(typeof(BirdRoutesResponse))]
    [JsonSerializable(typeof(BirdRawRequest))]
    [JsonSerializable(typeof(BirdRawResponse))]
    [JsonSerializable(typeof(GeneratedBirdConfResponse))]
    [JsonSerializable(typeof(NetworkInterfaceState))]
    [JsonSerializable(typeof(WireGuardPeerState))]
    [JsonSerializable(typeof(TunnelLiveState))]
    [JsonSerializable(typeof(NetworkStateResponse))]
    [JsonSerializable(typeof(ErrorResponse))]
    [JsonSerializable(typeof(SessionRequest))]
    [JsonSerializable(typeof(SessionKeyPayload))]
    [JsonSerializable(typeof(SessionResponse))]
    [JsonSerializable(typeof(EncryptedEnvelope))]
    [JsonSerializable(typeof(TrustEntry))]
    [JsonSerializable(typeof(TrustStoreDocument))]
    [JsonSerializable(typeof(ReconcileResponse))]
    [JsonSerializable(typeof(GenerationSummary))]
    [JsonSerializable(typeof(GenerationsRequest))]
    [JsonSerializable(typeof(GenerationsResponse))]
    [JsonSerializable(typeof(GenerationRequest))]
    [JsonSerializable(typeof(DiagnosticCheck))]
    [JsonSerializable(typeof(DiagnosticsResponse))]
    [JsonSerializable(typeof(DaemonConfigView))]
    [JsonSerializable(typeof(DaemonConfigRequest))]
    [JsonSerializable(typeof(TrustListResponse))]
    [JsonSerializable(typeof(TrustAddRequest))]
    [JsonSerializable(typeof(TrustRemoveRequest))]
    [JsonSerializable(typeof(TrustMutationResponse))]
    [JsonSerializable(typeof(List<GenerationSummary>))]
    [JsonSerializable(typeof(List<DiagnosticCheck>))]
    [JsonSerializable(typeof(List<BirdBlockDescriptor>))]
    [JsonSerializable(typeof(List<BirdAssetDescriptor>))]
    [JsonSerializable(typeof(List<PlanOperation>))]
    [JsonSerializable(typeof(List<HistoryEntry>))]
    [JsonSerializable(typeof(List<ValidationMessage>))]
    [JsonSerializable(typeof(List<BirdProtocolRow>))]
    [JsonSerializable(typeof(List<BirdRouteRow>))]
    [JsonSerializable(typeof(List<NetworkInterfaceState>))]
    [JsonSerializable(typeof(List<TunnelLiveState>))]
    [JsonSerializable(typeof(List<TrustEntry>))]
    [JsonSerializable(typeof(List<string>))]
    [JsonSerializable(typeof(Dictionary<string, byte[]>))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    public partial class Dn42JsonContext : JsonSerializerContext
    {
    }

    /// <summary>
    /// Provides shared JSON serializer options configured for the daemon protocol.
    /// </summary>
    public static class Dn42Json
    {
        /// <summary>
        /// Gets the default compact JSON serializer options backed by the generated context.
        /// </summary>
        public static JsonSerializerOptions Options { get; } = CreateOptions();

        /// <summary>
        /// Gets the indented JSON serializer options backed by the generated context.
        /// </summary>
        public static JsonSerializerOptions IndentedOptions { get; } = CreateIndentedOptions();

        /// <summary>
        /// Creates indented JSON serializer options derived from the default options.
        /// </summary>
        /// <returns>The indented serializer options.</returns>
        private static JsonSerializerOptions CreateIndentedOptions()
        {
            var options = new JsonSerializerOptions(Options)
            {
                WriteIndented = true
            };

            return options;
        }

        /// <summary>
        /// Creates the default JSON serializer options using the source-generated type info resolver.
        /// </summary>
        /// <returns>The default serializer options.</returns>
        private static JsonSerializerOptions CreateOptions()
        {
            var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                TypeInfoResolver = Dn42JsonContext.Default,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                WriteIndented = false
            };

            return options;
        }
    }
}
