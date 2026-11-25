using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Service that provides connection operations.
    /// </summary>
    public sealed class ConnectionService : IConnectionService, IMultiNodeConnection, IDisposable
    {
        /// <summary>
        /// Backing field that stores the profiles.
        /// </summary>
        private readonly ConnectionProfileStore _profiles;
        /// <summary>
        /// Backing field that stores the clients.
        /// </summary>
        private readonly Dictionary<string, DaemonClient> _clients = new(StringComparer.Ordinal);
        /// <summary>
        /// Backing field that stores the node Profiles.
        /// </summary>
        private readonly Dictionary<string, ConnectionProfileModel> _nodeProfiles = new(StringComparer.Ordinal);
        /// <summary>
        /// Backing field that stores the identities.
        /// </summary>
        private readonly Dictionary<string, IdentityResponse> _identities = new(StringComparer.Ordinal);
        /// <summary>
        /// Backing field that stores the unsupported Endpoints.
        /// </summary>
        private readonly Dictionary<string, HashSet<string>> _unsupportedEndpoints = new(StringComparer.Ordinal);
        /// <summary>
        /// Backing field that stores the client.
        /// </summary>
        private DaemonClient? _client;
        /// <summary>
        /// Backing field that stores the disposed.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the ConnectionService class.
        /// </summary>
        /// <param name="profiles">The profiles.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public ConnectionService(ConnectionProfileStore profiles)
        {
            ArgumentNullException.ThrowIfNull(profiles);
            _profiles = profiles;
        }

        /// <summary>
        /// Gets a value indicating whether connected is active.
        /// </summary>
        public bool IsConnected => _client?.IsConnected == true;

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        public string NodeName => _client?.NodeName ?? string.Empty;

        /// <summary>
        /// Gets or sets the fingerprint.
        /// </summary>
        public string Fingerprint => _client?.NodeFingerprint ?? string.Empty;

        /// <summary>
        /// Gets or sets the active Identity.
        /// </summary>
        public IdentityResponse? ActiveIdentity =>
            _client is null ? null : _identities.GetValueOrDefault(_client.NodeName);

        /// <summary>
        /// Gets or sets the active Profile.
        /// </summary>
        public ConnectionProfileModel? ActiveProfile { get; private set; }

        /// <summary>
        /// Gets or sets the connected Node Names.
        /// </summary>
        public IReadOnlyList<string> ConnectedNodeNames => [.. _clients.Keys];

        /// <summary>
        /// Raised when connection Changed occurs.
        /// </summary>
        public event EventHandler? ConnectionChanged;

        /// <summary>
        /// Determines whether node Connected.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        public bool IsNodeConnected(string nodeName)
        {
            return !string.IsNullOrWhiteSpace(nodeName) && _clients.ContainsKey(nodeName.Trim());
        }

        /// <summary>
        /// Performs connect Async.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <param name="persistLegacyProfile">Whether persist Legacy Profile should be applied.</param>
        /// <returns>The task&lt; Identity Response&gt;.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        public async Task<IdentityResponse> ConnectAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken,
            bool persistLegacyProfile = true)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(identity);

            var nodeName = profile.NodeName?.Trim() ?? string.Empty;
            if (nodeName.Length == 0)
            {
                throw new ArgumentException("Node name must not be blank.", nameof(profile));
            }

            if (_clients.TryGetValue(nodeName, out var existing))
            {
                _clients.Remove(nodeName);
                _nodeProfiles.Remove(nodeName);
                _identities.Remove(nodeName);
                _unsupportedEndpoints.Remove(nodeName);
                if (ReferenceEquals(_client, existing))
                {
                    _client = null;
                    ActiveProfile = null;
                }

                await existing.DisposeAsync().ConfigureAwait(false);
            }

            var client = new DaemonClient();
            try
            {
                var identityResponse = await client.ConnectAsync(ToClientProfile(profile), identity, cancellationToken);
                _clients[nodeName] = client;
                _nodeProfiles[nodeName] = profile;
                _identities[nodeName] = identityResponse;
                _unsupportedEndpoints.Remove(nodeName);
                _client = client;
                ActiveProfile = profile;
                if (persistLegacyProfile)
                {
                    TrySaveProfile(profile);
                }

                RaiseConnectionChanged();
                return identityResponse;
            }
            catch
            {
                await client.DisposeAsync().ConfigureAwait(false);
                if (_clients.Count == 0)
                {
                    _client = null;
                    ActiveProfile = null;
                }
                else if (_client is null)
                {
                    BindActiveNode(_clients.Keys.First());
                }

                throw;
            }
        }

        /// <summary>
        /// Performs test Async.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <param name="identity">The identity.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <param name="persistLegacyProfile">Whether persist Legacy Profile should be applied.</param>
        /// <returns>The task&lt; Identity Response&gt;.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public async Task<IdentityResponse> TestAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken,
            bool persistLegacyProfile = true)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(identity);

            var client = new DaemonClient();
            try
            {
                var identityResponse = await client
                    .ConnectAsync(ToClientProfile(profile), identity, cancellationToken)
                    .ConfigureAwait(false);
                if (persistLegacyProfile)
                {
                    TrySaveProfile(profile);
                }

                return identityResponse;
            }
            finally
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Performs disconnect Async.
        /// </summary>
        /// <returns>The task.</returns>
        public async Task DisconnectAsync()
        {
            var clients = _clients.Values.ToList();
            _clients.Clear();
            _nodeProfiles.Clear();
            _identities.Clear();
            _unsupportedEndpoints.Clear();
            _client = null;
            ActiveProfile = null;
            foreach (var client in clients)
            {
                await LogoutQuietlyAsync(client).ConfigureAwait(false);
                await client.DisposeAsync().ConfigureAwait(false);
            }

            RaiseConnectionChanged();
        }

        /// <summary>
        /// Performs disconnect Async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <returns>The task.</returns>
        public async Task DisconnectAsync(string nodeName)
        {
            if (string.IsNullOrWhiteSpace(nodeName))
            {
                return;
            }

            var key = nodeName.Trim();
            if (!_clients.TryGetValue(key, out var client))
            {
                return;
            }

            _clients.Remove(key);
            _nodeProfiles.Remove(key);
            _identities.Remove(key);
            _unsupportedEndpoints.Remove(key);
            var wasActive = ReferenceEquals(_client, client);
            if (wasActive)
            {
                _client = null;
                ActiveProfile = null;
            }

            await LogoutQuietlyAsync(client).ConfigureAwait(false);
            await client.DisposeAsync().ConfigureAwait(false);

            if (wasActive)
            {
                RebindActiveNode();
            }

            RaiseConnectionChanged();
        }

        /// <summary>
        /// Sets the active Node.
        /// </summary>
        /// <param name="nodeName">The optional node Name.</param>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        public void SetActiveNode(string? nodeName)
        {
            if (string.IsNullOrWhiteSpace(nodeName))
            {
                if (_client is null && ActiveProfile is null)
                {
                    return;
                }

                _client = null;
                ActiveProfile = null;
                RaiseConnectionChanged();
                return;
            }

            var key = nodeName.Trim();
            if (!_clients.TryGetValue(key, out var client))
            {
                throw new ArgumentException($"The node '{key}' is not connected.", nameof(nodeName));
            }

            if (ReferenceEquals(_client, client))
            {
                return;
            }

            _client = client;
            ActiveProfile = _nodeProfiles.GetValueOrDefault(key);
            RaiseConnectionChanged();
        }

        /// <summary>
        /// Gets the state Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; State Snapshot&gt;.</returns>
        public async Task<StateSnapshot> GetStateAsync(CancellationToken cancellationToken)
        {
            var response = await RequireClient().GetStateAsync(cancellationToken).ConfigureAwait(false);
            return response.State;
        }

        /// <summary>
        /// Gets the state Async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; State Snapshot&gt;.</returns>
        public async Task<StateSnapshot> GetStateAsync(string nodeName, CancellationToken cancellationToken)
        {
            var response = await RequireClient(nodeName).GetStateAsync(cancellationToken).ConfigureAwait(false);
            return response.State;
        }

        /// <summary>
        /// Performs plan Async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Plan Result&gt;.</returns>
        public async Task<PlanResult> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            var response = await RequireClient().PlanAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Plan;
        }

        /// <summary>
        /// Performs plan Async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Plan Result&gt;.</returns>
        public async Task<PlanResult> PlanAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            var response = await RequireClient(nodeName).PlanAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Plan;
        }

        /// <summary>
        /// Validates the async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Validate Response&gt;.</returns>
        public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return RequireClient().ValidateAsync(manifest, cancellationToken);
        }

        /// <summary>
        /// Validates the async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Validate Response&gt;.</returns>
        public Task<ValidateResponse> ValidateAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            return RequireClient(nodeName).ValidateAsync(manifest, cancellationToken);
        }

        /// <summary>
        /// Applies the async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        public async Task<OperationSnapshot> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            var response = await RequireClient().ApplyAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        /// <summary>
        /// Applies the async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        public async Task<OperationSnapshot> ApplyAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            var response = await RequireClient(nodeName).ApplyAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        /// <summary>
        /// Performs confirm Async.
        /// </summary>
        /// <param name="operationId">The operation Id.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        public async Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken)
        {
            var response = await RequireClient().ConfirmAsync(operationId, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        /// <summary>
        /// Performs rollback Async.
        /// </summary>
        /// <param name="operationId">The operation Id.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        public async Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken)
        {
            var response = await RequireClient().RollbackAsync(operationId, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        /// <summary>
        /// Gets the bird Status Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Bird Status Snapshot&gt;.</returns>
        public async Task<BirdStatusSnapshot> GetBirdStatusAsync(CancellationToken cancellationToken)
        {
            var response = await RequireClient().GetBirdStatusAsync(cancellationToken).ConfigureAwait(false);
            return response.Status;
        }

        /// <summary>
        /// Gets the bird Protocols Async.
        /// </summary>
        /// <param name="includeAll">Whether include All should be applied.</param>
        /// <param name="protocolName">The optional protocol Name.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; Bird Protocol Row&gt;&gt;.</returns>
        public async Task<IReadOnlyList<BirdProtocolRow>> GetBirdProtocolsAsync(
            bool includeAll,
            string? protocolName,
            CancellationToken cancellationToken)
        {
            var response = await RequireClient()
                .GetBirdProtocolsAsync(includeAll, protocolName, cancellationToken)
                .ConfigureAwait(false);
            return response.Protocols;
        }

        /// <summary>
        /// Gets the history Async.
        /// </summary>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; History Entry&gt;&gt;.</returns>
        public async Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(int limit, CancellationToken cancellationToken)
        {
            var response = await RequireClient().GetHistoryAsync(limit, cancellationToken).ConfigureAwait(false);
            return response.Entries;
        }

        /// <summary>
        /// Gets the health Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Health Response&gt;.</returns>
        public Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken)
        {
            return RequireClient().GetHealthAsync(cancellationToken);
        }

        /// <summary>
        /// Gets the network State Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Network State Response&gt;.</returns>
        public Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.NetworkState,
                client => client.GetNetworkStateAsync(cancellationToken));
        }

        /// <summary>
        /// Gets the bird Routes Async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Bird Routes Response&gt;.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public Task<BirdRoutesResponse> GetBirdRoutesAsync(
            BirdRoutesRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return TrackSupportAsync(
                DaemonEndpoints.BirdRoutes,
                client => client.GetBirdRoutesAsync(request, cancellationToken));
        }

        /// <summary>
        /// Gets the bird Raw Async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Bird Raw Response&gt;.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public Task<BirdRawResponse> GetBirdRawAsync(BirdRawRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return TrackSupportAsync(
                DaemonEndpoints.BirdRaw,
                client => client.GetBirdRawAsync(request, cancellationToken));
        }

        /// <summary>
        /// Gets the bird Config Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Generated Bird Conf Response&gt;.</returns>
        public Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.BirdConfig,
                client => client.GetBirdConfigAsync(cancellationToken));
        }

        /// <summary>
        /// Gets the audit Async.
        /// </summary>
        /// <param name="month">The optional month.</param>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Audit Response&gt;.</returns>
        public Task<AuditResponse> GetAuditAsync(string? month, int limit, CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.Audit,
                client => client.GetAuditAsync(month, limit, cancellationToken));
        }

        /// <summary>
        /// Gets the operation Async.
        /// </summary>
        /// <param name="operationId">The operation Id.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Operation Snapshot&gt;.</returns>
        public async Task<OperationSnapshot> GetOperationAsync(
            string operationId,
            CancellationToken cancellationToken)
        {
            var response = await TrackSupportAsync(
                    DaemonEndpoints.Operations,
                    client => client.GetOperationAsync(operationId, cancellationToken))
                .ConfigureAwait(false);
            return response.Operation;
        }

        /// <summary>
        /// Gets the generations Async.
        /// </summary>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; Generation Summary&gt;&gt;.</returns>
        public async Task<IReadOnlyList<GenerationSummary>> GetGenerationsAsync(
            int limit,
            CancellationToken cancellationToken)
        {
            var response = await TrackSupportAsync(
                    DaemonEndpoints.Generations,
                    client => client.GetGenerationsAsync(limit, cancellationToken))
                .ConfigureAwait(false);
            return response.Generations;
        }

        /// <summary>
        /// Gets the generation Async.
        /// </summary>
        /// <param name="generation">The generation.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Generation Record&gt;.</returns>
        public Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.GenerationContent,
                client => client.GetGenerationAsync(generation, cancellationToken));
        }

        /// <summary>
        /// Gets the files Async.
        /// </summary>
        /// <param name="hashes">The hashes.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only Dictionary&lt;string, byte[]&gt;&gt;.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public async Task<IReadOnlyDictionary<string, byte[]>> GetFilesAsync(
            IReadOnlyList<string> hashes,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(hashes);
            if (hashes.Count == 0)
            {
                return new Dictionary<string, byte[]>(StringComparer.Ordinal);
            }

            var response = await TrackSupportAsync(
                    DaemonEndpoints.Files,
                    client => client.GetFilesAsync(hashes, cancellationToken))
                .ConfigureAwait(false);
            return response.Blobs;
        }

        /// <summary>
        /// Determines whether supported.
        /// </summary>
        /// <param name="endpointKey">The endpoint Key.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        public bool IsSupported(string endpointKey)
        {
            if (string.IsNullOrWhiteSpace(endpointKey))
            {
                return true;
            }

            return _client is null ||
                   !_unsupportedEndpoints.TryGetValue(_client.NodeName, out var unsupported) ||
                   !unsupported.Contains(endpointKey);
        }

        /// <summary>
        /// Performs reconcile Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Reconcile Response&gt;.</returns>
        public async Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken)
        {
            return await TrackSupportAsync(
                    DaemonEndpoints.Reconcile,
                    client => client.ReconcileAsync(cancellationToken))
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Performs rollback To Generation Async.
        /// </summary>
        /// <param name="generation">The generation.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        public async Task<OperationSnapshot> RollbackToGenerationAsync(
            long generation,
            CancellationToken cancellationToken)
        {
            var response = await RequireClient()
                .RollbackToGenerationAsync(generation, cancellationToken)
                .ConfigureAwait(false);
            return response.Operation;
        }

        /// <summary>
        /// Gets the diagnostics Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Diagnostics Response&gt;.</returns>
        public Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.Diagnostics,
                client => client.GetDiagnosticsAsync(cancellationToken));
        }

        /// <summary>
        /// Gets the daemon Config Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Daemon Config View&gt;.</returns>
        public Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.DaemonConfig,
                client => client.GetDaemonConfigAsync(cancellationToken));
        }

        /// <summary>
        /// Gets the trust Entries Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; Trust Entry&gt;&gt;.</returns>
        public async Task<IReadOnlyList<TrustEntry>> GetTrustEntriesAsync(CancellationToken cancellationToken)
        {
            var response = await TrackSupportAsync(
                    DaemonEndpoints.Trust,
                    client => client.GetTrustEntriesAsync(cancellationToken))
                .ConfigureAwait(false);
            return response.Entries;
        }

        /// <summary>
        /// Adds the trust Entry Async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Trust Mutation Response&gt;.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public Task<TrustMutationResponse> AddTrustEntryAsync(
            TrustAddRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return TrackSupportAsync(
                DaemonEndpoints.Trust,
                client => client.AddTrustEntryAsync(request, cancellationToken));
        }

        /// <summary>
        /// Removes the trust Entry Async.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="method">The method.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Trust Mutation Response&gt;.</returns>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        public Task<TrustMutationResponse> RemoveTrustEntryAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(identity);
            var request = new TrustRemoveRequest
            {
                Identity = identity.Trim(),
                Method = method == AuthenticationMethod.Ssh ? "ssh" : "pgp"
            };
            return TrackSupportAsync(
                DaemonEndpoints.Trust,
                client => client.RemoveTrustEntryAsync(request, cancellationToken));
        }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var clients = _clients.Values.ToList();
            _clients.Clear();
            _nodeProfiles.Clear();
            _identities.Clear();
            _unsupportedEndpoints.Clear();
            _client = null;
            ActiveProfile = null;
            foreach (var client in clients)
            {
                client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        /// <summary>
        /// Runs a node-scoped read against the active client and remembers endpoints the daemon
        /// reports as <c>not_implemented</c>, so a page can switch to an "upgrade the daemon" state
        /// instead of retrying on every refresh.
        /// </summary>
        private async Task<T> TrackSupportAsync<T>(
            string endpointKey,
            Func<DaemonClient, Task<T>> call)
        {
            var client = RequireClient();
            var unsupported = GetUnsupportedEndpoints(client.NodeName);
            if (unsupported.Contains(endpointKey))
            {
                throw new DaemonClientException(
                    "not_implemented",
                    $"The daemon does not implement /v1/{endpointKey}.");
            }

            try
            {
                return await call(client).ConfigureAwait(false);
            }
            catch (DaemonClientException exception)
                when (string.Equals(exception.Code, "not_implemented", StringComparison.Ordinal))
            {
                unsupported.Add(endpointKey);
                throw;
            }
        }

        /// <summary>
        /// Gets the unsupported Endpoints.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <returns>The resulting hash Set&lt;string&gt;.</returns>
        private HashSet<string> GetUnsupportedEndpoints(string nodeName)
        {
            if (!_unsupportedEndpoints.TryGetValue(nodeName, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                _unsupportedEndpoints[nodeName] = set;
            }

            return set;
        }

        /// <summary>
        /// Performs logout Quietly Async.
        /// </summary>
        /// <param name="client">The client.</param>
        /// <returns>The task.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        private static async Task LogoutQuietlyAsync(DaemonClient client)
        {
            if (!client.IsConnected)
            {
                return;
            }

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await client.LogoutAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception)
                when (exception is DaemonClientException or HttpRequestException or OperationCanceledException)
            {
                // A failed logout still drops the local session; the daemon expires it on its own.
            }
        }

        /// <summary>
        /// Performs require Client.
        /// </summary>
        /// <returns>The daemon Client.</returns>
        private DaemonClient RequireClient()
        {
            return _client ?? throw new DaemonClientException("not_connected", "The client is not connected.");
        }

        /// <summary>
        /// Performs require Client.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <returns>The daemon Client.</returns>
        private DaemonClient RequireClient(string nodeName)
        {
            var key = nodeName?.Trim() ?? string.Empty;
            return _clients.TryGetValue(key, out var client)
                ? client
                : throw new DaemonClientException("not_connected", $"The node '{key}' is not connected.");
        }

        /// <summary>
        /// Performs rebind Active Node.
        /// </summary>
        private void RebindActiveNode()
        {
            if (_clients.Count == 0)
            {
                _client = null;
                ActiveProfile = null;
                return;
            }

            BindActiveNode(_clients.Keys.First());
        }

        /// <summary>
        /// Performs bind Active Node.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        private void BindActiveNode(string nodeName)
        {
            _client = _clients.GetValueOrDefault(nodeName);
            ActiveProfile = _nodeProfiles.GetValueOrDefault(nodeName);
        }

        /// <summary>
        /// Raises the connection Changed event.
        /// </summary>
        private void RaiseConnectionChanged()
        {
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Attempts to save Profile.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
        private void TrySaveProfile(ConnectionProfileModel profile)
        {
            try
            {
                _profiles.SaveProfile(profile);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        /// <summary>
        /// Performs to Client Profile.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <returns>The client Connection Profile.</returns>
        private static ClientConnectionProfile ToClientProfile(ConnectionProfileModel profile)
        {
            var baseAddress = profile.UseSshTunnel
                ? new Uri("http://127.0.0.1/")
                : ParseBaseAddress(profile.BaseUrl);
            return new ClientConnectionProfile
            {
                NodeName = profile.NodeName.Trim(),
                BaseAddress = baseAddress,
                UseSshTunnel = profile.UseSshTunnel,
                SshHost = NullIfBlank(profile.SshHost),
                SshUser = NullIfBlank(profile.SshUser),
                SshPort = profile.SshPort,
                SshIdentityFile = NullIfBlank(profile.SshPrivateKeyPath),
                RemotePort = profile.RemotePort,
                PinnedPgpFingerprint = profile.PinnedPgpFingerprint.Trim(),
                PinnedPgpPublicKeyArmored = NullIfBlank(profile.PinnedPgpPublicKeyArmored),
                AuthenticationMethod = profile.AuthenticationMethod
            };
        }

        /// <summary>
        /// Performs parse Base Address.
        /// </summary>
        /// <param name="baseUrl">The base Url.</param>
        /// <returns>The uri.</returns>
        /// <exception cref="UriFormatException">Thrown when the URI is malformed.</exception>
        private static Uri ParseBaseAddress(string baseUrl)
        {
            if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var address) ||
                (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            {
                throw new UriFormatException("Base URL must be an absolute http/https URI.");
            }

            return address;
        }

        /// <summary>
        /// Performs null If Blank.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The resulting string, or `null` when unavailable.</returns>
        private static string? NullIfBlank(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
