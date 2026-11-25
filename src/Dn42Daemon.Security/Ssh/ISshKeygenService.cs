namespace Dn42Daemon.Security.Ssh
{
    /// <summary>
    /// Reason why an ssh-keygen operation did not produce a usable result.
    /// </summary>
    public enum SshFailureReason
    {
        /// <summary>No failure occurred.</summary>
        None = 0,
        /// <summary>The ssh-keygen executable could not be started.</summary>
        ToolUnavailable = 1,
        /// <summary>The ssh-keygen operation exceeded its configured timeout.</summary>
        TimedOut = 2,
        /// <summary>The ssh-keygen process failed without a more specific status.</summary>
        ProcessFailed = 3,
        /// <summary>One or more operation arguments were invalid.</summary>
        InvalidArguments = 4,
        /// <summary>The ssh-keygen output was missing or malformed.</summary>
        InvalidOutput = 5,
        /// <summary>The detached signature could not be verified.</summary>
        VerificationFailed = 6,
        /// <summary>The signer fingerprint did not match the expected fingerprint.</summary>
        FingerprintMismatch = 7,
        /// <summary>The detached signature could not be created.</summary>
        SigningFailed = 8
    }

    /// <summary>
    /// Result of an SSH signature verification.
    /// </summary>
    public sealed class SshVerifyResult
    {
        /// <summary>Gets a value indicating whether verification succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets the signer fingerprint reported by ssh-keygen when it could be parsed.
        /// </summary>
        public string? Fingerprint { get; init; }

        /// <summary>Gets the reason verification failed.</summary>
        public SshFailureReason Failure { get; init; }

        /// <summary>Creates a successful verification result.</summary>
        /// <param name="fingerprint">The signer fingerprint reported by ssh-keygen.</param>
        /// <returns>A successful verification result.</returns>
        public static SshVerifyResult Valid(string? fingerprint)
        {
            return new SshVerifyResult
            {
                Success = true,
                Fingerprint = fingerprint,
                Failure = SshFailureReason.None
            };
        }

        /// <summary>Creates a failed verification result.</summary>
        /// <param name="failure">The reason verification failed.</param>
        /// <returns>A failed verification result.</returns>
        public static SshVerifyResult Failed(SshFailureReason failure)
        {
            return new SshVerifyResult
            {
                Success = false,
                Failure = failure
            };
        }
    }

    /// <summary>
    /// Result of an SSH signature creation.
    /// </summary>
    public sealed class SshSignResult
    {
        /// <summary>Gets a value indicating whether signing succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the detached signature bytes.</summary>
        public byte[] Signature { get; init; } = [];

        /// <summary>Gets the reason signing failed.</summary>
        public SshFailureReason Failure { get; init; }

        /// <summary>Creates a successful signing result.</summary>
        /// <param name="signature">The detached signature bytes.</param>
        /// <returns>A successful signing result.</returns>
        public static SshSignResult Ok(byte[] signature)
        {
            return new SshSignResult
            {
                Success = true,
                Signature = signature,
                Failure = SshFailureReason.None
            };
        }

        /// <summary>Creates a failed signing result.</summary>
        /// <param name="failure">The reason signing failed.</param>
        /// <returns>A failed signing result.</returns>
        public static SshSignResult Failed(SshFailureReason failure)
        {
            return new SshSignResult
            {
                Success = false,
                Failure = failure
            };
        }
    }

    /// <summary>
    /// Configuration for the ssh-keygen wrapper.
    /// </summary>
    public sealed class SshKeygenOptions
    {
        /// <summary>Gets the ssh-keygen executable name or absolute path.</summary>
        public string BinaryPath { get; init; } = "ssh-keygen";

        /// <summary>Gets the per-command timeout.</summary>
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>Gets the optional root directory for temporary tool files.</summary>
        public string? TempRoot { get; init; }

        /// <summary>
        /// Gets the signature namespace used by the dn42-daemon protocol.
        /// </summary>
        public string DefaultNamespace { get; init; } = "dn42-daemon";
    }

    /// <summary>
    /// SSH signature primitives backed by the system ssh-keygen tool.
    /// </summary>
    public interface ISshKeygenService
    {
        /// <summary>
        /// Verifies a detached SSHSIG signature using in-memory allowed_signers content. The signed
        /// data is written to the tool's standard input.
        /// </summary>
        /// <param name="allowedSigners">The allowed_signers content supplied to ssh-keygen.</param>
        /// <param name="principal">The principal identity the signature must match.</param>
        /// <param name="namespaceName">The SSHSIG namespace to verify.</param>
        /// <param name="data">The signed bytes.</param>
        /// <param name="signature">The detached signature to verify.</param>
        /// <param name="expectedFingerprint">The optional expected signer fingerprint.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the verification result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> or <paramref name="signature"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<SshVerifyResult> VerifyDetachedAsync(
            string allowedSigners,
            string principal,
            string namespaceName,
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken);

        /// <summary>
        /// Verifies a detached SSHSIG signature using an existing allowed_signers file.
        /// </summary>
        /// <param name="allowedSignersPath">The path to the allowed_signers file.</param>
        /// <param name="principal">The principal identity the signature must match.</param>
        /// <param name="namespaceName">The SSHSIG namespace to verify.</param>
        /// <param name="data">The signed bytes.</param>
        /// <param name="signature">The detached signature to verify.</param>
        /// <param name="expectedFingerprint">The optional expected signer fingerprint.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the verification result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> or <paramref name="signature"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<SshVerifyResult> VerifyDetachedFileAsync(
            string allowedSignersPath,
            string principal,
            string namespaceName,
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken);

        /// <summary>
        /// Creates a detached SSHSIG signature. Intended for tests and client-side use; the daemon
        /// itself only verifies signatures.
        /// </summary>
        /// <param name="privateKeyPath">The path to the private key used for signing.</param>
        /// <param name="namespaceName">The SSHSIG namespace to include in the signature.</param>
        /// <param name="data">The bytes to sign.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the detached signature.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<SshSignResult> SignDetachedAsync(
            string privateKeyPath,
            string namespaceName,
            byte[] data,
            CancellationToken cancellationToken);
    }
}
