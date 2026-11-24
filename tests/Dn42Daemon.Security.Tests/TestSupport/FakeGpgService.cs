using Dn42Daemon.Security.Gpg;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    public sealed class FakeGpgService : IGpgService
    {
        public bool VerifySucceeds { get; set; } = true;

        public bool DecryptSucceeds { get; set; } = true;

        public bool SignSucceeds { get; set; } = true;

        public byte[] DecryptOutput { get; set; } = [];

        public byte[] Signature { get; set; } = [1, 2, 3, 4];

        public string SigningFingerprint { get; set; } = TestData.Fingerprint;

        public Action? VerifyCallback { get; set; }

        public int VerifyCallCount { get; private set; }

        public int DecryptCallCount { get; private set; }

        public int SignCallCount { get; private set; }

        public List<byte[]> VerifiedData { get; } = [];

        public List<byte[]> SignedData { get; } = [];

        public string? LastExpectedFingerprint { get; private set; }

        public Task<GpgKeyResult> GetFingerprintAsync(string? keySpec, CancellationToken cancellationToken)
        {
            return Task.FromResult(GpgKeyResult.Found(SigningFingerprint));
        }

        public Task<GpgDataResult> ExportPublicKeyAsync(string fingerprint, CancellationToken cancellationToken)
        {
            return Task.FromResult(GpgDataResult.Ok("-----BEGIN PGP PUBLIC KEY BLOCK-----\n"u8.ToArray()));
        }

        public Task<GpgDataResult> DecryptAsync(byte[] ciphertext, CancellationToken cancellationToken)
        {
            DecryptCallCount++;
            return Task.FromResult(
                DecryptSucceeds
                    ? GpgDataResult.Ok(DecryptOutput)
                    : GpgDataResult.Failed(GpgFailureReason.DecryptionFailed));
        }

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
