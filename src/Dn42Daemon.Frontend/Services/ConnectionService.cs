using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Frontend.Services
{
    public sealed class ConnectionService : IConnectionService, IMultiNodeConnection, IDisposable
    {
        private readonly ConnectionProfileStore _profiles;
        private readonly Dictionary<string, DaemonClient> _clients = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ConnectionProfileModel> _nodeProfiles = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IdentityResponse> _identities = new(StringComparer.Ordinal);
        private readonly Dictionary<string, HashSet<string>> _unsupportedEndpoints = new(StringComparer.Ordinal);
        private DaemonClient? _client;
        private bool _disposed;

        public ConnectionService(ConnectionProfileStore profiles)
        {
            ArgumentNullException.ThrowIfNull(profiles);
            _profiles = profiles;
        }

        public bool IsConnected => _client?.IsConnected == true;

        public string NodeName => _client?.NodeName ?? string.Empty;

        public string Fingerprint => _client?.NodeFingerprint ?? string.Empty;

        public IdentityResponse? ActiveIdentity =>
            _client is null ? null : _identities.GetValueOrDefault(_client.NodeName);

        public ConnectionProfileModel? ActiveProfile { get; private set; }

        public IReadOnlyList<string> ConnectedNodeNames => [.. _clients.Keys];

        public event EventHandler? ConnectionChanged;

        public bool IsNodeConnected(string nodeName)
        {
            return !string.IsNullOrWhiteSpace(nodeName) && _clients.ContainsKey(nodeName.Trim());
        }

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

        public async Task<StateSnapshot> GetStateAsync(CancellationToken cancellationToken)
        {
            var response = await RequireClient().GetStateAsync(cancellationToken).ConfigureAwait(false);
            return response.State;
        }

        public async Task<StateSnapshot> GetStateAsync(string nodeName, CancellationToken cancellationToken)
        {
            var response = await RequireClient(nodeName).GetStateAsync(cancellationToken).ConfigureAwait(false);
            return response.State;
        }

        public async Task<PlanResult> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            var response = await RequireClient().PlanAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Plan;
        }

        public async Task<PlanResult> PlanAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            var response = await RequireClient(nodeName).PlanAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Plan;
        }

        public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            return RequireClient().ValidateAsync(manifest, cancellationToken);
        }

        public Task<ValidateResponse> ValidateAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            return RequireClient(nodeName).ValidateAsync(manifest, cancellationToken);
        }

        public async Task<OperationSnapshot> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            var response = await RequireClient().ApplyAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        public async Task<OperationSnapshot> ApplyAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken)
        {
            var response = await RequireClient(nodeName).ApplyAsync(manifest, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        public async Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken)
        {
            var response = await RequireClient().ConfirmAsync(operationId, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        public async Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken)
        {
            var response = await RequireClient().RollbackAsync(operationId, cancellationToken).ConfigureAwait(false);
            return response.Operation;
        }

        public async Task<BirdStatusSnapshot> GetBirdStatusAsync(CancellationToken cancellationToken)
        {
            var response = await RequireClient().GetBirdStatusAsync(cancellationToken).ConfigureAwait(false);
            return response.Status;
        }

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

        public async Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(int limit, CancellationToken cancellationToken)
        {
            var response = await RequireClient().GetHistoryAsync(limit, cancellationToken).ConfigureAwait(false);
            return response.Entries;
        }

        public Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken)
        {
            return RequireClient().GetHealthAsync(cancellationToken);
        }

        public Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.NetworkState,
                client => client.GetNetworkStateAsync(cancellationToken));
        }

        public Task<BirdRoutesResponse> GetBirdRoutesAsync(
            BirdRoutesRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return TrackSupportAsync(
                DaemonEndpoints.BirdRoutes,
                client => client.GetBirdRoutesAsync(request, cancellationToken));
        }

        public Task<BirdRawResponse> GetBirdRawAsync(BirdRawRequest request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return TrackSupportAsync(
                DaemonEndpoints.BirdRaw,
                client => client.GetBirdRawAsync(request, cancellationToken));
        }

        public Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.BirdConfig,
                client => client.GetBirdConfigAsync(cancellationToken));
        }

        public Task<AuditResponse> GetAuditAsync(string? month, int limit, CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.Audit,
                client => client.GetAuditAsync(month, limit, cancellationToken));
        }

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

        public Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.GenerationContent,
                client => client.GetGenerationAsync(generation, cancellationToken));
        }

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

        public async Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken)
        {
            return await TrackSupportAsync(
                    DaemonEndpoints.Reconcile,
                    client => client.ReconcileAsync(cancellationToken))
                .ConfigureAwait(false);
        }

        public async Task<OperationSnapshot> RollbackToGenerationAsync(
            long generation,
            CancellationToken cancellationToken)
        {
            var response = await RequireClient()
                .RollbackToGenerationAsync(generation, cancellationToken)
                .ConfigureAwait(false);
            return response.Operation;
        }

        public Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.Diagnostics,
                client => client.GetDiagnosticsAsync(cancellationToken));
        }

        public Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken)
        {
            return TrackSupportAsync(
                DaemonEndpoints.DaemonConfig,
                client => client.GetDaemonConfigAsync(cancellationToken));
        }

        public async Task<IReadOnlyList<TrustEntry>> GetTrustEntriesAsync(CancellationToken cancellationToken)
        {
            var response = await TrackSupportAsync(
                    DaemonEndpoints.Trust,
                    client => client.GetTrustEntriesAsync(cancellationToken))
                .ConfigureAwait(false);
            return response.Entries;
        }

        public Task<TrustMutationResponse> AddTrustEntryAsync(
            TrustAddRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            return TrackSupportAsync(
                DaemonEndpoints.Trust,
                client => client.AddTrustEntryAsync(request, cancellationToken));
        }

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

        private HashSet<string> GetUnsupportedEndpoints(string nodeName)
        {
            if (!_unsupportedEndpoints.TryGetValue(nodeName, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                _unsupportedEndpoints[nodeName] = set;
            }

            return set;
        }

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

        private DaemonClient RequireClient()
        {
            return _client ?? throw new DaemonClientException("not_connected", "The client is not connected.");
        }

        private DaemonClient RequireClient(string nodeName)
        {
            var key = nodeName?.Trim() ?? string.Empty;
            return _clients.TryGetValue(key, out var client)
                ? client
                : throw new DaemonClientException("not_connected", $"The node '{key}' is not connected.");
        }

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

        private void BindActiveNode(string nodeName)
        {
            _client = _clients.GetValueOrDefault(nodeName);
            ActiveProfile = _nodeProfiles.GetValueOrDefault(nodeName);
        }

        private void RaiseConnectionChanged()
        {
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
        }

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

        private static Uri ParseBaseAddress(string baseUrl)
        {
            if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var address) ||
                (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            {
                throw new UriFormatException("Base URL must be an absolute http/https URI.");
            }

            return address;
        }

        private static string? NullIfBlank(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
