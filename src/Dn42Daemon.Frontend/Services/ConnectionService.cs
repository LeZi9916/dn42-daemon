using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.Services
{
    public sealed class ConnectionService : IConnectionService, IMultiNodeConnection, IDisposable
    {
        private readonly ConnectionProfileStore _profiles;
        private readonly Dictionary<string, DaemonClient> _clients = new(StringComparer.Ordinal);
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

        public ConnectionProfileModel? ActiveProfile { get; private set; }

        public IReadOnlyList<string> ConnectedNodeNames => [.. _clients.Keys];

        public event EventHandler? ConnectionChanged;

        public async Task<IdentityResponse> ConnectAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(identity);

            if (_clients.TryGetValue(profile.NodeName, out var existing))
            {
                _clients.Remove(profile.NodeName);
                await existing.DisposeAsync().ConfigureAwait(false);
            }

            var client = new DaemonClient();
            try
            {
                var identityResponse = await client.ConnectAsync(ToClientProfile(profile), identity, cancellationToken);
                _clients[profile.NodeName] = client;
                _client = client;
                ActiveProfile = profile;
                TrySaveProfile(profile);
                RaiseConnectionChanged();
                return identityResponse;
            }
            catch
            {
                await client.DisposeAsync();
                throw;
            }
        }

        public async Task<IdentityResponse> TestAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(identity);

            var client = new DaemonClient();
            try
            {
                var identityResponse = await client
                    .ConnectAsync(ToClientProfile(profile), identity, cancellationToken)
                    .ConfigureAwait(false);
                TrySaveProfile(profile);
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
            _client = null;
            ActiveProfile = null;
            foreach (var client in clients)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }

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

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var clients = _clients.Values.ToList();
            _clients.Clear();
            _client = null;
            ActiveProfile = null;
            foreach (var client in clients)
            {
                client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }

        private DaemonClient RequireClient()
        {
            return _client ?? throw new DaemonClientException("not_connected", "The client is not connected.");
        }

        private DaemonClient RequireClient(string nodeName)
        {
            return _clients.TryGetValue(nodeName, out var client)
                ? client
                : throw new DaemonClientException("not_connected", $"The node '{nodeName}' is not connected.");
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
