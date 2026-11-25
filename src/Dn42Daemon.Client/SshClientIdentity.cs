using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Pgp;
using Dn42Daemon.Security.Ssh;

namespace Dn42Daemon.Client
{
    /// <summary>
    /// An <see cref="IClientIdentity"/> implementation backed by an SSH private key used through ssh-keygen.
    /// </summary>
    public sealed class SshClientIdentity : IClientIdentity
    {
        /// <summary>
        /// The ssh-keygen service used to create signatures.
        /// </summary>
        private readonly ISshKeygenService _ssh;
        /// <summary>
        /// The path to the SSH private key used for signing.
        /// </summary>
        private readonly string _privateKeyPath;

        /// <summary>
        /// Initializes a new instance of the <see cref="SshClientIdentity"/> class.
        /// </summary>
        /// <param name="ssh">The ssh-keygen service used to create signatures.</param>
        /// <param name="principal">The principal name included in the client identity.</param>
        /// <param name="privateKeyPath">The path to the SSH private key used for signing.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="ssh"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="principal"/> or <paramref name="privateKeyPath"/> is null or whitespace.</exception>
        public SshClientIdentity(ISshKeygenService ssh, string principal, string privateKeyPath)
        {
            ArgumentNullException.ThrowIfNull(ssh);
            ArgumentException.ThrowIfNullOrWhiteSpace(principal);
            ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPath);
            _ssh = ssh;
            _privateKeyPath = privateKeyPath;
            Identity = "ssh:" + principal;
        }

        /// <summary>
        /// Gets the authentication method, which is always <see cref="AuthenticationMethod.Ssh"/>.
        /// </summary>
        public AuthenticationMethod Method => AuthenticationMethod.Ssh;

        /// <summary>
        /// Gets the identity string, formatted as <c>ssh:</c> followed by the principal.
        /// </summary>
        public string Identity { get; }

        /// <summary>
        /// Creates a detached SSH signature over the supplied handshake bytes.
        /// </summary>
        /// <param name="data">The canonical bytes to sign.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to the detached signature bytes.</returns>
        /// <exception cref="DaemonClientException">Thrown when ssh-keygen fails to produce a signature.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public async Task<byte[]> SignAsync(byte[] data, CancellationToken cancellationToken)
        {
            var result = await _ssh.SignDetachedAsync(_privateKeyPath, "dn42-daemon", data, cancellationToken)
                .ConfigureAwait(false);
            if (!result.Success)
            {
                throw new DaemonClientException("ssh_sign_failed", $"ssh-keygen signing failed: {result.Failure}.");
            }

            return result.Signature;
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
