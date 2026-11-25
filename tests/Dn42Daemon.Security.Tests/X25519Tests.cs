using Dn42Daemon.Security.Cryptography;
using System.Security.Cryptography;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for x25519.
    /// </summary>
    public sealed class X25519Tests
    {
        /// <summary>
        /// Matches rfc7748 alice key pair.
        /// </summary>
        [Fact]
        public void MatchesRfc7748AliceKeyPair()
        {
            var privateKey = Hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
            var expectedPublic = Hex("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a");
            Assert.Equal(expectedPublic, X25519.GetPublicKey(privateKey));
        }

        /// <summary>
        /// Matches rfc7748 shared secret.
        /// </summary>
        [Fact]
        public void MatchesRfc7748SharedSecret()
        {
            var alicePrivate = Hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
            var bobPublic = Hex("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f");
            var expected = Hex("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742");
            Assert.Equal(expected, X25519.DeriveSharedSecret(alicePrivate, bobPublic));
        }

        /// <summary>
        /// Rejects all zero peer key.
        /// </summary>
        [Fact]
        public void RejectsAllZeroPeerKey()
        {
            var privateKey = RandomNumberGenerator.GetBytes(X25519.KeyBytes);
            Assert.Throws<System.Security.Cryptography.CryptographicException>(
                () => X25519.DeriveSharedSecret(privateKey, new byte[X25519.KeyBytes]));
        }

        /// <summary>
        /// Performs hex.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting collection.</returns>
        private static byte[] Hex(string value)
        {
            return Convert.FromHexString(value);
        }
    }
}
