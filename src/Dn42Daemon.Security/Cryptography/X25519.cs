using System.Numerics;
using System.Security.Cryptography;

namespace Dn42Daemon.Security.Cryptography
{
    /// <summary>
    /// Small RFC 7748 X25519 implementation used for the ephemeral ECDH exchange. It uses
    /// <see cref="BigInteger"/> for clarity; production-grade constant-time hardening is a future
    /// step, but the ephemeral keys are per-session and never persisted.
    /// </summary>
    public static class X25519
    {
        /// <summary>The fixed byte length of X25519 private and public keys.</summary>
        public const int KeyBytes = 32;

        /// <summary>The prime modulus 2^255 - 19 for the X25519 field.</summary>
        private static readonly BigInteger s_prime = (BigInteger.One << 255) - 19;
        /// <summary>The Montgomery curve constant used by the scalar multiplication ladder.</summary>
        private static readonly BigInteger s_a24 = 121665;
        /// <summary>The u-coordinate of the X25519 base point.</summary>
        private static readonly BigInteger s_basePoint = 9;

        /// <summary>Generates a fresh ephemeral X25519 key pair.</summary>
        /// <returns>A pair containing the generated private key and its corresponding public key.</returns>
        public static (byte[] PrivateKey, byte[] PublicKey) GenerateKeyPair()
        {
            var privateKey = RandomNumberGenerator.GetBytes(KeyBytes);
            return (privateKey, GetPublicKey(privateKey));
        }

        /// <summary>Computes the public key for an X25519 private key.</summary>
        /// <param name="privateKey">The 32-byte private key.</param>
        /// <returns>The encoded 32-byte public key.</returns>
        /// <exception cref="ArgumentException"><paramref name="privateKey"/> does not have the required length.</exception>
        public static byte[] GetPublicKey(ReadOnlySpan<byte> privateKey)
        {
            ValidateKey(privateKey, nameof(privateKey));
            return Encode(ScalarMultiply(Clamp(privateKey), s_basePoint));
        }

        /// <summary>Derives a shared secret from a private key and a peer public key.</summary>
        /// <param name="privateKey">The local 32-byte private key.</param>
        /// <param name="peerPublicKey">The peer 32-byte public key.</param>
        /// <returns>The encoded 32-byte shared secret.</returns>
        /// <exception cref="ArgumentException">A key does not have the required length.</exception>
        /// <exception cref="CryptographicException">The exchange produced an all-zero shared secret.</exception>
        public static byte[] DeriveSharedSecret(ReadOnlySpan<byte> privateKey, ReadOnlySpan<byte> peerPublicKey)
        {
            ValidateKey(privateKey, nameof(privateKey));
            ValidateKey(peerPublicKey, nameof(peerPublicKey));
            var u = DecodeU(peerPublicKey);
            var shared = Encode(ScalarMultiply(Clamp(privateKey), u));
            if (shared.All(static value => value == 0))
            {
                throw new CryptographicException("X25519 produced an all-zero shared secret.");
            }

            return shared;
        }

        /// <summary>Applies the RFC 7748 bit clamping rules to a private key.</summary>
        /// <param name="privateKey">The 32-byte private key to clamp.</param>
        /// <returns>A copy of the key with the required bits cleared and set.</returns>
        private static byte[] Clamp(ReadOnlySpan<byte> privateKey)
        {
            var clamped = privateKey.ToArray();
            clamped[0] &= 248;
            clamped[31] &= 127;
            clamped[31] |= 64;
            return clamped;
        }

        /// <summary>Performs the Montgomery ladder scalar multiplication.</summary>
        /// <param name="scalarBytes">The little-endian clamped scalar bytes.</param>
        /// <param name="u">The u-coordinate of the point to multiply.</param>
        /// <returns>The resulting field element.</returns>
        private static BigInteger ScalarMultiply(ReadOnlySpan<byte> scalarBytes, BigInteger u)
        {
            var scalar = new BigInteger(scalarBytes, isUnsigned: true, isBigEndian: false);
            var x1 = Mod(u);
            BigInteger x2 = 1;
            BigInteger z2 = 0;
            BigInteger x3 = x1;
            BigInteger z3 = 1;
            var swap = 0;

            for (var bit = 254; bit >= 0; bit--)
            {
                var current = (int)((scalar >> bit) & 1);
                swap ^= current;
                if (swap != 0)
                {
                    (x2, x3) = (x3, x2);
                    (z2, z3) = (z3, z2);
                }

                swap = current;
                var a = Mod(x2 + z2);
                var aa = Mod(a * a);
                var b = Mod(x2 - z2);
                var bb = Mod(b * b);
                var e = Mod(aa - bb);
                var c = Mod(x3 + z3);
                var d = Mod(x3 - z3);
                var da = Mod(d * a);
                var cb = Mod(c * b);
                x3 = Mod((da + cb) * (da + cb));
                z3 = Mod(x1 * Mod((da - cb) * (da - cb)));
                x2 = Mod(aa * bb);
                z2 = Mod(e * Mod(aa + (s_a24 * e)));
            }

            if (swap != 0)
            {
                x2 = x3;
                z2 = z3;
            }

            return Mod(x2 * BigInteger.ModPow(z2, s_prime - 2, s_prime));
        }

        /// <summary>Decodes an encoded u-coordinate into a field element.</summary>
        /// <param name="value">The 32-byte encoded coordinate.</param>
        /// <returns>The decoded and reduced field element.</returns>
        private static BigInteger DecodeU(ReadOnlySpan<byte> value)
        {
            var copy = value.ToArray();
            copy[31] &= 127;
            return Mod(new BigInteger(copy, isUnsigned: true, isBigEndian: false));
        }

        /// <summary>Encodes a field element as a fixed-length X25519 value.</summary>
        /// <param name="value">The field element to encode.</param>
        /// <returns>The encoded 32-byte value.</returns>
        /// <exception cref="CryptographicException">The value cannot be written into the fixed-size buffer.</exception>
        private static byte[] Encode(BigInteger value)
        {
            var normalized = Mod(value);
            var bytes = new byte[KeyBytes];
            if (!normalized.TryWriteBytes(bytes, out _, isUnsigned: true, isBigEndian: false))
            {
                throw new CryptographicException("Unable to encode X25519 value.");
            }

            return bytes;
        }

        /// <summary>Reduces a value into the non-negative range of the field prime.</summary>
        /// <param name="value">The value to reduce.</param>
        /// <returns>The reduced non-negative field element.</returns>
        private static BigInteger Mod(BigInteger value)
        {
            var result = value % s_prime;
            return result.Sign < 0 ? result + s_prime : result;
        }

        /// <summary>Validates that a byte span has the X25519 key length.</summary>
        /// <param name="key">The key bytes to validate.</param>
        /// <param name="parameterName">The caller parameter name to report on failure.</param>
        /// <exception cref="ArgumentException"><paramref name="key"/> does not have the required length.</exception>
        private static void ValidateKey(ReadOnlySpan<byte> key, string parameterName)
        {
            if (key.Length != KeyBytes)
            {
                throw new ArgumentException($"X25519 keys must be {KeyBytes} bytes.", parameterName);
            }
        }
    }
}
