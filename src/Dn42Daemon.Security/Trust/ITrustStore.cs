using Dn42Daemon.Contracts.Protocol;
using System.Diagnostics.CodeAnalysis;

namespace Dn42Daemon.Security.Trust
{
    /// <summary>
    /// Read/write access to the trust configuration. The trust version changes whenever the
    /// effective entries change and is used to invalidate live sessions.
    /// </summary>
    public interface ITrustStore
    {
        /// <summary>
        /// Gets a content hash of the current trust entries. The value is stable for the same entries
        /// and changes when any entry is added, removed or modified.
        /// </summary>
        string Version { get; }

        /// <summary>
        /// Gets a monotonically increasing revision counter for successful mutations and reloads.
        /// </summary>
        long Revision { get; }

        IReadOnlyList<TrustEntry> Entries { get; }

        bool TryFind(
            string identity,
            AuthenticationMethod method,
            [NotNullWhen(true)] out TrustEntry? entry);

        bool TryGetSshPublicKey(string identity, [NotNullWhen(true)] out string? publicKey);

        Task LoadAsync(CancellationToken cancellationToken);

        Task<TrustChangeResult> AddAsync(
            TrustEntry entry,
            string? sshPublicKey,
            CancellationToken cancellationToken);

        Task<TrustChangeResult> RemoveAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken);

        Task<TrustChangeResult> SetRoleAsync(
            string identity,
            AuthenticationMethod method,
            TrustRole role,
            CancellationToken cancellationToken);
    }
}
