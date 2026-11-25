using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Trust;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Provides the fake trust store implementation used by tests.
    /// </summary>
    public sealed class FakeTrustStore : ITrustStore
    {
        /// <summary>
        /// Stores the _entries value used by tests.
        /// </summary>
        private readonly List<TrustEntry> _entries = [];
        /// <summary>
        /// Stores the _sshKeys value used by tests.
        /// </summary>
        private readonly Dictionary<string, string> _sshKeys = new(StringComparer.Ordinal);

        /// <summary>
        /// Gets or sets the version.
        /// </summary>
        public string Version { get; set; } = "trust-v1";

        /// <summary>
        /// Gets or sets the revision.
        /// </summary>
        public long Revision { get; set; }

        /// <summary>
        /// Gets the entries.
        /// </summary>
        public IReadOnlyList<TrustEntry> Entries => _entries;

        /// <summary>
        /// Performs add entry.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <param name="sshPublicKey">The ssh public key.</param>
        public void AddEntry(TrustEntry entry, string? sshPublicKey = null)
        {
            _entries.Add(entry);
            if (sshPublicKey is not null)
            {
                _sshKeys[entry.Identity] = sshPublicKey;
            }
        }

        /// <summary>
        /// Performs try find.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="method">The method.</param>
        /// <param name="entry">Receives the entry.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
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

        /// <summary>
        /// Performs try get ssh public key.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="publicKey">Receives the public key.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
        public bool TryGetSshPublicKey(
            string identity,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? publicKey)
        {
            return _sshKeys.TryGetValue(identity, out publicKey);
        }

        /// <summary>
        /// Performs load async.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task LoadAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        /// <summary>
        /// Performs add async.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <param name="sshPublicKey">The ssh public key.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="NotSupportedException">Thrown when the requested operation cannot be completed.</exception>
        public Task<TrustChangeResult> AddAsync(
            TrustEntry entry,
            string? sshPublicKey,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Performs remove async.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="method">The method.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="NotSupportedException">Thrown when the requested operation cannot be completed.</exception>
        public Task<TrustChangeResult> RemoveAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Sets role async.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="method">The method.</param>
        /// <param name="role">The role.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        /// <exception cref="NotSupportedException">Thrown when the requested operation cannot be completed.</exception>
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
