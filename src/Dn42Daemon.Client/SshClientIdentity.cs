using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Pgp;
using Dn42Daemon.Security.Ssh;

namespace Dn42Daemon.Client
{
    public sealed class SshClientIdentity : IClientIdentity
    {
        private readonly ISshKeygenService _ssh;
        private readonly string _privateKeyPath;

        public SshClientIdentity(ISshKeygenService ssh, string principal, string privateKeyPath)
        {
            ArgumentNullException.ThrowIfNull(ssh);
            ArgumentException.ThrowIfNullOrWhiteSpace(principal);
            ArgumentException.ThrowIfNullOrWhiteSpace(privateKeyPath);
            _ssh = ssh;
            _privateKeyPath = privateKeyPath;
            Identity = "ssh:" + principal;
        }

        public AuthenticationMethod Method => AuthenticationMethod.Ssh;

        public string Identity { get; }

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
