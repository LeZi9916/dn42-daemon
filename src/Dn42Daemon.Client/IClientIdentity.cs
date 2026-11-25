using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Client
{
    /// <summary>
    /// Represents a client authentication identity that can sign handshake data and encrypt session keys.
    /// </summary>
    public interface IClientIdentity
    {
        /// <summary>
        /// Gets the authentication method implemented by this identity.
        /// </summary>
        AuthenticationMethod Method { get; }

        /// <summary>
        /// Gets the string that identifies this client to the daemon.
        /// </summary>
        string Identity { get; }

        /// <summary>
        /// Signs the supplied canonical handshake bytes with this identity.
        /// </summary>
        /// <param name="data">The canonical bytes to sign.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the detached signature over <paramref name="data"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="data"/> is null.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        Task<byte[]> SignAsync(byte[] data, CancellationToken cancellationToken);

        /// <summary>
        /// Encrypts a session key payload for the daemon identified by its armored OpenPGP public key.
        /// </summary>
        /// <param name="plaintext">The serialized session key payload to encrypt.</param>
        /// <param name="nodePublicKeyArmored">The armored OpenPGP public key of the daemon.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the encrypted session key bytes.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="plaintext"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="nodePublicKeyArmored"/> is null or whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        Task<byte[]> EncryptSessionKeyAsync(
            byte[] plaintext,
            string nodePublicKeyArmored,
            CancellationToken cancellationToken);
    }
}
