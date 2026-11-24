using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Pgp;

namespace Dn42Daemon.Client
{
    public sealed class OpenPgpClientIdentity : IClientIdentity
    {
        private readonly PgpClientKey _key;

        public OpenPgpClientIdentity(PgpClientKey key)
        {
            ArgumentNullException.ThrowIfNull(key);
            _key = key;
        }

        public AuthenticationMethod Method => AuthenticationMethod.OpenPgp;

        public string Identity => "pgp:" + _key.Fingerprint;

        public static OpenPgpClientIdentity Generate(string userId, string passphrase)
        {
            return new OpenPgpClientIdentity(PgpClientKey.Generate(userId, passphrase));
        }

        public static OpenPgpClientIdentity Import(string armoredSecretKey, string passphrase)
        {
            return new OpenPgpClientIdentity(PgpClientKey.ImportSecret(armoredSecretKey, passphrase));
        }

        public string ExportPublicKeyArmored()
        {
            return _key.ExportPublicKeyArmored();
        }

        public string ExportSecretKeyArmored()
        {
            return _key.ExportSecretKeyArmored();
        }

        public Task<byte[]> SignAsync(byte[] data, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_key.SignDetached(data));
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
