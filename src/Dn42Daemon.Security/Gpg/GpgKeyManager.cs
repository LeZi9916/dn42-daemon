using Dn42Daemon.Security.Processes;
using System.Text;

namespace Dn42Daemon.Security.Gpg
{
    /// <summary>
    /// Public identity material for the daemon node key.
    /// </summary>
    public sealed class NodeKeyMaterial
    {
        /// <summary>Gets the normalized fingerprint of the node key.</summary>
        public required string Fingerprint { get; init; }

        /// <summary>Gets the ASCII-armored node public key.</summary>
        public required string PublicKeyArmored { get; init; }
    }

    /// <summary>
    /// Creates and imports daemon node keys in a dedicated GNUPGHOME.
    /// </summary>
    public sealed class GpgKeyManager
    {
        /// <summary>The process runner used to invoke gpg.</summary>
        private readonly IExternalProcessRunner _runner;
        /// <summary>The gpg executable, keyring, and timeout settings.</summary>
        private readonly GpgOptions _options;

        /// <summary>
        /// Initializes a new instance of the <see cref="GpgKeyManager"/> class.
        /// </summary>
        /// <param name="runner">The process runner used to invoke gpg.</param>
        /// <param name="options">The gpg executable, keyring, and timeout settings.</param>
        /// <exception cref="ArgumentNullException"><paramref name="runner"/> or <paramref name="options"/> is <see langword="null"/>.</exception>
        /// <exception cref="IOException">The GNUPGHOME directory could not be created.</exception>
        /// <exception cref="UnauthorizedAccessException">The GNUPGHOME directory cannot be created.</exception>
        public GpgKeyManager(IExternalProcessRunner runner, GpgOptions options)
        {
            ArgumentNullException.ThrowIfNull(runner);
            ArgumentNullException.ThrowIfNull(options);
            _runner = runner;
            _options = options;
            Directory.CreateDirectory(_options.HomeDirectory);
        }

        /// <summary>Ensures that a node signing key and encryption subkey exist and exports the public key.</summary>
        /// <param name="userId">The user identifier to use when a new key must be generated.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>The fingerprint and ASCII-armored public key of the node identity.</returns>
        /// <exception cref="ArgumentException"><paramref name="userId"/> is empty or whitespace.</exception>
        /// <exception cref="InvalidOperationException">gpg did not create or report a node key.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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

        /// <summary>Reads the fingerprint of the first secret key in the node keyring.</summary>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>The normalized fingerprint, or <see langword="null"/> when no secret key is present.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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

        /// <summary>Exports the ASCII-armored public key for a fingerprint.</summary>
        /// <param name="fingerprint">The fingerprint of the key to export.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>The ASCII-armored public key.</returns>
        /// <exception cref="InvalidOperationException">gpg could not export the key.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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

        /// <summary>Imports an ASCII-armored public key into the node keyring.</summary>
        /// <param name="armoredPublicKey">The ASCII-armored public key to import.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>The normalized fingerprint of the imported key.</returns>
        /// <exception cref="ArgumentException"><paramref name="armoredPublicKey"/> is empty or whitespace.</exception>
        /// <exception cref="InvalidOperationException">gpg could not import or read the key.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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

        /// <summary>Reads the fingerprint of an ASCII-armored public key without importing it.</summary>
        /// <param name="armoredPublicKey">The ASCII-armored public key to inspect.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>The normalized fingerprint reported by gpg.</returns>
        /// <exception cref="ArgumentException"><paramref name="armoredPublicKey"/> is empty or whitespace.</exception>
        /// <exception cref="InvalidOperationException">gpg could not read a public key from the input.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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

        /// <summary>Generates a node signing key and adds an encryption subkey.</summary>
        /// <param name="userId">The user identifier to certify on the generated key.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <exception cref="InvalidOperationException">gpg could not generate the key, subkey, or fingerprint.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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

        /// <summary>Runs gpg with the configured home directory and common batch arguments.</summary>
        /// <param name="arguments">The gpg-specific arguments to append.</param>
        /// <param name="standardInput">Optional bytes to send to gpg standard input.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>The captured process result.</returns>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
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
