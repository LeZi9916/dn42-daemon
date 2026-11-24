using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Internal;
using Dn42Daemon.Security.Processes;

namespace Dn42Daemon.Security.Ssh
{
    /// <summary>
    /// ssh-keygen process wrapper for SSHSIG verification and signing. No shell is used, the signed
    /// data is provided on standard input for verification, and temporary files are owner-only on
    /// Unix.
    /// </summary>
    public sealed class SshKeygenService : ISshKeygenService
    {
        private readonly IExternalProcessRunner _runner;
        private readonly SshKeygenOptions _options;

        public SshKeygenService(IExternalProcessRunner runner, SshKeygenOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _options = options ?? new SshKeygenOptions();

            if (string.IsNullOrWhiteSpace(_options.BinaryPath))
            {
                throw new ArgumentException("ssh-keygen binary path must not be empty.", nameof(options));
            }

            if (_options.Timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "ssh-keygen timeout must be positive.");
            }

            _runner = runner;
        }

        public async Task<SshVerifyResult> VerifyDetachedAsync(
            string allowedSigners,
            string principal,
            string namespaceName,
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(allowedSigners))
            {
                return SshVerifyResult.Failed(SshFailureReason.InvalidArguments);
            }

            var normalizedAllowedSigners = allowedSigners.EndsWith('\n')
                ? allowedSigners
                : allowedSigners + "\n";

            using var workspace = TempWorkspace.Create(_options.TempRoot);
            var allowedSignersPath = workspace.WriteTextFile("allowed_signers", normalizedAllowedSigners);
            return await VerifyWithFilesAsync(
                allowedSignersPath,
                principal,
                namespaceName,
                data,
                signature,
                expectedFingerprint,
                workspace,
                cancellationToken).ConfigureAwait(false);
        }

        public async Task<SshVerifyResult> VerifyDetachedFileAsync(
            string allowedSignersPath,
            string principal,
            string namespaceName,
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(allowedSignersPath) || !File.Exists(allowedSignersPath))
            {
                return SshVerifyResult.Failed(SshFailureReason.InvalidArguments);
            }

            using var workspace = TempWorkspace.Create(_options.TempRoot);
            return await VerifyWithFilesAsync(
                allowedSignersPath,
                principal,
                namespaceName,
                data,
                signature,
                expectedFingerprint,
                workspace,
                cancellationToken).ConfigureAwait(false);
        }

        public async Task<SshSignResult> SignDetachedAsync(
            string privateKeyPath,
            string namespaceName,
            byte[] data,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(data);

            if (string.IsNullOrWhiteSpace(privateKeyPath) || !File.Exists(privateKeyPath))
            {
                return SshSignResult.Failed(SshFailureReason.InvalidArguments);
            }

            if (string.IsNullOrWhiteSpace(namespaceName))
            {
                return SshSignResult.Failed(SshFailureReason.InvalidArguments);
            }

            if (!IsSafeArgument(namespaceName))
            {
                return SshSignResult.Failed(SshFailureReason.InvalidArguments);
            }

            using var workspace = TempWorkspace.Create(_options.TempRoot);
            var dataPath = workspace.WriteFile("data.bin", data);
            var signaturePath = dataPath + ".sig";

            var arguments = new List<string>
            {
                "-Y",
                "sign",
                "-f",
                privateKeyPath,
                "-n",
                namespaceName,
                dataPath
            };

            var result = await _runner.RunAsync(
                _options.BinaryPath,
                arguments,
                null,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            if (!result.Started)
            {
                return SshSignResult.Failed(SshFailureReason.ToolUnavailable);
            }

            if (result.TimedOut)
            {
                return SshSignResult.Failed(SshFailureReason.TimedOut);
            }

            if (!result.Succeeded)
            {
                return SshSignResult.Failed(SshFailureReason.SigningFailed);
            }

            try
            {
                var signature = File.ReadAllBytes(signaturePath);
                if (signature.Length == 0)
                {
                    return SshSignResult.Failed(SshFailureReason.InvalidOutput);
                }

                return SshSignResult.Ok(signature);
            }
            catch (IOException)
            {
                return SshSignResult.Failed(SshFailureReason.InvalidOutput);
            }
            catch (UnauthorizedAccessException)
            {
                return SshSignResult.Failed(SshFailureReason.InvalidOutput);
            }
        }

        private async Task<SshVerifyResult> VerifyWithFilesAsync(
            string allowedSignersPath,
            string principal,
            string namespaceName,
            byte[] data,
            byte[] signature,
            string? expectedFingerprint,
            TempWorkspace workspace,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentNullException.ThrowIfNull(signature);

            if (string.IsNullOrWhiteSpace(principal) || string.IsNullOrWhiteSpace(namespaceName))
            {
                return SshVerifyResult.Failed(SshFailureReason.InvalidArguments);
            }

            if (!IsSafeArgument(principal) || !IsSafeArgument(namespaceName))
            {
                return SshVerifyResult.Failed(SshFailureReason.InvalidArguments);
            }

            if (signature.Length == 0)
            {
                return SshVerifyResult.Failed(SshFailureReason.VerificationFailed);
            }

            var signaturePath = workspace.WriteFile("signature.sig", signature);

            var arguments = new List<string>
            {
                "-Y",
                "verify",
                "-f",
                allowedSignersPath,
                "-I",
                principal,
                "-n",
                namespaceName,
                "-s",
                signaturePath
            };

            var result = await _runner.RunAsync(
                _options.BinaryPath,
                arguments,
                data,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            if (!result.Started)
            {
                return SshVerifyResult.Failed(SshFailureReason.ToolUnavailable);
            }

            if (result.TimedOut)
            {
                return SshVerifyResult.Failed(SshFailureReason.TimedOut);
            }

            if (!result.Succeeded)
            {
                return SshVerifyResult.Failed(SshFailureReason.VerificationFailed);
            }

            var output = result.GetStandardOutputText() + "\n" + result.StandardError;
            var fingerprint = FingerprintText.ExtractSshFingerprint(output);

            if (!string.IsNullOrWhiteSpace(expectedFingerprint) &&
                fingerprint is not null &&
                !FingerprintText.FingerprintsEqual(expectedFingerprint, fingerprint))
            {
                return SshVerifyResult.Failed(SshFailureReason.FingerprintMismatch);
            }

            return SshVerifyResult.Valid(fingerprint);
        }

        private static bool IsSafeArgument(string value)
        {
            if (string.IsNullOrEmpty(value) ||
                value.Length > 512 ||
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
