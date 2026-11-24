using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Trust;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    public sealed class FakeTrustStore : ITrustStore
    {
        private readonly List<TrustEntry> _entries = [];
        private readonly Dictionary<string, string> _sshKeys = new(StringComparer.Ordinal);

        public string Version { get; set; } = "trust-v1";

        public long Revision { get; set; }

        public IReadOnlyList<TrustEntry> Entries => _entries;

        public void AddEntry(TrustEntry entry, string? sshPublicKey = null)
        {
            _entries.Add(entry);
            if (sshPublicKey is not null)
            {
                _sshKeys[entry.Identity] = sshPublicKey;
            }
        }

        public bool TryFind(
            string identity,
            AuthenticationMethod method,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TrustEntry? entry)
        {
            entry = _entries.FirstOrDefault(
                candidate => candidate.Method == method &&
                    string.Equals(candidate.Identity, identity, StringComparison.Ordinal));

            return entry is not null;
        }

        public bool TryGetSshPublicKey(
            string identity,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? publicKey)
        {
            return _sshKeys.TryGetValue(identity, out publicKey);
        }

        public Task LoadAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task<TrustChangeResult> AddAsync(
            TrustEntry entry,
            string? sshPublicKey,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TrustChangeResult> RemoveAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        public Task<TrustChangeResult> SetRoleAsync(
            string identity,
            AuthenticationMethod method,
            TrustRole role,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }
    }
}
