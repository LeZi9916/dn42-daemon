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
    /// <summary>
    /// Represents a client OpenPGP identity with secret and public key rings.
    /// </summary>
    public sealed class PgpClientKey
    {
        /// <summary>The secret key ring used for signing and decryption.</summary>
        private readonly PgpSecretKeyRing _secretRing;
        /// <summary>The public key ring used for verification and export.</summary>
        private readonly PgpPublicKeyRing _publicRing;
        /// <summary>The passphrase that unlocks the secret key.</summary>
        private readonly string _passphrase;

        /// <summary>
        /// Initializes a new instance of the <see cref="PgpClientKey"/> class.
        /// </summary>
        /// <param name="secretRing">The secret key ring for signing and decryption.</param>
        /// <param name="publicRing">The public key ring matching the secret key ring.</param>
        /// <param name="passphrase">The passphrase that unlocks the secret key.</param>
        private PgpClientKey(PgpSecretKeyRing secretRing, PgpPublicKeyRing publicRing, string passphrase)
        {
            _secretRing = secretRing;
            _publicRing = publicRing;
            _passphrase = passphrase;
        }

        /// <summary>Gets the hexadecimal fingerprint of the primary public key.</summary>
        public string Fingerprint => PgpKeyHelpers.FormatFingerprint(_publicRing.GetPublicKey().GetFingerprint());

        /// <summary>Gets the first user identifier on the primary public key.</summary>
        public string UserId => PgpKeyHelpers.GetUserId(_publicRing);

        /// <summary>Gets the public key material exported from this identity.</summary>
        /// <exception cref="ArgumentException">The exported public key is empty or malformed.</exception>
        /// <exception cref="InvalidDataException">The exported public key contains no public key ring.</exception>
        public PgpPublicKeyMaterial PublicKey => PgpPublicKeyMaterial.Import(ExportPublicKeyArmored());

        /// <summary>Generates a client key with separate signing and encryption keys.</summary>
        /// <param name="userId">The user identifier to certify on the generated key.</param>
        /// <param name="passphrase">The passphrase that protects the secret key.</param>
        /// <param name="keySize">The RSA key size in bits; must be at least 2048.</param>
        /// <returns>The newly generated client key.</returns>
        /// <exception cref="ArgumentException"><paramref name="userId"/> is empty or whitespace.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="passphrase"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="keySize"/> is less than 2048.</exception>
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

        /// <summary>Imports an ASCII-armored OpenPGP secret key.</summary>
        /// <param name="armoredSecretKey">The ASCII-armored secret key ring to import.</param>
        /// <param name="passphrase">The passphrase that unlocks the secret key.</param>
        /// <returns>The imported client key.</returns>
        /// <exception cref="ArgumentException"><paramref name="armoredSecretKey"/> is empty or whitespace.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="passphrase"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidDataException">The input contains no secret key ring.</exception>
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

        /// <summary>Exports the public key ring in ASCII-armored form.</summary>
        /// <returns>The ASCII-armored public key ring.</returns>
        public string ExportPublicKeyArmored()
        {
            using var output = new MemoryStream();
            using (var armored = new ArmoredOutputStream(output))
            {
                _publicRing.Encode(armored);
            }

            return System.Text.Encoding.ASCII.GetString(output.ToArray());
        }

        /// <summary>Exports the secret key ring in ASCII-armored form.</summary>
        /// <returns>The ASCII-armored secret key ring.</returns>
        public string ExportSecretKeyArmored()
        {
            using var output = new MemoryStream();
            using (var armored = new ArmoredOutputStream(output))
            {
                _secretRing.Encode(armored);
            }

            return System.Text.Encoding.ASCII.GetString(output.ToArray());
        }

        /// <summary>Creates a detached binary OpenPGP signature over the supplied data.</summary>
        /// <param name="data">The bytes to sign.</param>
        /// <returns>The encoded detached signature.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The secret key cannot be unlocked for signing.</exception>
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

        /// <summary>Verifies a detached binary OpenPGP signature against this public key.</summary>
        /// <param name="data">The bytes covered by the signature.</param>
        /// <param name="signature">The encoded detached signature to verify.</param>
        /// <returns><see langword="true"/> when any parsed signature is valid; otherwise, <see langword="false"/>.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> or <paramref name="signature"/> is <see langword="null"/>.</exception>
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

        /// <summary>Decrypts an OpenPGP message that targets this client key.</summary>
        /// <param name="ciphertext">The encoded OpenPGP ciphertext.</param>
        /// <returns>The decrypted literal data.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="ciphertext"/> is <see langword="null"/>.</exception>
        /// <exception cref="InvalidDataException">The input is not a usable OpenPGP encrypted message.</exception>
        /// <exception cref="InvalidOperationException">The secret key cannot be unlocked for decryption.</exception>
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

        /// <summary>Generates an RSA key pair with the requested size.</summary>
        /// <param name="keySize">The RSA modulus size in bits.</param>
        /// <param name="random">The secure random source used for key generation.</param>
        /// <returns>The generated asymmetric key pair.</returns>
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

        /// <summary>Reads all detached signatures from an encoded signature packet stream.</summary>
        /// <param name="signature">The encoded signature packets.</param>
        /// <returns>Every parsed signature in the input.</returns>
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

        /// <summary>Reads literal data from a decrypted OpenPGP stream, decompressing it when needed.</summary>
        /// <param name="clear">The decrypted OpenPGP object stream.</param>
        /// <returns>The literal data bytes.</returns>
        /// <exception cref="InvalidDataException">The stream does not contain a literal data packet.</exception>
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
