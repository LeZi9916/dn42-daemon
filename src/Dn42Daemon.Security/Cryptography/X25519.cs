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
        public const int KeyBytes = 32;

        private static readonly BigInteger s_prime = (BigInteger.One << 255) - 19;
        private static readonly BigInteger s_a24 = 121665;
        private static readonly BigInteger s_basePoint = 9;

        public static (byte[] PrivateKey, byte[] PublicKey) GenerateKeyPair()
        {
            var privateKey = RandomNumberGenerator.GetBytes(KeyBytes);
            return (privateKey, GetPublicKey(privateKey));
        }

        public static byte[] GetPublicKey(ReadOnlySpan<byte> privateKey)
        {
            ValidateKey(privateKey, nameof(privateKey));
            return Encode(ScalarMultiply(Clamp(privateKey), s_basePoint));
        }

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

        private static byte[] Clamp(ReadOnlySpan<byte> privateKey)
        {
            var clamped = privateKey.ToArray();
            clamped[0] &= 248;
            clamped[31] &= 127;
            clamped[31] |= 64;
            return clamped;
        }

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

        private static BigInteger DecodeU(ReadOnlySpan<byte> value)
        {
            var copy = value.ToArray();
            copy[31] &= 127;
            return Mod(new BigInteger(copy, isUnsigned: true, isBigEndian: false));
        }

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

        private static BigInteger Mod(BigInteger value)
        {
            var result = value % s_prime;
            return result.Sign < 0 ? result + s_prime : result;
        }

        private static void ValidateKey(ReadOnlySpan<byte> key, string parameterName)
        {
            if (key.Length != KeyBytes)
            {
                throw new ArgumentException($"X25519 keys must be {KeyBytes} bytes.", parameterName);
            }
        }
    }
}
