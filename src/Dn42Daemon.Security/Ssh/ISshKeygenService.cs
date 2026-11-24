namespace Dn42Daemon.Security.Ssh
{
    /// <summary>
    /// Reason why an ssh-keygen operation did not produce a usable result.
    /// </summary>
    public enum SshFailureReason
    {
        None = 0,
        ToolUnavailable = 1,
        TimedOut = 2,
        ProcessFailed = 3,
        InvalidArguments = 4,
        InvalidOutput = 5,
        VerificationFailed = 6,
        FingerprintMismatch = 7,
        SigningFailed = 8
    }

    /// <summary>
    /// Result of an SSH signature verification.
    /// </summary>
    public sealed class SshVerifyResult
    {
        public bool Success { get; init; }

        /// <summary>
        /// Gets the signer fingerprint reported by ssh-keygen when it could be parsed.
        /// </summary>
        public string? Fingerprint { get; init; }

        public SshFailureReason Failure { get; init; }

        public static SshVerifyResult Valid(string? fingerprint)
        {
            return new SshVerifyResult
            {
                Success = true,
                Fingerprint = fingerprint,
                Failure = SshFailureReason.None
            };
        }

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
        public bool Success { get; init; }

        public byte[] Signature { get; init; } = [];

        public SshFailureReason Failure { get; init; }

        public static SshSignResult Ok(byte[] signature)
        {
            return new SshSignResult
            {
                Success = true,
                Signature = signature,
                Failure = SshFailureReason.None
            };
        }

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
        public string BinaryPath { get; init; } = "ssh-keygen";

        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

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
        Task<SshSignResult> SignDetachedAsync(
            string privateKeyPath,
            string namespaceName,
            byte[] data,
            CancellationToken cancellationToken);
    }
}
