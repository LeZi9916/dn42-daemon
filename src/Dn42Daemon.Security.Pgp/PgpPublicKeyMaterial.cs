using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Security;
using System.Globalization;

namespace Dn42Daemon.Security.Pgp
{
    public sealed class PgpPublicKeyMaterial
    {
        private readonly PgpPublicKeyRing _ring;

        private PgpPublicKeyMaterial(PgpPublicKeyRing ring)
        {
            _ring = ring;
        }

        public string Fingerprint => PgpKeyHelpers.FormatFingerprint(_ring.GetPublicKey().GetFingerprint());

        public static PgpPublicKeyMaterial Import(string armoredPublicKey)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(armoredPublicKey);
            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(armoredPublicKey)));
            var bundle = new PgpPublicKeyRingBundle(input);
            var ring = bundle.GetKeyRings().Cast<PgpPublicKeyRing>().FirstOrDefault()
                       ?? throw new InvalidDataException("No OpenPGP public key ring found.");
            return new PgpPublicKeyMaterial(ring);
        }

        public string ExportArmored()
        {
            using var output = new MemoryStream();
            using (var armored = new ArmoredOutputStream(output))
            {
                _ring.Encode(armored);
            }

            return System.Text.Encoding.ASCII.GetString(output.ToArray());
        }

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

    internal static class PgpKeyHelpers
    {
        public static string FormatFingerprint(byte[] fingerprint)
        {
            return Convert.ToHexString(fingerprint);
        }

        public static PgpPublicKey? FindEncryptionKey(PgpPublicKeyRing ring)
        {
            return ring.GetPublicKeys().Cast<PgpPublicKey>().FirstOrDefault(static key => key.IsEncryptionKey);
        }

        public static PgpPublicKey? FindSigningKey(PgpPublicKeyRing ring)
        {
            return ring.GetPublicKey();
        }

        public static PgpPrivateKey ExtractPrivateKey(PgpSecretKeyRing ring, string passphrase)
        {
            var secretKey = ring.GetSecretKeys().Cast<PgpSecretKey>().FirstOrDefault(static key => key.IsSigningKey)
                            ?? throw new InvalidOperationException("The OpenPGP secret key ring has no signing key.");
            var privateKey = secretKey.ExtractPrivateKey(passphrase.ToCharArray());
            return privateKey ?? throw new InvalidOperationException("Unable to unlock the OpenPGP secret key.");
        }

        public static int GetKeySize(PgpPublicKey publicKey)
        {
            return publicKey.BitStrength;
        }

        public static string GetUserId(PgpPublicKeyRing ring)
        {
            var userIds = ring.GetPublicKey().GetUserIds().Cast<string>().ToList();
            return userIds.Count == 0 ? string.Empty : userIds[0];
        }

        public static string FormatKeyId(long keyId)
        {
            return keyId.ToString("X16", CultureInfo.InvariantCulture);
        }
    }
}
