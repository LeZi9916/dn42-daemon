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

        /// <summary>Gets a snapshot of all configured trust entries.</summary>
        IReadOnlyList<TrustEntry> Entries { get; }

        /// <summary>Finds a trust entry by identity and authentication method.</summary>
        /// <param name="identity">The identity to find.</param>
        /// <param name="method">The authentication method to match.</param>
        /// <param name="entry">Receives the matching entry when one exists.</param>
        /// <returns><see langword="true"/> when a matching entry was found.</returns>
        bool TryFind(
            string identity,
            AuthenticationMethod method,
            [NotNullWhen(true)] out TrustEntry? entry);

        /// <summary>Gets the stored SSH public key for an identity.</summary>
        /// <param name="identity">The identity whose key should be read.</param>
        /// <param name="publicKey">Receives the SSH public key when one exists.</param>
        /// <returns><see langword="true"/> when a stored key was found.</returns>
        bool TryGetSshPublicKey(string identity, [NotNullWhen(true)] out string? publicKey);

        /// <summary>Reloads the trust document and SSH public keys from storage.</summary>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes when the store has been reloaded.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        /// <exception cref="TrustStoreException">The trust document is invalid or unreadable.</exception>
        Task LoadAsync(CancellationToken cancellationToken);

        /// <summary>Adds a trust entry and its optional SSH public key.</summary>
        /// <param name="entry">The trust entry to add.</param>
        /// <param name="sshPublicKey">The SSH public key required for SSH entries.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the mutation result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<TrustChangeResult> AddAsync(
            TrustEntry entry,
            string? sshPublicKey,
            CancellationToken cancellationToken);

        /// <summary>Removes a trust entry and its stored SSH public key.</summary>
        /// <param name="identity">The identity of the entry to remove.</param>
        /// <param name="method">The authentication method of the entry to remove.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the mutation result.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<TrustChangeResult> RemoveAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken);

        /// <summary>Changes the role assigned to a trust entry.</summary>
        /// <param name="identity">The identity of the entry to update.</param>
        /// <param name="method">The authentication method of the entry to update.</param>
        /// <param name="role">The new trust role.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the mutation result.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<TrustChangeResult> SetRoleAsync(
            string identity,
            AuthenticationMethod method,
            TrustRole role,
            CancellationToken cancellationToken);
    }
}
