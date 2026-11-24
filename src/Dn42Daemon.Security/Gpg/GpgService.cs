using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Internal;
using Dn42Daemon.Security.Processes;

namespace Dn42Daemon.Security.Gpg
{
    /// <summary>
    /// GnuPG process wrapper. Every invocation uses the configured dedicated GNUPGHOME through
    /// --homedir, passes arguments through the process argument list (never a shell) and consumes
    /// machine-readable status lines from --status-fd 2.
    /// </summary>
    public sealed class GpgService : IGpgService
    {
        private readonly IExternalProcessRunner _runner;
        private readonly GpgOptions _options;

        public GpgService(IExternalProcessRunner runner, GpgOptions options)
        {
            ArgumentNullException.ThrowIfNull(runner);
            ArgumentNullException.ThrowIfNull(options);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.BinaryPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(options.HomeDirectory);

            if (options.Timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Gpg timeout must be positive.");
            }

            if (options.MaxDecryptedBytes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Gpg output limit must be positive.");
            }

            _runner = runner;
            _options = options;
            SecureFile.CreateOwnerOnlyDirectory(options.HomeDirectory);
        }

        public async Task<GpgKeyResult> GetFingerprintAsync(string? keySpec, CancellationToken cancellationToken)
        {
            var arguments = CreateBaseArguments();
            arguments.Add("--with-colons");
            arguments.Add("--fingerprint");

            if (!string.IsNullOrWhiteSpace(keySpec))
            {
                var trimmed = keySpec.Trim();
                if (!IsSafeArgument(trimmed))
                {
                    return GpgKeyResult.Failed(GpgFailureReason.InvalidArguments);
                }

                arguments.Add(trimmed);
            }

            var result = await _runner.RunAsync(
                _options.BinaryPath,
                arguments,
                null,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            if (!result.Succeeded)
            {
                return GpgKeyResult.Failed(MapProcessFailure(result));
            }

            if (result.OutputTruncated)
            {
                return GpgKeyResult.Failed(GpgFailureReason.InvalidOutput);
            }

            foreach (var rawLine in result.GetStandardOutputText().Split('\n'))
            {
                var line = rawLine.TrimEnd('\r');
                if (!line.StartsWith("fpr:", StringComparison.Ordinal))
                {
                    continue;
                }

                var fields = line.Split(':');
                if (fields.Length > 9 &&
                    FingerprintText.TryNormalizeOpenPgpFingerprint(fields[9], out var fingerprint))
                {
                    return GpgKeyResult.Found(fingerprint);
                }
            }

            return GpgKeyResult.Failed(GpgFailureReason.InvalidOutput);
        }

        public async Task<GpgDataResult> ExportPublicKeyAsync(
            string fingerprint,
            CancellationToken cancellationToken)
        {
            if (!FingerprintText.TryNormalizeOpenPgpFingerprint(fingerprint, out var normalized))
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidArguments);
            }

            var arguments = CreateBaseArguments();
            arguments.Add("--armor");
            arguments.Add("--export");
            arguments.Add(normalized);

            var result = await _runner.RunAsync(
                _options.BinaryPath,
                arguments,
                null,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            if (!result.Succeeded)
            {
                return GpgDataResult.Failed(MapProcessFailure(result));
            }

            if (result.OutputTruncated)
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
            }

            if (result.StandardOutput.Length == 0)
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
            }

            var text = result.GetStandardOutputText();
            if (!text.Contains("-----BEGIN PGP PUBLIC KEY BLOCK-----", StringComparison.Ordinal))
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
            }

            return GpgDataResult.Ok(result.StandardOutput);
        }

        public async Task<GpgDataResult> DecryptAsync(byte[] ciphertext, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(ciphertext);
            if (ciphertext.Length == 0)
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidArguments);
            }

            using var workspace = TempWorkspace.Create(_options.TempRoot);
            var inputPath = workspace.WriteFile("ciphertext.pgp", ciphertext);
            var outputPath = workspace.GetPath("plaintext.bin");

            var arguments = CreateBaseArguments();
            arguments.Add("--yes");
            arguments.Add("--max-output");
            arguments.Add(_options.MaxDecryptedBytes.ToString(System.Globalization.CultureInfo.InvariantCulture));
            arguments.Add("--output");
            arguments.Add(outputPath);
            arguments.Add("--decrypt");
            arguments.Add(inputPath);

            var result = await _runner.RunAsync(
                _options.BinaryPath,
                arguments,
                null,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            var status = GpgStatus.Parse(result.StandardError);

            if (!result.Started)
            {
                return GpgDataResult.Failed(GpgFailureReason.ToolUnavailable);
            }

            if (result.TimedOut)
            {
                return GpgDataResult.Failed(GpgFailureReason.TimedOut);
            }

            if (result.OutputTruncated)
            {
                return GpgDataResult.Failed(GpgFailureReason.ProcessFailed);
            }

            if (status.Contains("BADMDC"))
            {
                return GpgDataResult.Failed(GpgFailureReason.IntegrityCheckFailed);
            }

            if (status.Contains("DECRYPTION_FAILED") ||
                status.Contains("NO_SECKEY") ||
                status.Contains("NODATA") ||
                status.Contains("FAILURE"))
            {
                return GpgDataResult.Failed(GpgFailureReason.DecryptionFailed);
            }

            if (!result.Succeeded)
            {
                return GpgDataResult.Failed(GpgFailureReason.ProcessFailed);
            }

            if (!status.Contains("DECRYPTION_OKAY"))
            {
                return GpgDataResult.Failed(GpgFailureReason.DecryptionFailed);
            }

            if (!status.Contains("GOODMDC"))
            {
                return GpgDataResult.Failed(GpgFailureReason.IntegrityCheckFailed);
            }

            try
            {
                var outputInfo = new FileInfo(outputPath);
                if (!outputInfo.Exists)
                {
                    return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
                }

                if (outputInfo.Length > _options.MaxDecryptedBytes)
                {
                    return GpgDataResult.Failed(GpgFailureReason.OutputTooLarge);
                }

                var plaintext = File.ReadAllBytes(outputPath);
                var signingFingerprint = NormalizeOptionalFingerprint(status.FirstToken("VALIDSIG", 1));
                return GpgDataResult.Ok(plaintext, signingFingerprint);
            }
            catch (IOException)
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
            }
            catch (UnauthorizedAccessException)
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
            }
        }

        public async Task<GpgDataResult> SignDetachedAsync(
            byte[] data,
            string fingerprint,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(data);
            if (!FingerprintText.TryNormalizeOpenPgpFingerprint(fingerprint, out var normalized))
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidArguments);
            }

            using var workspace = TempWorkspace.Create(_options.TempRoot);
            var dataPath = workspace.WriteFile("data.bin", data);
            var signaturePath = workspace.GetPath("signature.sig");

            var arguments = CreateBaseArguments();
            arguments.Add("--yes");
            arguments.Add("--local-user");
            arguments.Add(normalized);
            arguments.Add("--detach-sign");
            arguments.Add("--output");
            arguments.Add(signaturePath);
            arguments.Add(dataPath);

            var result = await _runner.RunAsync(
                _options.BinaryPath,
                arguments,
                null,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            var status = GpgStatus.Parse(result.StandardError);

            if (!result.Started)
            {
                return GpgDataResult.Failed(GpgFailureReason.ToolUnavailable);
            }

            if (result.TimedOut)
            {
                return GpgDataResult.Failed(GpgFailureReason.TimedOut);
            }

            if (result.OutputTruncated)
            {
                return GpgDataResult.Failed(GpgFailureReason.ProcessFailed);
            }

            if (status.Contains("NO_SECKEY"))
            {
                return GpgDataResult.Failed(GpgFailureReason.NoSecretKey);
            }

            if (!result.Succeeded || !status.Contains("SIG_CREATED"))
            {
                return GpgDataResult.Failed(GpgFailureReason.SigningFailed);
            }

            try
            {
                var signature = File.ReadAllBytes(signaturePath);
                if (signature.Length == 0)
                {
                    return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
                }

                var signingFingerprint = NormalizeOptionalFingerprint(status.FirstToken("SIG_CREATED", 6));
                return GpgDataResult.Ok(signature, signingFingerprint);
            }
            catch (IOException)
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
            }
            catch (UnauthorizedAccessException)
            {
                return GpgDataResult.Failed(GpgFailureReason.InvalidOutput);
            }
        }

        public async Task<GpgVerifyResult> VerifyDetachedAsync(
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(signature);

            var expected = string.Empty;
            if (!string.IsNullOrWhiteSpace(expectedFingerprint) &&
                !FingerprintText.TryNormalizeOpenPgpFingerprint(expectedFingerprint, out expected))
            {
                return GpgVerifyResult.Failed(GpgFailureReason.InvalidArguments);
            }

            if (signature.Length == 0)
            {
                return GpgVerifyResult.Failed(GpgFailureReason.VerificationFailed);
            }

            using var workspace = TempWorkspace.Create(_options.TempRoot);
            var dataPath = workspace.WriteFile("data.bin", data);
            var signaturePath = workspace.WriteFile("signature.sig", signature);

            var arguments = CreateBaseArguments();
            arguments.Add("--verify");
            arguments.Add(signaturePath);
            arguments.Add(dataPath);

            var result = await _runner.RunAsync(
                _options.BinaryPath,
                arguments,
                null,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            var status = GpgStatus.Parse(result.StandardError);

            if (!result.Started)
            {
                return GpgVerifyResult.Failed(GpgFailureReason.ToolUnavailable);
            }

            if (result.TimedOut)
            {
                return GpgVerifyResult.Failed(GpgFailureReason.TimedOut);
            }

            if (result.OutputTruncated)
            {
                return GpgVerifyResult.Failed(GpgFailureReason.ProcessFailed);
            }

            if (status.Contains("BADSIG") ||
                status.Contains("ERRSIG") ||
                status.Contains("NO_PUBKEY") ||
                status.Contains("EXPKEYSIG") ||
                status.Contains("REVKEYSIG"))
            {
                return GpgVerifyResult.Failed(GpgFailureReason.VerificationFailed);
            }

            if (!result.Succeeded || !status.Contains("GOODSIG") || !status.Contains("VALIDSIG"))
            {
                return GpgVerifyResult.Failed(GpgFailureReason.VerificationFailed);
            }

            var signingFingerprint = NormalizeOptionalFingerprint(status.FirstToken("VALIDSIG", 1));
            var primaryFingerprint = NormalizeOptionalFingerprint(status.LastToken("VALIDSIG"));

            if (signingFingerprint is null)
            {
                return GpgVerifyResult.Failed(GpgFailureReason.InvalidOutput);
            }

            if (expected.Length > 0 &&
                !FingerprintText.FingerprintsEqual(expected, signingFingerprint) &&
                !FingerprintText.FingerprintsEqual(expected, primaryFingerprint))
            {
                return GpgVerifyResult.Failed(GpgFailureReason.FingerprintMismatch);
            }

            return GpgVerifyResult.Valid(signingFingerprint);
        }

        private List<string> CreateBaseArguments()
        {
            return
            [
                "--homedir",
                _options.HomeDirectory,
                "--batch",
                "--no-tty",
                "--no-options",
                "--status-fd",
                "2"
            ];
        }

        private static GpgFailureReason MapProcessFailure(ExternalProcessResult result)
        {
            if (!result.Started)
            {
                return GpgFailureReason.ToolUnavailable;
            }

            if (result.TimedOut)
            {
                return GpgFailureReason.TimedOut;
            }

            return GpgFailureReason.ProcessFailed;
        }

        private static string? NormalizeOptionalFingerprint(string? value)
        {
            return FingerprintText.TryNormalizeOpenPgpFingerprint(value, out var normalized)
                ? normalized
                : null;
        }

        private static bool IsSafeArgument(string value)
        {
            if (string.IsNullOrEmpty(value) ||
                value.Length > 256 ||
                value.StartsWith('-') ||
                value.Contains('\0', StringComparison.Ordinal) ||
                value.Contains('\r', StringComparison.Ordinal) ||
                value.Contains('\n', StringComparison.Ordinal))
            {
                return false;
            }

            return true;
        }
    }
}
