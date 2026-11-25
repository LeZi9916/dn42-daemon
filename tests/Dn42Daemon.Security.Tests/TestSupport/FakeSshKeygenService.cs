using Dn42Daemon.Security.Ssh;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Provides the fake ssh keygen service implementation used by tests.
    /// </summary>
    public sealed class FakeSshKeygenService : ISshKeygenService
    {
        /// <summary>
        /// Gets or sets the verify succeeds.
        /// </summary>
        public bool VerifySucceeds { get; set; } = true;

        /// <summary>
        /// Gets or sets the sign succeeds.
        /// </summary>
        public bool SignSucceeds { get; set; } = true;

        /// <summary>
        /// Gets or sets the fingerprint.
        /// </summary>
        public string? Fingerprint { get; set; } = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

        /// <summary>
        /// Gets or sets the signature.
        /// </summary>
        public byte[] Signature { get; set; } = [9, 8, 7];

        /// <summary>
        /// Gets or sets the verify call count.
        /// </summary>
        public int VerifyCallCount { get; private set; }

        /// <summary>
        /// Gets or sets the last allowed signers.
        /// </summary>
        public string? LastAllowedSigners { get; private set; }

        /// <summary>
        /// Gets or sets the last principal.
        /// </summary>
        public string? LastPrincipal { get; private set; }

        /// <summary>
        /// Gets or sets the last namespace.
        /// </summary>
        public string? LastNamespace { get; private set; }

        /// <summary>
        /// Gets or sets the last expected fingerprint.
        /// </summary>
        public string? LastExpectedFingerprint { get; private set; }

        /// <summary>
        /// Gets or sets the last data.
        /// </summary>
        public byte[]? LastData { get; private set; }

        /// <summary>
        /// Performs verify detached async.
        /// </summary>
        /// <param name="allowedSigners">The allowed signers.</param>
        /// <param name="principal">The principal.</param>
        /// <param name="namespaceName">The namespace name.</param>
        /// <param name="data">The data.</param>
        /// <param name="signature">The signature.</param>
        /// <param name="expectedFingerprint">The expected fingerprint.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Performs verify detached file async.
        /// </summary>
        /// <param name="allowedSignersPath">The allowed signers path.</param>
        /// <param name="principal">The principal.</param>
        /// <param name="namespaceName">The namespace name.</param>
        /// <param name="data">The data.</param>
        /// <param name="signature">The signature.</param>
        /// <param name="expectedFingerprint">The expected fingerprint.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Performs sign detached async.
        /// </summary>
        /// <param name="privateKeyPath">The private key path.</param>
        /// <param name="namespaceName">The namespace name.</param>
        /// <param name="data">The data.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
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
