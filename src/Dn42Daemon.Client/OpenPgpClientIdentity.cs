using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Pgp;

namespace Dn42Daemon.Client
{
    /// <summary>
    /// An <see cref="IClientIdentity"/> implementation backed by an OpenPGP secret key.
    /// </summary>
    public sealed class OpenPgpClientIdentity : IClientIdentity
    {
        /// <summary>
        /// The OpenPGP client key used for signing and session key decryption.
        /// </summary>
        private readonly PgpClientKey _key;

        /// <summary>
        /// Initializes a new instance of the <see cref="OpenPgpClientIdentity"/> class.
        /// </summary>
        /// <param name="key">The OpenPGP client key to use.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="key"/> is null.</exception>
        public OpenPgpClientIdentity(PgpClientKey key)
        {
            ArgumentNullException.ThrowIfNull(key);
            _key = key;
        }

        /// <summary>
        /// Gets the authentication method, which is always <see cref="AuthenticationMethod.OpenPgp"/>.
        /// </summary>
        public AuthenticationMethod Method => AuthenticationMethod.OpenPgp;

        /// <summary>
        /// Gets the identity string, formatted as <c>pgp:</c> followed by the key fingerprint.
        /// </summary>
        public string Identity => "pgp:" + _key.Fingerprint;

        /// <summary>
        /// Generates a new OpenPGP key pair and wraps it in a client identity.
        /// </summary>
        /// <param name="userId">The user ID to associate with the generated key.</param>
        /// <param name="passphrase">The passphrase used to protect the generated secret key.</param>
        /// <returns>A client identity containing the freshly generated key.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="userId"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="passphrase"/> is null.</exception>
        public static OpenPgpClientIdentity Generate(string userId, string passphrase)
        {
            return new OpenPgpClientIdentity(PgpClientKey.Generate(userId, passphrase));
        }

        /// <summary>
        /// Imports an ASCII-armored OpenPGP secret key and wraps it in a client identity.
        /// </summary>
        /// <param name="armoredSecretKey">The ASCII-armored OpenPGP secret key.</param>
        /// <param name="passphrase">The passphrase that unlocks the secret key.</param>
        /// <returns>A client identity containing the imported key.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="armoredSecretKey"/> is null or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="passphrase"/> is null.</exception>
        /// <exception cref="InvalidDataException">Thrown when no secret key ring is found in the supplied data.</exception>
        public static OpenPgpClientIdentity Import(string armoredSecretKey, string passphrase)
        {
            return new OpenPgpClientIdentity(PgpClientKey.ImportSecret(armoredSecretKey, passphrase));
        }

        /// <summary>
        /// Exports the public half of the key as ASCII-armored text.
        /// </summary>
        /// <returns>The ASCII-armored OpenPGP public key.</returns>
        public string ExportPublicKeyArmored()
        {
            return _key.ExportPublicKeyArmored();
        }

        /// <summary>
        /// Exports the secret key as ASCII-armored text, protected by its passphrase.
        /// </summary>
        /// <returns>The ASCII-armored OpenPGP secret key.</returns>
        public string ExportSecretKeyArmored()
        {
            return _key.ExportSecretKeyArmored();
        }

        /// <summary>
        /// Creates a detached OpenPGP signature over the supplied handshake bytes.
        /// </summary>
        /// <param name="data">The canonical bytes to sign.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the detached signature bytes.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="data"/> is null.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public Task<byte[]> SignAsync(byte[] data, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_key.SignDetached(data));
        }

        /// <summary>
        /// Encrypts a session key payload with the daemon's OpenPGP public key.
        /// </summary>
        /// <param name="plaintext">The serialized session key payload to encrypt.</param>
        /// <param name="nodePublicKeyArmored">The armored OpenPGP public key of the daemon.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the encrypted session key bytes.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="plaintext"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="nodePublicKeyArmored"/> is null or whitespace.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        /// <exception cref="InvalidDataException">Thrown when no public key ring is found in the supplied data.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the daemon key has no encryption subkey.</exception>
        public Task<byte[]> EncryptSessionKeyAsync(
            byte[] plaintext,
            string nodePublicKeyArmored,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(plaintext);
            ArgumentException.ThrowIfNullOrWhiteSpace(nodePublicKeyArmored);
            cancellationToken.ThrowIfCancellationRequested();
            var nodeKey = PgpPublicKeyMaterial.Import(nodePublicKeyArmored);
            return Task.FromResult(nodeKey.Encrypt(plaintext));
        }
    }
}
