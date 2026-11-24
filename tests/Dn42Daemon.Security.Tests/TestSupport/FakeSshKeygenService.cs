using Dn42Daemon.Security.Ssh;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    public sealed class FakeSshKeygenService : ISshKeygenService
    {
        public bool VerifySucceeds { get; set; } = true;

        public bool SignSucceeds { get; set; } = true;

        public string? Fingerprint { get; set; } = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

        public byte[] Signature { get; set; } = [9, 8, 7];

        public int VerifyCallCount { get; private set; }

        public string? LastAllowedSigners { get; private set; }

        public string? LastPrincipal { get; private set; }

        public string? LastNamespace { get; private set; }

        public string? LastExpectedFingerprint { get; private set; }

        public byte[]? LastData { get; private set; }

        public Task<SshVerifyResult> VerifyDetachedAsync(
            string allowedSigners,
            string principal,
            string namespaceName,
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken)
        {
            VerifyCallCount++;
            LastAllowedSigners = allowedSigners;
            LastPrincipal = principal;
            LastNamespace = namespaceName;
            LastData = data;
            LastExpectedFingerprint = expectedFingerprint;

            return Task.FromResult(
                VerifySucceeds
                    ? SshVerifyResult.Valid(Fingerprint)
                    : SshVerifyResult.Failed(SshFailureReason.VerificationFailed));
        }

        public Task<SshVerifyResult> VerifyDetachedFileAsync(
            string allowedSignersPath,
            string principal,
            string namespaceName,
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken)
        {
            return VerifyDetachedAsync(
                "file:" + allowedSignersPath,
                principal,
                namespaceName,
                data,
                signature,
                expectedFingerprint,
                cancellationToken);
        }

        public Task<SshSignResult> SignDetachedAsync(
            string privateKeyPath,
            string namespaceName,
            byte[] data,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                SignSucceeds
                    ? SshSignResult.Ok(Signature)
                    : SshSignResult.Failed(SshFailureReason.SigningFailed));
        }
    }
}
