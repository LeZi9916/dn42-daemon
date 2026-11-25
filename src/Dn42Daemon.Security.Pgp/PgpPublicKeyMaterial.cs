using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Security;
using System.Globalization;

namespace Dn42Daemon.Security.Pgp
{
    /// <summary>
    /// Holds an imported OpenPGP public key ring and exposes verification and encryption helpers.
    /// </summary>
    public sealed class PgpPublicKeyMaterial
    {
        /// <summary>The imported public key ring.</summary>
        private readonly PgpPublicKeyRing _ring;

        /// <summary>
        /// Initializes a new instance of the <see cref="PgpPublicKeyMaterial"/> class.
        /// </summary>
        /// <param name="ring">The imported public key ring.</param>
        private PgpPublicKeyMaterial(PgpPublicKeyRing ring)
        {
            _ring = ring;
        }

        /// <summary>Gets the hexadecimal fingerprint of the primary public key.</summary>
        public string Fingerprint => PgpKeyHelpers.FormatFingerprint(_ring.GetPublicKey().GetFingerprint());

        /// <summary>Imports an ASCII-armored OpenPGP public key ring.</summary>
        /// <param name="armoredPublicKey">The ASCII-armored public key ring to import.</param>
        /// <returns>The imported public key material.</returns>
        /// <exception cref="ArgumentException"><paramref name="armoredPublicKey"/> is empty or whitespace.</exception>
        /// <exception cref="InvalidDataException">The input contains no public key ring.</exception>
        public static PgpPublicKeyMaterial Import(string armoredPublicKey)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(armoredPublicKey);
            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(armoredPublicKey)));
            var bundle = new PgpPublicKeyRingBundle(input);
            var ring = bundle.GetKeyRings().Cast<PgpPublicKeyRing>().FirstOrDefault()
                       ?? throw new InvalidDataException("No OpenPGP public key ring found.");
            return new PgpPublicKeyMaterial(ring);
        }

        /// <summary>Exports the public key ring in ASCII-armored form.</summary>
        /// <returns>The ASCII-armored public key ring.</returns>
        public string ExportArmored()
        {
            using var output = new MemoryStream();
            using (var armored = new ArmoredOutputStream(output))
            {
                _ring.Encode(armored);
            }

            return System.Text.Encoding.ASCII.GetString(output.ToArray());
        }

        /// <summary>Verifies a detached binary OpenPGP signature against this key ring.</summary>
        /// <param name="data">The bytes covered by the signature.</param>
        /// <param name="signature">The encoded detached signature to verify.</param>
        /// <returns><see langword="true"/> when any parsed signature is valid; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> or <paramref name="signature"/> is <see langword="null"/>.</exception>
        public bool VerifyDetached(byte[] data, byte[] signature)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(signature);

            var signingKey = _ring.GetPublicKey();
            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(signature));
            var factory = new PgpObjectFactory(input);
            while (true)
            {
                var next = factory.NextPgpObject();
                if (next is null)
                {
                    break;
                }

                if (next is not PgpSignatureList list)
                {
                    continue;
                }

                for (var index = 0; index < list.Count; index++)
                {
                    var parsed = list[index];
                    parsed.InitVerify(signingKey);
                    parsed.Update(data);
                    if (parsed.Verify())
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Encrypts bytes for the encryption subkey in this key ring.</summary>
        /// <param name="plaintext">The bytes to encrypt.</param>
        /// <returns>The encoded OpenPGP ciphertext.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="plaintext"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The key ring has no encryption subkey.</exception>
        public byte[] Encrypt(byte[] plaintext)
        {
            ArgumentNullException.ThrowIfNull(plaintext);
            var encryptionKey = PgpKeyHelpers.FindEncryptionKey(_ring)
                                ?? throw new InvalidOperationException("The recipient OpenPGP key has no encryption subkey.");

            var generator = new PgpEncryptedDataGenerator(
                SymmetricKeyAlgorithmTag.Aes256,
                withIntegrityPacket: true,
                new SecureRandom());
            generator.AddMethod(encryptionKey);

            using var output = new MemoryStream();
            using (var encrypted = generator.Open(output, new byte[4096]))
            {
                var literalGenerator = new PgpLiteralDataGenerator();
                using var literal = literalGenerator.Open(
                    encrypted,
                    PgpLiteralData.Binary,
                    "session.json",
                    plaintext.Length,
                    DateTime.UtcNow);
                literal.Write(plaintext, 0, plaintext.Length);
            }

            return output.ToArray();
        }
    }

    /// <summary>
    /// Internal helpers for inspecting and formatting BouncyCastle OpenPGP objects.
    /// </summary>
    internal static class PgpKeyHelpers
    {
        /// <summary>Formats a raw fingerprint as upper-case hexadecimal.</summary>
        /// <param name="fingerprint">The raw fingerprint bytes.</param>
        /// <returns>The upper-case hexadecimal fingerprint.</returns>
        public static string FormatFingerprint(byte[] fingerprint)
        {
            return Convert.ToHexString(fingerprint);
        }

        /// <summary>Finds the first encryption-capable public key in a ring.</summary>
        /// <param name="ring">The public key ring to inspect.</param>
        /// <returns>The first encryption key, or <see langword="null"/> when none exists.</returns>
        public static PgpPublicKey? FindEncryptionKey(PgpPublicKeyRing ring)
        {
            return ring.GetPublicKeys().Cast<PgpPublicKey>().FirstOrDefault(static key => key.IsEncryptionKey);
        }

        /// <summary>Gets the primary signing key from a public key ring.</summary>
        /// <param name="ring">The public key ring to inspect.</param>
        /// <returns>The primary public key.</returns>
        public static PgpPublicKey? FindSigningKey(PgpPublicKeyRing ring)
        {
            return ring.GetPublicKey();
        }

        /// <summary>Extracts and unlocks the signing private key from a secret key ring.</summary>
        /// <param name="ring">The secret key ring to inspect.</param>
        /// <param name="passphrase">The passphrase that unlocks the signing key.</param>
        /// <returns>The unlocked private key.</returns>
        /// <exception cref="InvalidOperationException">The ring has no signing key or the key cannot be unlocked.</exception>
        public static PgpPrivateKey ExtractPrivateKey(PgpSecretKeyRing ring, string passphrase)
        {
            var secretKey = ring.GetSecretKeys().Cast<PgpSecretKey>().FirstOrDefault(static key => key.IsSigningKey)
                            ?? throw new InvalidOperationException("The OpenPGP secret key ring has no signing key.");
            var privateKey = secretKey.ExtractPrivateKey(passphrase.ToCharArray());
            return privateKey ?? throw new InvalidOperationException("Unable to unlock the OpenPGP secret key.");
        }

        /// <summary>Gets the bit strength of a public key.</summary>
        /// <param name="publicKey">The public key to inspect.</param>
        /// <returns>The key size in bits.</returns>
        public static int GetKeySize(PgpPublicKey publicKey)
        {
            return publicKey.BitStrength;
        }

        /// <summary>Gets the first user identifier from the primary key in a ring.</summary>
        /// <param name="ring">The public key ring to inspect.</param>
        /// <returns>The first user identifier, or an empty string when none exists.</returns>
        public static string GetUserId(PgpPublicKeyRing ring)
        {
            var userIds = ring.GetPublicKey().GetUserIds().Cast<string>().ToList();
            return userIds.Count == 0 ? string.Empty : userIds[0];
        }

        /// <summary>Formats an OpenPGP key identifier as 16 upper-case hexadecimal digits.</summary>
        /// <param name="keyId">The key identifier to format.</param>
        /// <returns>The formatted key identifier.</returns>
        public static string FormatKeyId(long keyId)
        {
            return keyId.ToString("X16", CultureInfo.InvariantCulture);
        }
    }
}
