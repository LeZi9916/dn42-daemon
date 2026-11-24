using Dn42Daemon.Security.Processes;
using System.Text;

namespace Dn42Daemon.Security.Gpg
{
    public sealed class NodeKeyMaterial
    {
        public required string Fingerprint { get; init; }

        public required string PublicKeyArmored { get; init; }
    }

    public sealed class GpgKeyManager
    {
        private readonly IExternalProcessRunner _runner;
        private readonly GpgOptions _options;

        public GpgKeyManager(IExternalProcessRunner runner, GpgOptions options)
        {
            ArgumentNullException.ThrowIfNull(runner);
            ArgumentNullException.ThrowIfNull(options);
            _runner = runner;
            _options = options;
            Directory.CreateDirectory(_options.HomeDirectory);
        }

        public async Task<NodeKeyMaterial> EnsureNodeKeyAsync(
            string userId,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            var existing = await GetSecretFingerprintAsync(cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                await GenerateKeyAsync(userId, cancellationToken).ConfigureAwait(false);
                existing = await GetSecretFingerprintAsync(cancellationToken).ConfigureAwait(false)
                           ?? throw new InvalidOperationException("gpg did not create a node key.");
            }

            var publicKey = await ExportPublicKeyAsync(existing, cancellationToken).ConfigureAwait(false);
            return new NodeKeyMaterial
            {
                Fingerprint = existing,
                PublicKeyArmored = publicKey
            };
        }

        public async Task<string?> GetSecretFingerprintAsync(CancellationToken cancellationToken)
        {
            var result = await RunAsync(
                ["--with-colons", "--list-secret-keys"],
                null,
                cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return null;
            }

            var lines = result.GetStandardOutputText().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var sawSecret = false;
            foreach (var line in lines)
            {
                var fields = line.Split(':');
                if (fields.Length < 2)
                {
                    continue;
                }

                if (string.Equals(fields[0], "sec", StringComparison.Ordinal))
                {
                    sawSecret = true;
                    continue;
                }

                if (sawSecret && string.Equals(fields[0], "fpr", StringComparison.Ordinal) && fields.Length > 9)
                {
                    return fields[9].Trim().ToUpperInvariant();
                }
            }

            return null;
        }

        public async Task<string> ExportPublicKeyAsync(string fingerprint, CancellationToken cancellationToken)
        {
            var result = await RunAsync(
                ["--armor", "--export", fingerprint],
                null,
                cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded || result.StandardOutput.Length == 0)
            {
                throw new InvalidOperationException("Unable to export the node public key.");
            }

            return Encoding.ASCII.GetString(result.StandardOutput);
        }

        public async Task<string> ImportPublicKeyAsync(
            string armoredPublicKey,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(armoredPublicKey);
            var fingerprint = await GetPublicKeyFingerprintAsync(armoredPublicKey, cancellationToken).ConfigureAwait(false);
            var result = await RunAsync(
                ["--batch", "--import"],
                Encoding.UTF8.GetBytes(armoredPublicKey),
                cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("Unable to import the OpenPGP public key into GNUPGHOME.");
            }

            return fingerprint;
        }

        public async Task<string> GetPublicKeyFingerprintAsync(
            string armoredPublicKey,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(armoredPublicKey);
            var result = await RunAsync(
                ["--with-colons", "--import-options", "show-only", "--import"],
                Encoding.UTF8.GetBytes(armoredPublicKey),
                cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("Unable to read the OpenPGP public key.");
            }

            foreach (var line in result.GetStandardOutputText().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                var fields = line.Split(':');
                if (fields.Length > 9 && string.Equals(fields[0], "fpr", StringComparison.Ordinal))
                {
                    return fields[9].Trim().ToUpperInvariant();
                }
            }

            throw new InvalidOperationException("The input does not contain an OpenPGP public key.");
        }

        private async Task GenerateKeyAsync(string userId, CancellationToken cancellationToken)
        {
            var generate = await RunAsync(
                [
                    "--batch",
                    "--no-tty",
                    "--pinentry-mode", "loopback",
                    "--passphrase", string.Empty,
                    "--quick-generate-key", userId, "rsa4096", "sign", "5y"
                ],
                null,
                cancellationToken).ConfigureAwait(false);
            if (!generate.Succeeded)
            {
                throw new InvalidOperationException("Unable to generate the node signing key.");
            }

            var fingerprint = await GetSecretFingerprintAsync(cancellationToken).ConfigureAwait(false)
                              ?? throw new InvalidOperationException("Unable to read the generated node key fingerprint.");
            var addEncryption = await RunAsync(
                [
                    "--batch",
                    "--no-tty",
                    "--pinentry-mode", "loopback",
                    "--passphrase", string.Empty,
                    "--quick-add-key", fingerprint, "rsa4096", "encr", "5y"
                ],
                null,
                cancellationToken).ConfigureAwait(false);
            if (!addEncryption.Succeeded)
            {
                throw new InvalidOperationException("Unable to add the node encryption subkey.");
            }
        }

        private async Task<ExternalProcessResult> RunAsync(
            IReadOnlyList<string> arguments,
            ReadOnlyMemory<byte>? standardInput,
            CancellationToken cancellationToken)
        {
            var effective = new List<string>
            {
                "--homedir", _options.HomeDirectory,
                "--batch",
                "--no-tty"
            };
            effective.AddRange(arguments);
            return await _runner.RunAsync(
                _options.BinaryPath,
                effective,
                standardInput,
                _options.Timeout,
                null,
                cancellationToken).ConfigureAwait(false);
        }
    }
}
