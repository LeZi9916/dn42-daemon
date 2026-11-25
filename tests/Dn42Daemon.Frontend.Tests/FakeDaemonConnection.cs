using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Provides the fake daemon connection implementation used by tests.
    /// </summary>
    internal sealed class FakeDaemonConnection : IConnectionService
    {
        /// <summary>
        /// Stores the _connectedNodeNames value used by tests.
        /// </summary>
        private readonly List<string> _connectedNodeNames = [];
        /// <summary>
        /// Stores the _nodeProfiles value used by tests.
        /// </summary>
        private readonly Dictionary<string, ConnectionProfileModel> _nodeProfiles = new(StringComparer.Ordinal);
        /// <summary>
        /// Stores the _fingerprints value used by tests.
        /// </summary>
        private readonly Dictionary<string, string> _fingerprints = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets or sets the is connected.
        /// </summary>
        public bool IsConnected { get; private set; }

        /// <summary>
        /// Gets or sets the node name.
        /// </summary>
        public string NodeName { get; private set; } = string.Empty;

        /// <summary>
        /// Gets or sets the fingerprint.
        /// </summary>
        public string Fingerprint { get; private set; } = string.Empty;

        /// <summary>
        /// Gets or sets the active profile.
        /// </summary>
        public ConnectionProfileModel? ActiveProfile { get; private set; }

        /// <summary>
        /// Gets the connected node names.
        /// </summary>
        public IReadOnlyList<string> ConnectedNodeNames => [.. _connectedNodeNames];

        /// <summary>
        /// Occurs when connection changed changes.
        /// </summary>
        public event EventHandler? ConnectionChanged;

        /// <summary>
        /// Gets or sets the failure.
        /// </summary>
        public Exception? Failure { get; set; }

        /// <summary>
        /// Gets or sets the state.
        /// </summary>
        public StateSnapshot? State { get; set; }

        /// <summary>
        /// Gets or sets the plan.
        /// </summary>
        public PlanResult Plan { get; set; } = new();

        /// <summary>
        /// Gets or sets the validation.
        /// </summary>
        public ValidateResponse Validation { get; set; } = new() { Valid = true };

        /// <summary>
        /// Gets or sets the apply operation.
        /// </summary>
        public OperationSnapshot ApplyOperation { get; set; } = CreateOperation("apply", OperationState.Succeeded);

        /// <summary>
        /// Gets or sets the confirm operation.
        /// </summary>
        public OperationSnapshot ConfirmOperation { get; set; } = CreateOperation("confirm", OperationState.Succeeded);

        /// <summary>
        /// Gets or sets the rollback operation.
        /// </summary>
        public OperationSnapshot RollbackOperation { get; set; } = CreateOperation("rollback", OperationState.RolledBack);

        /// <summary>
        /// Gets or sets the bird status.
        /// </summary>
        public BirdStatusSnapshot BirdStatus { get; set; } = new()
        {
            Version = "2.16.1",
            RouterId = "172.20.0.1",
            ServerTime = "2026-01-01 00:00:00",
            LastReconfiguration = "2026-01-01 00:00:00",
            Uptime = "01:00:00",
            Raw = "BIRD 2.16.1 ready."
        };

        /// <summary>
        /// Gets the protocols.
        /// </summary>
        public List<BirdProtocolRow> Protocols { get; } = [];

        /// <summary>
        /// Gets the history.
        /// </summary>
        public List<HistoryEntry> History { get; } = [];

        /// <summary>
        /// Gets the validated manifests.
        /// </summary>
        public List<ApplyManifest> ValidatedManifests { get; } = [];

        /// <summary>
        /// Gets the planned manifests.
        /// </summary>
        public List<ApplyManifest> PlannedManifests { get; } = [];

        /// <summary>
        /// Gets the applied manifests.
        /// </summary>
        public List<ApplyManifest> AppliedManifests { get; } = [];

        /// <summary>
        /// Gets or sets the connect count.
        /// </summary>
        public int ConnectCount { get; private set; }

        /// <summary>
        /// Gets or sets the test count.
        /// </summary>
        public int TestCount { get; private set; }

        /// <summary>
        /// Gets or sets the disconnect count.
        /// </summary>
        public int DisconnectCount { get; private set; }

        /// <summary>
        /// Gets or sets the pull count.
        /// </summary>
        public int PullCount { get; private set; }

        /// <summary>
        /// Gets or sets the validate count.
        /// </summary>
        public int ValidateCount { get; private set; }

        /// <summary>
        /// Gets or sets the plan count.
        /// </summary>
        public int PlanCount { get; private set; }

        /// <summary>
        /// Gets or sets the apply count.
        /// </summary>
        public int ApplyCount { get; private set; }

        /// <summary>
        /// Gets or sets the confirm count.
        /// </summary>
        public int ConfirmCount { get; private set; }

        /// <summary>
        /// Gets or sets the rollback count.
        /// </summary>
        public int RollbackCount { get; private set; }

        /// <summary>
        /// Gets or sets the last operation id.
        /// </summary>
        public string? LastOperationId { get; private set; }

        /// <summary>
        /// Performs simulate connected.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <param name="fingerprint">The fingerprint.</param>
        public void SimulateConnected(string nodeName, string fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567")
        {
            var key = nodeName.Trim();
            if (!_connectedNodeNames.Contains(key, StringComparer.Ordinal))
            {
                _connectedNodeNames.Add(key);
            }

            var profile = new ConnectionProfileModel
            {
                NodeName = key,
                PinnedPgpFingerprint = fingerprint
            };
            _nodeProfiles[key] = profile;
            _fingerprints[key] = fingerprint;
            IsConnected = true;
            NodeName = key;
            Fingerprint = fingerprint;
            ActiveProfile = profile;
            ActiveIdentity = CreateIdentity(key, fingerprint);
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Determines is node connected.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
        public bool IsNodeConnected(string nodeName)
        {
            return !string.IsNullOrWhiteSpace(nodeName) &&
                   _connectedNodeNames.Contains(nodeName.Trim(), StringComparer.Ordinal);
        }

        /// <summary>
        /// Performs connect async.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <param name="persistLegacyProfile">The persist legacy profile.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<IdentityResponse> ConnectAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken,
            bool persistLegacyProfile = true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectCount++;
            ThrowIfFailing();
            ArgumentNullException.ThrowIfNull(profile);
            var key = profile.NodeName.Trim();
            if (!_connectedNodeNames.Contains(key, StringComparer.Ordinal))
            {
                _connectedNodeNames.Add(key);
            }

            _nodeProfiles[key] = profile;
            _fingerprints[key] = profile.PinnedPgpFingerprint;
            IsConnected = true;
            NodeName = key;
            Fingerprint = profile.PinnedPgpFingerprint;
            ActiveProfile = profile;
            ActiveIdentity = CreateIdentity(profile.NodeName, profile.PinnedPgpFingerprint);
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(CreateIdentity(profile.NodeName, profile.PinnedPgpFingerprint));
        }

        /// <summary>
        /// Performs test async.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <param name="persistLegacyProfile">The persist legacy profile.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<IdentityResponse> TestAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken,
            bool persistLegacyProfile = true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TestCount++;
            ThrowIfFailing();
            ArgumentNullException.ThrowIfNull(profile);
            return Task.FromResult(CreateIdentity(profile.NodeName, profile.PinnedPgpFingerprint));
        }

        /// <summary>
        /// Performs disconnect async.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task DisconnectAsync()
        {
            DisconnectCount++;
            _connectedNodeNames.Clear();
            _nodeProfiles.Clear();
            _fingerprints.Clear();
            IsConnected = false;
            NodeName = string.Empty;
            Fingerprint = string.Empty;
            ActiveProfile = null;
            ActiveIdentity = null;
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Performs disconnect async.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task DisconnectAsync(string nodeName)
        {
            DisconnectCount++;
            var key = nodeName?.Trim() ?? string.Empty;
            if (key.Length == 0 || !_connectedNodeNames.Remove(key))
            {
                return Task.CompletedTask;
            }

            _nodeProfiles.Remove(key);
            _fingerprints.Remove(key);
            if (string.Equals(NodeName, key, StringComparison.Ordinal))
            {
                RebindActiveNode();
            }
            else if (_connectedNodeNames.Count == 0)
            {
                IsConnected = false;
                ActiveProfile = null;
            }

            ConnectionChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Sets active node.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <exception cref="ArgumentException">Thrown when the requested operation cannot be completed.</exception>
        public void SetActiveNode(string? nodeName)
        {
            if (string.IsNullOrWhiteSpace(nodeName))
            {
                NodeName = string.Empty;
                Fingerprint = string.Empty;
                ActiveProfile = null;
                ActiveIdentity = null;
                IsConnected = _connectedNodeNames.Count > 0;
                ConnectionChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            var key = nodeName.Trim();
            if (!_connectedNodeNames.Contains(key, StringComparer.Ordinal))
            {
                throw new ArgumentException($"The node '{key}' is not connected.", nameof(nodeName));
            }

            NodeName = key;
            Fingerprint = _fingerprints.GetValueOrDefault(key, string.Empty);
            ActiveProfile = _nodeProfiles.GetValueOrDefault(key);
            ActiveIdentity = CreateIdentity(key, Fingerprint);
            IsConnected = true;
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Gets state async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<StateSnapshot> GetStateAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PullCount++;
            ThrowIfFailing();
            return Task.FromResult(State ?? throw new InvalidOperationException("Fake state is not configured."));
        }

        /// <summary>
        /// Performs plan async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<PlanResult> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PlanCount++;
            ThrowIfFailing();
            PlannedManifests.Add(manifest);
            return Task.FromResult(Plan);
        }

        /// <summary>
        /// Performs validate async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateCount++;
            ThrowIfFailing();
            ValidatedManifests.Add(manifest);
            return Task.FromResult(Validation);
        }

        /// <summary>
        /// Performs apply async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<OperationSnapshot> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ApplyCount++;
            ThrowIfFailing();
            AppliedManifests.Add(manifest);
            return Task.FromResult(ApplyOperation);
        }

        /// <summary>
        /// Performs confirm async.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConfirmCount++;
            ThrowIfFailing();
            LastOperationId = operationId;
            return Task.FromResult(ConfirmOperation);
        }

        /// <summary>
        /// Performs rollback async.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RollbackCount++;
            ThrowIfFailing();
            LastOperationId = operationId;
            return Task.FromResult(RollbackOperation);
        }

        /// <summary>
        /// Gets bird status async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<BirdStatusSnapshot> GetBirdStatusAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult(BirdStatus);
        }

        /// <summary>
        /// Gets bird protocols async.
        /// </summary>
        /// <param name="includeAll">The include all.</param>
        /// <param name="protocolName">The protocol name.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<IReadOnlyList<BirdProtocolRow>> GetBirdProtocolsAsync(
            bool includeAll,
            string? protocolName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult<IReadOnlyList<BirdProtocolRow>>([.. Protocols]);
        }

        /// <summary>
        /// Gets history async.
        /// </summary>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult<IReadOnlyList<HistoryEntry>>([.. History.Take(limit)]);
        }

        /// <summary>
        /// Gets or sets the active identity.
        /// </summary>
        public IdentityResponse? ActiveIdentity { get; private set; }

        /// <summary>
        /// Gets or sets the network state.
        /// </summary>
        public NetworkStateResponse NetworkState { get; set; } = new();

        /// <summary>
        /// Gets or sets the routes.
        /// </summary>
        public BirdRoutesResponse Routes { get; set; } = new();

        /// <summary>
        /// Gets or sets the raw.
        /// </summary>
        public BirdRawResponse Raw { get; set; } = new() { Command = "Status", Raw = string.Empty };

        /// <summary>
        /// Gets or sets the bird config.
        /// </summary>
        public GeneratedBirdConfResponse BirdConfig { get; set; } = new();

        /// <summary>
        /// Gets or sets the audit.
        /// </summary>
        public AuditResponse Audit { get; set; } = new();

        /// <summary>
        /// Gets the generations.
        /// </summary>
        public List<GenerationSummary> Generations { get; } = [];

        /// <summary>
        /// Gets the files.
        /// </summary>
        public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets the unsupported endpoints.
        /// </summary>
        public HashSet<string> UnsupportedEndpoints { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets or sets the reconcile response.
        /// </summary>
        public ReconcileResponse ReconcileResponse { get; set; } = new();

        /// <summary>
        /// Gets or sets the generation rollback operation.
        /// </summary>
        public OperationSnapshot GenerationRollbackOperation { get; set; } =
            CreateOperation("generation-rollback", OperationState.Succeeded);

        /// <summary>
        /// Gets or sets the diagnostics.
        /// </summary>
        public DiagnosticsResponse Diagnostics { get; set; } = new() { DaemonVersion = "0.2.0-test" };

        /// <summary>
        /// Gets or sets the daemon config.
        /// </summary>
        public DaemonConfigView DaemonConfig { get; set; } = new() { NodeName = "cn1" };

        /// <summary>
        /// Gets the trust entries.
        /// </summary>
        public List<TrustEntry> TrustEntries { get; } = [];

        /// <summary>
        /// Gets or sets the trust mutation.
        /// </summary>
        public TrustMutationResponse TrustMutation { get; set; } = new() { Success = true };

        /// <summary>
        /// Gets the operations.
        /// </summary>
        public Dictionary<string, OperationSnapshot> Operations { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets or sets the network state count.
        /// </summary>
        public int NetworkStateCount { get; private set; }

        /// <summary>
        /// Gets or sets the routes count.
        /// </summary>
        public int RoutesCount { get; private set; }

        /// <summary>
        /// Gets or sets the raw count.
        /// </summary>
        public int RawCount { get; private set; }

        /// <summary>
        /// Gets or sets the bird config count.
        /// </summary>
        public int BirdConfigCount { get; private set; }

        /// <summary>
        /// Gets or sets the audit count.
        /// </summary>
        public int AuditCount { get; private set; }

        /// <summary>
        /// Gets or sets the reconcile count.
        /// </summary>
        public int ReconcileCount { get; private set; }

        /// <summary>
        /// Gets or sets the generation rollback count.
        /// </summary>
        public int GenerationRollbackCount { get; private set; }

        /// <summary>
        /// Gets or sets the diagnostics count.
        /// </summary>
        public int DiagnosticsCount { get; private set; }

        /// <summary>
        /// Gets or sets the trust mutation count.
        /// </summary>
        public int TrustMutationCount { get; private set; }

        /// <summary>
        /// Gets health async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult(new HealthResponse { Version = "0.2.0-test" });
        }

        /// <summary>
        /// Gets network state async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            NetworkStateCount++;
            ThrowIfFailing();
            return Task.FromResult(NetworkState);
        }

        /// <summary>
        /// Gets bird routes async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<BirdRoutesResponse> GetBirdRoutesAsync(
            BirdRoutesRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RoutesCount++;
            ThrowIfFailing();
            return Task.FromResult(Routes);
        }

        /// <summary>
        /// Gets bird raw async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<BirdRawResponse> GetBirdRawAsync(BirdRawRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RawCount++;
            ThrowIfFailing();
            return Task.FromResult(Raw);
        }

        /// <summary>
        /// Gets bird config async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            BirdConfigCount++;
            ThrowIfFailing();
            return Task.FromResult(BirdConfig);
        }

        /// <summary>
        /// Gets audit async.
        /// </summary>
        /// <param name="month">The month.</param>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<AuditResponse> GetAuditAsync(string? month, int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AuditCount++;
            ThrowIfFailing();
            return Task.FromResult(Audit);
        }

        /// <summary>
        /// Gets operation async.
        /// </summary>
        /// <param name="operationId">The operation id.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<OperationSnapshot> GetOperationAsync(string operationId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult(
                Operations.TryGetValue(operationId, out var operation)
                    ? operation
                    : throw new InvalidOperationException($"Operation '{operationId}' is not configured."));
        }

        /// <summary>
        /// Gets generations async.
        /// </summary>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<IReadOnlyList<GenerationSummary>> GetGenerationsAsync(
            int limit,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult<IReadOnlyList<GenerationSummary>>([.. Generations.Take(limit)]);
        }

        /// <summary>
        /// Gets the generation records.
        /// </summary>
        public Dictionary<long, GenerationRecord> GenerationRecords { get; } = [];

        /// <summary>
        /// Gets generation async.
        /// </summary>
        /// <param name="generation">The generation.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult(
                GenerationRecords.TryGetValue(generation, out var record)
                    ? record
                    : throw new DaemonClientException("generation_not_found", $"Generation {generation} was not found."));
        }

        /// <summary>
        /// Gets files async.
        /// </summary>
        /// <param name="hashes">The hashes.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<IReadOnlyDictionary<string, byte[]>> GetFilesAsync(
            IReadOnlyList<string> hashes,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var hash in hashes)
            {
                if (Files.TryGetValue(hash, out var content))
                {
                    result[hash] = content;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<string, byte[]>>(result);
        }

        /// <summary>
        /// Determines is supported.
        /// </summary>
        /// <param name="endpointKey">The endpoint key.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
        public bool IsSupported(string endpointKey)
        {
            return string.IsNullOrWhiteSpace(endpointKey) || !UnsupportedEndpoints.Contains(endpointKey);
        }

        /// <summary>
        /// Performs reconcile async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReconcileCount++;
            ThrowIfFailing();
            return Task.FromResult(ReconcileResponse);
        }

        /// <summary>
        /// Performs rollback to generation async.
        /// </summary>
        /// <param name="generation">The generation.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<OperationSnapshot> RollbackToGenerationAsync(long generation, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GenerationRollbackCount++;
            ThrowIfFailing();
            LastOperationId = "generation:" + generation.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Task.FromResult(GenerationRollbackOperation);
        }

        /// <summary>
        /// Gets diagnostics async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DiagnosticsCount++;
            ThrowIfFailing();
            return Task.FromResult(Diagnostics);
        }

        /// <summary>
        /// Gets daemon config async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult(DaemonConfig);
        }

        /// <summary>
        /// Gets trust entries async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<IReadOnlyList<TrustEntry>> GetTrustEntriesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult<IReadOnlyList<TrustEntry>>([.. TrustEntries]);
        }

        /// <summary>
        /// Performs add trust entry async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<TrustMutationResponse> AddTrustEntryAsync(
            TrustAddRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TrustMutationCount++;
            ThrowIfFailing();
            LastTrustRequest = request;
            return Task.FromResult(TrustMutation);
        }

        /// <summary>
        /// Performs remove trust entry async.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="method">The method.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<TrustMutationResponse> RemoveTrustEntryAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TrustMutationCount++;
            ThrowIfFailing();
            LastRemovedTrustIdentity = identity;
            return Task.FromResult(TrustMutation);
        }

        /// <summary>
        /// Gets or sets the last trust request.
        /// </summary>
        public TrustAddRequest? LastTrustRequest { get; private set; }

        /// <summary>
        /// Gets or sets the last removed trust identity.
        /// </summary>
        public string? LastRemovedTrustIdentity { get; private set; }

        /// <summary>
        /// Performs rebind active node.
        /// </summary>
        private void RebindActiveNode()
        {
            if (_connectedNodeNames.Count == 0)
            {
                IsConnected = false;
                NodeName = string.Empty;
                Fingerprint = string.Empty;
                ActiveProfile = null;
                return;
            }

            var key = _connectedNodeNames[0];
            IsConnected = true;
            NodeName = key;
            Fingerprint = _fingerprints.GetValueOrDefault(key, string.Empty);
            ActiveProfile = _nodeProfiles.GetValueOrDefault(key);
        }

        /// <summary>
        /// Creates state.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <param name="generation">The generation.</param>
        /// <returns>The computed result.</returns>
        public static StateSnapshot CreateState(string nodeName, long generation)
        {
            return new StateSnapshot
            {
                NodeName = nodeName,
                CurrentGeneration = generation,
                CurrentGenerationId = "gen-" + generation.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
        }

        /// <summary>
        /// Creates operation.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="state">The state.</param>
        /// <param name="result">The result.</param>
        /// <param name="error">The error.</param>
        /// <returns>The computed result.</returns>
        public static OperationSnapshot CreateOperation(
            string id,
            OperationState state,
            ApplyResult? result = null,
            string? error = null)
        {
            return new OperationSnapshot
            {
                Id = id,
                State = state,
                Progress = 100,
                StartedAt = DateTimeOffset.UtcNow.AddSeconds(-2),
                CompletedAt = DateTimeOffset.UtcNow,
                Error = error,
                Result = result
            };
        }

        /// <summary>
        /// Creates identity.
        /// </summary>
        /// <param name="nodeName">The node name.</param>
        /// <param name="fingerprint">The fingerprint.</param>
        /// <returns>The computed result.</returns>
        private static IdentityResponse CreateIdentity(string nodeName, string fingerprint)
        {
            return new IdentityResponse
            {
                NodeName = nodeName,
                DaemonVersion = "0.1.0-test",
                ApiVersion = "v1",
                PgpFingerprint = fingerprint,
                PgpPublicKeyArmored = "-----BEGIN PGP PUBLIC KEY BLOCK-----\n\nZmFrZQ==\n-----END PGP PUBLIC KEY BLOCK-----"
            };
        }

        /// <summary>
        /// Performs throw if failing.
        /// </summary>
        private void ThrowIfFailing()
        {
            if (Failure is not null)
            {
                throw Failure;
            }
        }
    }
}
