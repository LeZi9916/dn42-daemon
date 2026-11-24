using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using System.Globalization;

namespace Dn42Daemon.Security.Pgp
{
    public sealed class PgpClientKey
    {
        private readonly PgpSecretKeyRing _secretRing;
        private readonly PgpPublicKeyRing _publicRing;
        private readonly string _passphrase;

        private PgpClientKey(PgpSecretKeyRing secretRing, PgpPublicKeyRing publicRing, string passphrase)
        {
            _secretRing = secretRing;
            _publicRing = publicRing;
            _passphrase = passphrase;
        }

        public string Fingerprint => PgpKeyHelpers.FormatFingerprint(_publicRing.GetPublicKey().GetFingerprint());

        public string UserId => PgpKeyHelpers.GetUserId(_publicRing);

        public PgpPublicKeyMaterial PublicKey => PgpPublicKeyMaterial.Import(ExportPublicKeyArmored());

        public static PgpClientKey Generate(string userId, string passphrase, int keySize = 4096)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            ArgumentNullException.ThrowIfNull(passphrase);
            ArgumentOutOfRangeException.ThrowIfLessThan(keySize, 2048);

            var random = new SecureRandom();
            var signingPair = GenerateRsaKeyPair(keySize, random);
            var encryptionPair = GenerateRsaKeyPair(keySize, random);
            var signingKeyPair = new PgpKeyPair(PublicKeyAlgorithmTag.RsaGeneral, signingPair, DateTime.UtcNow);
            var encryptionKeyPair = new PgpKeyPair(PublicKeyAlgorithmTag.RsaGeneral, encryptionPair, DateTime.UtcNow);

            var generator = new PgpKeyRingGenerator(
                PgpSignature.DefaultCertification,
                signingKeyPair,
                userId,
                SymmetricKeyAlgorithmTag.Aes256,
                passphrase.ToCharArray(),
                true,
                null,
                null,
                random);
            generator.AddSubKey(encryptionKeyPair, null, null);

            var secretRing = generator.GenerateSecretKeyRing();
            var publicRing = generator.GeneratePublicKeyRing();
            return new PgpClientKey(secretRing, publicRing, passphrase);
        }

        public static PgpClientKey ImportSecret(string armoredSecretKey, string passphrase)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(armoredSecretKey);
            ArgumentNullException.ThrowIfNull(passphrase);

            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(armoredSecretKey)));
            var bundle = new PgpSecretKeyRingBundle(input);
            var secretRing = bundle.GetKeyRings().Cast<PgpSecretKeyRing>().FirstOrDefault()
                             ?? throw new InvalidDataException("No OpenPGP secret key ring found.");
            var publicRing = new PgpPublicKeyRing(secretRing.GetPublicKey().GetEncoded());
            return new PgpClientKey(secretRing, publicRing, passphrase);
        }

        public string ExportPublicKeyArmored()
        {
            using var output = new MemoryStream();
            using (var armored = new ArmoredOutputStream(output))
            {
                _publicRing.Encode(armored);
            }

            return System.Text.Encoding.ASCII.GetString(output.ToArray());
        }

        public string ExportSecretKeyArmored()
        {
            using var output = new MemoryStream();
            using (var armored = new ArmoredOutputStream(output))
            {
                _secretRing.Encode(armored);
            }

            return System.Text.Encoding.ASCII.GetString(output.ToArray());
        }

        public byte[] SignDetached(byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            var privateKey = PgpKeyHelpers.ExtractPrivateKey(_secretRing, _passphrase);
            var signatureGenerator = new PgpSignatureGenerator(
                PublicKeyAlgorithmTag.RsaGeneral,
                HashAlgorithmTag.Sha256);
            signatureGenerator.InitSign(PgpSignature.BinaryDocument, privateKey);
            signatureGenerator.Update(data, 0, data.Length);
            var signature = signatureGenerator.Generate();

            using var output = new MemoryStream();
            using (var bcpgOutput = new BcpgOutputStream(output))
            {
                signature.Encode(bcpgOutput);
            }

            return output.ToArray();
        }

        public bool VerifyDetached(byte[] data, byte[] signature)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(signature);

            var signingKey = _publicRing.GetPublicKey();
            var signatureList = ReadSignatureList(signature);
            foreach (var parsed in signatureList)
            {
                parsed.InitVerify(signingKey);
                parsed.Update(data);
                if (parsed.Verify())
                {
                    return true;
                }
            }

            return false;
        }

        public byte[] Decrypt(byte[] ciphertext)
        {
            ArgumentNullException.ThrowIfNull(ciphertext);
            var privateKey = PgpKeyHelpers.ExtractPrivateKey(_secretRing, _passphrase);

            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(ciphertext));
            var factory = new PgpObjectFactory(input);
            var first = factory.NextPgpObject();
            var encryptedList = first as PgpEncryptedDataList
                                ?? throw new InvalidDataException("Expected an OpenPGP encrypted data list.");

            foreach (var encrypted in encryptedList.GetEncryptedDataObjects().Cast<PgpPublicKeyEncryptedData>())
            {
                if (encrypted.KeyId != privateKey.KeyId)
                {
                    continue;
                }

                using var clear = encrypted.GetDataStream(privateKey);
                return ReadLiteralData(clear);
            }

            throw new InvalidDataException("No encrypted data packet matches the available secret key.");
        }

        private static AsymmetricCipherKeyPair GenerateRsaKeyPair(int keySize, SecureRandom random)
        {
            var generator = new RsaKeyPairGenerator();
            generator.Init(new RsaKeyGenerationParameters(
                BigInteger.ValueOf(0x10001),
                random,
                keySize,
                25));
            return generator.GenerateKeyPair();
        }

        private static List<PgpSignature> ReadSignatureList(byte[] signature)
        {
            using var input = PgpUtilities.GetDecoderStream(new MemoryStream(signature));
            var factory = new PgpObjectFactory(input);
            var result = new List<PgpSignature>();
            while (true)
            {
                var next = factory.NextPgpObject();
                if (next is null)
                {
                    break;
                }

                if (next is PgpSignatureList list)
                {
                    for (var index = 0; index < list.Count; index++)
                    {
                        result.Add(list[index]);
                    }
                }
            }

            return result;
        }

        private static byte[] ReadLiteralData(Stream clear)
        {
            var factory = new PgpObjectFactory(clear);
            var next = factory.NextPgpObject();
            if (next is PgpCompressedData compressed)
            {
                using var compressedStream = compressed.GetDataStream();
                return ReadLiteralData(compressedStream);
            }

            if (next is PgpLiteralData literal)
            {
                using var literalStream = literal.GetDataStream();
                using var output = new MemoryStream();
                literalStream.CopyTo(output);
                return output.ToArray();
            }

            throw new InvalidDataException("Expected an OpenPGP literal data packet.");
        }
    }
}
