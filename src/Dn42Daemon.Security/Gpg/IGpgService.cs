namespace Dn42Daemon.Security.Gpg
{
    /// <summary>
    /// Reason why a GnuPG operation did not produce a usable result.
    /// </summary>
    public enum GpgFailureReason
    {
        /// <summary>No failure occurred.</summary>
        None = 0,
        /// <summary>The gpg executable could not be started.</summary>
        ToolUnavailable = 1,
        /// <summary>The gpg operation exceeded its configured timeout.</summary>
        TimedOut = 2,
        /// <summary>The gpg process failed without a more specific status.</summary>
        ProcessFailed = 3,
        /// <summary>One or more operation arguments were invalid.</summary>
        InvalidArguments = 4,
        /// <summary>The gpg output was missing or malformed.</summary>
        InvalidOutput = 5,
        /// <summary>No secret key was available for the operation.</summary>
        NoSecretKey = 6,
        /// <summary>The OpenPGP message could not be decrypted.</summary>
        DecryptionFailed = 7,
        /// <summary>The message integrity check failed.</summary>
        IntegrityCheckFailed = 8,
        /// <summary>The detached signature could not be created.</summary>
        SigningFailed = 9,
        /// <summary>The detached signature could not be verified.</summary>
        VerificationFailed = 10,
        /// <summary>The signing fingerprint did not match the expected fingerprint.</summary>
        FingerprintMismatch = 11,
        /// <summary>The gpg output exceeded the configured limit.</summary>
        OutputTooLarge = 12
    }

    /// <summary>
    /// Result of a fingerprint lookup.
    /// </summary>
    public sealed class GpgKeyResult
    {
        /// <summary>Gets a value indicating whether the fingerprint lookup succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the normalized fingerprint returned by gpg.</summary>
        public string Fingerprint { get; init; } = string.Empty;

        /// <summary>Gets the reason the lookup failed.</summary>
        public GpgFailureReason Failure { get; init; }

        /// <summary>Creates a successful fingerprint result.</summary>
        /// <param name="fingerprint">The normalized fingerprint that was found.</param>
        /// <returns>A successful fingerprint result.</returns>
        public static GpgKeyResult Found(string fingerprint)
        {
            return new GpgKeyResult
            {
                Success = true,
                Fingerprint = fingerprint,
                Failure = GpgFailureReason.None
            };
        }

        /// <summary>Creates a failed fingerprint result.</summary>
        /// <param name="failure">The reason the lookup failed.</param>
        /// <returns>A failed fingerprint result.</returns>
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
        /// <summary>Gets a value indicating whether the data operation succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the exported, decrypted, or signed data.</summary>
        public byte[] Data { get; init; } = [];

        /// <summary>
        /// Gets the signing key fingerprint reported by VALIDSIG when the data was signed.
        /// </summary>
        public string? SigningFingerprint { get; init; }

        /// <summary>Gets the reason the data operation failed.</summary>
        public GpgFailureReason Failure { get; init; }

        /// <summary>Creates a successful data result.</summary>
        /// <param name="data">The bytes produced by the operation.</param>
        /// <param name="signingFingerprint">The optional fingerprint of the signing key.</param>
        /// <returns>A successful data result.</returns>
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

        /// <summary>Creates a failed data result.</summary>
        /// <param name="failure">The reason the operation failed.</param>
        /// <returns>A failed data result with no data.</returns>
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
        /// <summary>Gets a value indicating whether signature verification succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets the fingerprint reported by VALIDSIG. For signatures made by a subkey this is the
        /// signing subkey fingerprint; the primary fingerprint is validated as well.
        /// </summary>
        public string SigningFingerprint { get; init; } = string.Empty;

        /// <summary>Gets the reason verification failed.</summary>
        public GpgFailureReason Failure { get; init; }

        /// <summary>Creates a successful verification result.</summary>
        /// <param name="signingFingerprint">The normalized signing key fingerprint.</param>
        /// <returns>A successful verification result.</returns>
        public static GpgVerifyResult Valid(string signingFingerprint)
        {
            return new GpgVerifyResult
            {
                Success = true,
                SigningFingerprint = signingFingerprint,
                Failure = GpgFailureReason.None
            };
        }

        /// <summary>Creates a failed verification result.</summary>
        /// <param name="failure">The reason verification failed.</param>
        /// <returns>A failed verification result.</returns>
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
        /// <param name="keySpec">The optional key selector to look up.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the fingerprint result.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<GpgKeyResult> GetFingerprintAsync(string? keySpec, CancellationToken cancellationToken);

        /// <summary>
        /// Exports an ASCII-armored public key.
        /// </summary>
        /// <param name="fingerprint">The fingerprint of the public key to export.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the exported key data.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<GpgDataResult> ExportPublicKeyAsync(string fingerprint, CancellationToken cancellationToken);

        /// <summary>
        /// Decrypts an OpenPGP message. The implementation must require DECRYPTION_OKAY and GOODMDC.
        /// </summary>
        /// <param name="ciphertext">The OpenPGP message to decrypt.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the decrypted data.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="ciphertext"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<GpgDataResult> DecryptAsync(byte[] ciphertext, CancellationToken cancellationToken);

        /// <summary>
        /// Creates a binary detached signature.
        /// </summary>
        /// <param name="data">The bytes to sign.</param>
        /// <param name="fingerprint">The fingerprint of the signing key.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the detached signature.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<GpgDataResult> SignDetachedAsync(byte[] data, string fingerprint, CancellationToken cancellationToken);

        /// <summary>
        /// Verifies a detached signature and returns the VALIDSIG fingerprint. When
        /// <paramref name="expectedFingerprint"/> is supplied, the signing and primary fingerprints are
        /// validated against it.
        /// </summary>
        /// <param name="data">The bytes covered by the signature.</param>
        /// <param name="signature">The detached signature to verify.</param>
        /// <param name="expectedFingerprint">The optional expected signing or primary fingerprint.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the verification result.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> or <paramref name="signature"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<GpgVerifyResult> VerifyDetachedAsync(
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken);
    }
}
