using Dn42Daemon.Security.Cryptography;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Generates WireGuard key pairs so the tunnel editor can offer "create a new key" without asking
    /// the operator to run <c>wg genkey</c> elsewhere. Keys are 32 raw bytes encoded as standard base64
    /// (44 characters), which is what <c>wg</c> and the daemon's <c>IsValidWireGuardKey</c> expect.
    /// </summary>
    public static class WireGuardKeyGenerator
    {
        /// <summary>
        /// Performs generate.
        /// </summary>
        /// <returns>The (string Private Key, string Public Key).</returns>
        public static (string PrivateKey, string PublicKey) Generate()
        {
            var (privateKey, publicKey) = X25519.GenerateKeyPair();

            // Match `wg genkey`: the stored text is already clamped, so the on-disk value and the
            // derived public key stay consistent even if another tool consumes the private key.
            privateKey[0] &= 248;
            privateKey[31] &= 127;
            privateKey[31] |= 64;

            return (Convert.ToBase64String(privateKey), Convert.ToBase64String(publicKey));
        }
    }
}
