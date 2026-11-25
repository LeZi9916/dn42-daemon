using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Ssh;
using Dn42Daemon.Security.Tests.TestSupport;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for ssh keygen service.
    /// </summary>
    public sealed class SshKeygenServiceTests : IClassFixture<SshTestEnvironment>
    {
        /// <summary>
        /// Stores the _environment value used by tests.
        /// </summary>
        private readonly SshTestEnvironment _environment;

        /// <summary>
        /// Initializes a new instance of the SshKeygenServiceTests class.
        /// </summary>
        /// <param name="environment">The environment.</param>
        public SshKeygenServiceTests(SshTestEnvironment environment)
        {
            _environment = environment;
        }

        /// <summary>
        /// Sign then verify succeeds.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SignThenVerifySucceeds()
        {
            Assert.SkipUnless(_environment.Available, "ssh-keygen is not available in this environment.");

            var data = Encoding.UTF8.GetBytes("dn42-daemon ssh handshake\npayload\n");
            var signature = await _environment.Service.SignDetachedAsync(
                _environment.PrivateKeyPath,
                "dn42-daemon",
                data,
                CancellationToken.None);

            Assert.True(signature.Success, signature.Failure.ToString());
            Assert.NotEmpty(signature.Signature);

            var allowedSigners = "alice " + _environment.PublicKey + "\n";

            var verified = await _environment.Service.VerifyDetachedAsync(
                allowedSigners,
                "alice",
                "dn42-daemon",
                data,
                signature.Signature,
                _environment.Fingerprint,
                CancellationToken.None);

            Assert.True(verified.Success, verified.Failure.ToString());
            Assert.Equal(_environment.Fingerprint, verified.Fingerprint);
        }

        /// <summary>
        /// Verify rejects tampered data.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task VerifyRejectsTamperedData()
        {
            Assert.SkipUnless(_environment.Available, "ssh-keygen is not available in this environment.");

            var data = Encoding.UTF8.GetBytes("signed data");
            var signature = await SignAsync(data);
            var tampered = Encoding.UTF8.GetBytes("signed datA");

            var result = await _environment.Service.VerifyDetachedAsync(
                "alice " + _environment.PublicKey + "\n",
                "alice",
                "dn42-daemon",
                tampered,
                signature,
                _environment.Fingerprint,
                CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SshFailureReason.VerificationFailed, result.Failure);
        }

        /// <summary>
        /// Verify rejects wrong principal or namespace.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task VerifyRejectsWrongPrincipalOrNamespace()
        {
            Assert.SkipUnless(_environment.Available, "ssh-keygen is not available in this environment.");

            var data = Encoding.UTF8.GetBytes("signed data");
            var signature = await SignAsync(data);
            var allowedSigners = "alice " + _environment.PublicKey + "\n";

            var wrongPrincipal = await _environment.Service.VerifyDetachedAsync(
                allowedSigners,
                "bob",
                "dn42-daemon",
                data,
                signature,
                null,
                CancellationToken.None);

            Assert.False(wrongPrincipal.Success);
            Assert.Equal(SshFailureReason.VerificationFailed, wrongPrincipal.Failure);

            var wrongNamespace = await _environment.Service.VerifyDetachedAsync(
                allowedSigners,
                "alice",
                "other-namespace",
                data,
                signature,
                null,
                CancellationToken.None);

            Assert.False(wrongNamespace.Success);
            Assert.Equal(SshFailureReason.VerificationFailed, wrongNamespace.Failure);
        }

        /// <summary>
        /// Verify rejects wrong expected fingerprint.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task VerifyRejectsWrongExpectedFingerprint()
        {
            Assert.SkipUnless(_environment.Available, "ssh-keygen is not available in this environment.");

            var data = Encoding.UTF8.GetBytes("signed data");
            var signature = await SignAsync(data);

            var result = await _environment.Service.VerifyDetachedAsync(
                "alice " + _environment.PublicKey + "\n",
                "alice",
                "dn42-daemon",
                data,
                signature,
                "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
                CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SshFailureReason.FingerprintMismatch, result.Failure);
        }

        /// <summary>
        /// Invalid inputs are rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task InvalidInputsAreRejected()
        {
            Assert.SkipUnless(_environment.Available, "ssh-keygen is not available in this environment.");

            var emptyAllowedSigners = await _environment.Service.VerifyDetachedAsync(
                string.Empty,
                "alice",
                "dn42-daemon",
                [1, 2, 3],
                [4, 5, 6],
                null,
                CancellationToken.None);

            Assert.Equal(SshFailureReason.InvalidArguments, emptyAllowedSigners.Failure);

            var emptySignature = await _environment.Service.VerifyDetachedAsync(
                "alice " + _environment.PublicKey + "\n",
                "alice",
                "dn42-daemon",
                [1, 2, 3],
                [],
                null,
                CancellationToken.None);

            Assert.Equal(SshFailureReason.VerificationFailed, emptySignature.Failure);

            var missingKey = await _environment.Service.SignDetachedAsync(
                System.IO.Path.Combine(_environment.PrivateKeyPath, "does-not-exist"),
                "dn42-daemon",
                [1, 2, 3],
                CancellationToken.None);

            Assert.Equal(SshFailureReason.InvalidArguments, missingKey.Failure);

            var unsafeNamespace = await _environment.Service.VerifyDetachedAsync(
                "alice " + _environment.PublicKey + "\n",
                "alice",
                "bad\nnamespace",
                [1, 2, 3],
                [4, 5, 6],
                null,
                CancellationToken.None);

            Assert.Equal(SshFailureReason.InvalidArguments, unsafeNamespace.Failure);
        }

        /// <summary>
        /// Missing binary reports tool unavailable.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task MissingBinaryReportsToolUnavailable()
        {
            Assert.SkipUnless(_environment.Available, "ssh-keygen is not available in this environment.");

            var service = new SshKeygenService(
                new ExternalProcessRunner(),
                new SshKeygenOptions
                {
                    BinaryPath = "dn42-no-such-ssh-keygen",
                    Timeout = TimeSpan.FromSeconds(5)
                });

            var result = await service.VerifyDetachedAsync(
                "alice " + _environment.PublicKey + "\n",
                "alice",
                "dn42-daemon",
                [1, 2, 3],
                [4, 5, 6],
                null,
                CancellationToken.None);

            Assert.Equal(SshFailureReason.ToolUnavailable, result.Failure);
        }

        /// <summary>
        /// Performs sign async.
        /// </summary>
        /// <param name="data">The data.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        private async Task<byte[]> SignAsync(byte[] data)
        {
            var signature = await _environment.Service.SignDetachedAsync(
                _environment.PrivateKeyPath,
                "dn42-daemon",
                data,
                CancellationToken.None);

            Assert.True(signature.Success, signature.Failure.ToString());
            return signature.Signature;
        }
    }
}
