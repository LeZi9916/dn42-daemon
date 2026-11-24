namespace Dn42Daemon.Security.Gpg
{
    /// <summary>
    /// Reason why a GnuPG operation did not produce a usable result.
    /// </summary>
    public enum GpgFailureReason
    {
        None = 0,
        ToolUnavailable = 1,
        TimedOut = 2,
        ProcessFailed = 3,
        InvalidArguments = 4,
        InvalidOutput = 5,
        NoSecretKey = 6,
        DecryptionFailed = 7,
        IntegrityCheckFailed = 8,
        SigningFailed = 9,
        VerificationFailed = 10,
        FingerprintMismatch = 11,
        OutputTooLarge = 12
    }

    /// <summary>
    /// Result of a fingerprint lookup.
    /// </summary>
    public sealed class GpgKeyResult
    {
        public bool Success { get; init; }

        public string Fingerprint { get; init; } = string.Empty;

        public GpgFailureReason Failure { get; init; }

        public static GpgKeyResult Found(string fingerprint)
        {
            return new GpgKeyResult
            {
                Success = true,
                Fingerprint = fingerprint,
                Failure = GpgFailureReason.None
            };
        }

        public static GpgKeyResult Failed(GpgFailureReason failure)
        {
            return new GpgKeyResult
            {
                Success = false,
                Failure = failure
            };
        }
    }

    /// <summary>
    /// Result of an operation that produces data: export, decrypt or detached signature.
    /// </summary>
    public sealed class GpgDataResult
    {
        public bool Success { get; init; }

        public byte[] Data { get; init; } = [];

        /// <summary>
        /// Gets the signing key fingerprint reported by VALIDSIG when the data was signed.
        /// </summary>
        public string? SigningFingerprint { get; init; }

        public GpgFailureReason Failure { get; init; }

        public static GpgDataResult Ok(byte[] data, string? signingFingerprint = null)
        {
            return new GpgDataResult
            {
                Success = true,
                Data = data,
                SigningFingerprint = signingFingerprint,
                Failure = GpgFailureReason.None
            };
        }

        public static GpgDataResult Failed(GpgFailureReason failure)
        {
            return new GpgDataResult
            {
                Success = false,
                Failure = failure
            };
        }
    }

    /// <summary>
    /// Result of detached signature verification.
    /// </summary>
    public sealed class GpgVerifyResult
    {
        public bool Success { get; init; }

        /// <summary>
        /// Gets the fingerprint reported by VALIDSIG. For signatures made by a subkey this is the
        /// signing subkey fingerprint; the primary fingerprint is validated as well.
        /// </summary>
        public string SigningFingerprint { get; init; } = string.Empty;

        public GpgFailureReason Failure { get; init; }

        public static GpgVerifyResult Valid(string signingFingerprint)
        {
            return new GpgVerifyResult
            {
                Success = true,
                SigningFingerprint = signingFingerprint,
                Failure = GpgFailureReason.None
            };
        }

        public static GpgVerifyResult Failed(GpgFailureReason failure)
        {
            return new GpgVerifyResult
            {
                Success = false,
                Failure = failure
            };
        }
    }

    /// <summary>
    /// Configuration for the GnuPG process wrapper.
    /// </summary>
    public sealed class GpgOptions
    {
        /// <summary>
        /// Gets the gpg executable name or absolute path. Defaults to "gpg".
        /// </summary>
        public string BinaryPath { get; init; } = "gpg";

        /// <summary>
        /// Gets the dedicated GNUPGHOME directory passed via --homedir. Required.
        /// </summary>
        public required string HomeDirectory { get; init; }

        /// <summary>
        /// Gets the per-command timeout.
        /// </summary>
        public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Gets the maximum number of bytes accepted from a decrypted message. Combined with
        /// gpg --max-output this bounds memory and disk use for hostile input.
        /// </summary>
        public int MaxDecryptedBytes { get; init; } = 1_048_576;

        /// <summary>
        /// Gets an optional root directory for temporary tool files. Defaults to the system temp path.
        /// </summary>
        public string? TempRoot { get; init; }
    }

    /// <summary>
    /// Server-side GnuPG operations. Implementations must use a dedicated GNUPGHOME, never invoke a
    /// shell, and report failures through the result types instead of leaking process output.
    /// </summary>
    public interface IGpgService
    {
        /// <summary>
        /// Reads the fingerprint of a key in the daemon's keyring.
        /// </summary>
        Task<GpgKeyResult> GetFingerprintAsync(string? keySpec, CancellationToken cancellationToken);

        /// <summary>
        /// Exports an ASCII-armored public key.
        /// </summary>
        Task<GpgDataResult> ExportPublicKeyAsync(string fingerprint, CancellationToken cancellationToken);

        /// <summary>
        /// Decrypts an OpenPGP message. The implementation must require DECRYPTION_OKAY and GOODMDC.
        /// </summary>
        Task<GpgDataResult> DecryptAsync(byte[] ciphertext, CancellationToken cancellationToken);

        /// <summary>
        /// Creates a binary detached signature.
        /// </summary>
        Task<GpgDataResult> SignDetachedAsync(byte[] data, string fingerprint, CancellationToken cancellationToken);

        /// <summary>
        /// Verifies a detached signature and returns the VALIDSIG fingerprint. When
        /// <paramref name="expectedFingerprint"/> is supplied, the signing and primary fingerprints are
        /// validated against it.
        /// </summary>
        Task<GpgVerifyResult> VerifyDetachedAsync(
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken);
    }
}
