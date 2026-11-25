using Dn42Daemon.Security.Gpg;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Provides the fake gpg service implementation used by tests.
    /// </summary>
    public sealed class FakeGpgService : IGpgService
    {
        /// <summary>
        /// Gets or sets the verify succeeds.
        /// </summary>
        public bool VerifySucceeds { get; set; } = true;

        /// <summary>
        /// Gets or sets the decrypt succeeds.
        /// </summary>
        public bool DecryptSucceeds { get; set; } = true;

        /// <summary>
        /// Gets or sets the sign succeeds.
        /// </summary>
        public bool SignSucceeds { get; set; } = true;

        /// <summary>
        /// Gets or sets the decrypt output.
        /// </summary>
        public byte[] DecryptOutput { get; set; } = [];

        /// <summary>
        /// Gets or sets the signature.
        /// </summary>
        public byte[] Signature { get; set; } = [1, 2, 3, 4];

        /// <summary>
        /// Gets or sets the signing fingerprint.
        /// </summary>
        public string SigningFingerprint { get; set; } = TestData.Fingerprint;

        /// <summary>
        /// Gets or sets the verify callback.
        /// </summary>
        public Action? VerifyCallback { get; set; }

        /// <summary>
        /// Gets or sets the verify call count.
        /// </summary>
        public int VerifyCallCount { get; private set; }

        /// <summary>
        /// Gets or sets the decrypt call count.
        /// </summary>
        public int DecryptCallCount { get; private set; }

        /// <summary>
        /// Gets or sets the sign call count.
        /// </summary>
        public int SignCallCount { get; private set; }

        /// <summary>
        /// Gets the verified data.
        /// </summary>
        public List<byte[]> VerifiedData { get; } = [];

        /// <summary>
        /// Gets the signed data.
        /// </summary>
        public List<byte[]> SignedData { get; } = [];

        /// <summary>
        /// Gets or sets the last expected fingerprint.
        /// </summary>
        public string? LastExpectedFingerprint { get; private set; }

        /// <summary>
        /// Gets fingerprint async.
        /// </summary>
        /// <param name="keySpec">The key spec.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<GpgKeyResult> GetFingerprintAsync(string? keySpec, CancellationToken cancellationToken)
        {
            return Task.FromResult(GpgKeyResult.Found(SigningFingerprint));
        }

        /// <summary>
        /// Performs export public key async.
        /// </summary>
        /// <param name="fingerprint">The fingerprint.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<GpgDataResult> ExportPublicKeyAsync(string fingerprint, CancellationToken cancellationToken)
        {
            return Task.FromResult(GpgDataResult.Ok("-----BEGIN PGP PUBLIC KEY BLOCK-----\n"u8.ToArray()));
        }

        /// <summary>
        /// Performs decrypt async.
        /// </summary>
        /// <param name="ciphertext">The ciphertext.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<GpgDataResult> DecryptAsync(byte[] ciphertext, CancellationToken cancellationToken)
        {
            DecryptCallCount++;
            return Task.FromResult(
                DecryptSucceeds
                    ? GpgDataResult.Ok(DecryptOutput)
                    : GpgDataResult.Failed(GpgFailureReason.DecryptionFailed));
        }

        /// <summary>
        /// Performs sign detached async.
        /// </summary>
        /// <param name="data">The data.</param>
        /// <param name="fingerprint">The fingerprint.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<GpgDataResult> SignDetachedAsync(
            byte[] data,
            string fingerprint,
            CancellationToken cancellationToken)
        {
            SignCallCount++;
            SignedData.Add(data);
            return Task.FromResult(
                SignSucceeds
                    ? GpgDataResult.Ok(Signature)
                    : GpgDataResult.Failed(GpgFailureReason.SigningFailed));
        }

        /// <summary>
        /// Performs verify detached async.
        /// </summary>
        /// <param name="data">The data.</param>
        /// <param name="signature">The signature.</param>
        /// <param name="expectedFingerprint">The expected fingerprint.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<GpgVerifyResult> VerifyDetachedAsync(
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken)
        {
            VerifyCallCount++;
            VerifiedData.Add(data);
            LastExpectedFingerprint = expectedFingerprint;
            VerifyCallback?.Invoke();
            return Task.FromResult(
                VerifySucceeds
                    ? GpgVerifyResult.Valid(SigningFingerprint)
                    : GpgVerifyResult.Failed(GpgFailureReason.VerificationFailed));
        }
    }
}
