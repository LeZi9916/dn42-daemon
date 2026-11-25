using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Tests.TestSupport;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for gpg service.
    /// </summary>
    public sealed class GpgServiceTests : IClassFixture<GpgTestEnvironment>
    {
        /// <summary>
        /// Stores the _environment value used by tests.
        /// </summary>
        private readonly GpgTestEnvironment _environment;

        /// <summary>
        /// Initializes a new instance of the GpgServiceTests class.
        /// </summary>
        /// <param name="environment">The environment.</param>
        public GpgServiceTests(GpgTestEnvironment environment)
        {
            _environment = environment;
        }

        /// <summary>
        /// Get fingerprint and export public key.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task GetFingerprintAndExportPublicKey()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var fingerprint = await _environment.Service.GetFingerprintAsync(null, CancellationToken.None);
            Assert.True(fingerprint.Success, fingerprint.Failure.ToString());
            Assert.Equal(_environment.Fingerprint, fingerprint.Fingerprint);

            var export = await _environment.Service.ExportPublicKeyAsync(
                _environment.Fingerprint,
                CancellationToken.None);

            Assert.True(export.Success, export.Failure.ToString());
            Assert.Contains(
                "-----BEGIN PGP PUBLIC KEY BLOCK-----",
                System.Text.Encoding.UTF8.GetString(export.Data),
                StringComparison.Ordinal);
        }

        /// <summary>
        /// Sign detached then verify returns signing fingerprint.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SignDetachedThenVerifyReturnsSigningFingerprint()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var data = System.Text.Encoding.UTF8.GetBytes("dn42-daemon canonical handshake\npayload\n");

            var signature = await _environment.Service.SignDetachedAsync(
                data,
                _environment.Fingerprint,
                CancellationToken.None);

            Assert.True(signature.Success, signature.Failure.ToString());
            Assert.NotEmpty(signature.Data);
            Assert.Equal(_environment.Fingerprint, signature.SigningFingerprint);

            var verified = await _environment.Service.VerifyDetachedAsync(
                data,
                signature.Data,
                _environment.Fingerprint,
                CancellationToken.None);

            Assert.True(verified.Success, verified.Failure.ToString());
            Assert.Equal(_environment.Fingerprint, verified.SigningFingerprint);

            var tampered = (byte[])data.Clone();
            tampered[0] ^= 0xFF;

            var tamperedResult = await _environment.Service.VerifyDetachedAsync(
                tampered,
                signature.Data,
                _environment.Fingerprint,
                CancellationToken.None);

            Assert.False(tamperedResult.Success);
            Assert.Equal(GpgFailureReason.VerificationFailed, tamperedResult.Failure);
        }

        /// <summary>
        /// Verify detached rejects wrong expected fingerprint.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task VerifyDetachedRejectsWrongExpectedFingerprint()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var data = System.Text.Encoding.UTF8.GetBytes("fingerprint binding");
            var signature = await _environment.Service.SignDetachedAsync(
                data,
                _environment.Fingerprint,
                CancellationToken.None);

            Assert.True(signature.Success, signature.Failure.ToString());

            var result = await _environment.Service.VerifyDetachedAsync(
                data,
                signature.Data,
                new string('A', 40),
                CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(GpgFailureReason.FingerprintMismatch, result.Failure);
        }

        /// <summary>
        /// Decrypt requires decryption okay and good mdc.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DecryptRequiresDecryptionOkayAndGoodMdc()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var plaintext = System.Text.Encoding.UTF8.GetBytes("{\"sessionKey\":\"secret\"}");
            var ciphertext = _environment.Encrypt(plaintext);

            var decrypted = await _environment.Service.DecryptAsync(ciphertext, CancellationToken.None);

            Assert.True(decrypted.Success, decrypted.Failure.ToString());
            Assert.Equal(plaintext, decrypted.Data);
        }

        /// <summary>
        /// Decrypt rejects tampered ciphertext.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DecryptRejectsTamperedCiphertext()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var ciphertext = _environment.Encrypt(System.Text.Encoding.UTF8.GetBytes("payload"));
            ciphertext[^1] ^= 0xFF;

            var decrypted = await _environment.Service.DecryptAsync(ciphertext, CancellationToken.None);

            Assert.False(decrypted.Success);
            Assert.True(
                decrypted.Failure is GpgFailureReason.IntegrityCheckFailed
                    or GpgFailureReason.DecryptionFailed
                    or GpgFailureReason.ProcessFailed,
                decrypted.Failure.ToString());
        }

        /// <summary>
        /// Decrypt rejects garbage and empty input.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DecryptRejectsGarbageAndEmptyInput()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var empty = await _environment.Service.DecryptAsync([], CancellationToken.None);
            Assert.False(empty.Success);
            Assert.Equal(GpgFailureReason.InvalidArguments, empty.Failure);

            var garbage = await _environment.Service.DecryptAsync(
                System.Text.Encoding.UTF8.GetBytes("not an openpgp message"),
                CancellationToken.None);

            Assert.False(garbage.Success);
        }

        /// <summary>
        /// Get fingerprint rejects option like key spec.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task GetFingerprintRejectsOptionLikeKeySpec()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var result = await _environment.Service.GetFingerprintAsync("--version", CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(GpgFailureReason.InvalidArguments, result.Failure);
        }

        /// <summary>
        /// Decrypt honors output limit.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DecryptHonorsOutputLimit()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var service = new GpgService(
                _environment.Runner,
                new GpgOptions
                {
                    HomeDirectory = _environment.HomeDirectory,
                    Timeout = _environment.Timeout,
                    MaxDecryptedBytes = 4
                });

            var ciphertext = _environment.Encrypt(
                System.Text.Encoding.UTF8.GetBytes("longer than four bytes"));

            var decrypted = await service.DecryptAsync(ciphertext, CancellationToken.None);

            Assert.False(decrypted.Success);
            Assert.True(
                decrypted.Failure is GpgFailureReason.OutputTooLarge
                    or GpgFailureReason.ProcessFailed
                    or GpgFailureReason.DecryptionFailed,
                decrypted.Failure.ToString());
        }

        /// <summary>
        /// Missing binary reports tool unavailable.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task MissingBinaryReportsToolUnavailable()
        {
            Assert.SkipUnless(_environment.Available, "gpg is not available in this environment.");

            var service = new GpgService(
                new ExternalProcessRunner(),
                new GpgOptions
                {
                    BinaryPath = "dn42-no-such-gpg-binary",
                    HomeDirectory = _environment.HomeDirectory,
                    Timeout = TimeSpan.FromSeconds(5)
                });

            var result = await service.GetFingerprintAsync(null, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(GpgFailureReason.ToolUnavailable, result.Failure);
        }
    }
}
