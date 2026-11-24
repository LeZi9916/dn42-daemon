using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Processes;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Generates a throwaway OpenPGP key in a short-path GNUPGHOME. The Windows gpg-agent uses a
    /// bounded socket path, so tests must not use deep repository paths.
    /// </summary>
    public sealed class GpgTestEnvironment : IDisposable
    {
        private readonly TestDirectory _directory;
        private readonly ExternalProcessRunner _runner = new();

        public GpgTestEnvironment()
        {
            Timeout = TimeSpan.FromSeconds(60);
            _directory = new TestDirectory("gpg");
            HomeDirectory = System.IO.Path.Combine(_directory.Path, "home");

            try
            {
                Directory.CreateDirectory(HomeDirectory);

                var version = _runner.RunAsync(
                    "gpg",
                    ["--version"],
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None).GetAwaiter().GetResult();

                if (!version.Succeeded)
                {
                    return;
                }

                var generated = _runner.RunAsync(
                    "gpg",
                    BuildGenerationArguments(),
                    Timeout,
                    CancellationToken.None).GetAwaiter().GetResult();

                if (!generated.Succeeded)
                {
                    return;
                }

                var listing = _runner.RunAsync(
                    "gpg",
                    ["--homedir", HomeDirectory, "--batch", "--with-colons", "--fingerprint"],
                    TimeSpan.FromSeconds(30),
                    CancellationToken.None).GetAwaiter().GetResult();

                foreach (var line in listing.GetStandardOutputText().Split('\n'))
                {
                    if (!line.StartsWith("fpr:", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var fields = line.TrimEnd('\r').Split(':');
                    if (fields.Length > 9 && fields[9].Length is 40 or 64)
                    {
                        Fingerprint = fields[9].ToUpperInvariant();
                        break;
                    }
                }

                if (Fingerprint.Length == 0)
                {
                    return;
                }

                Service = new GpgService(
                    _runner,
                    new GpgOptions
                    {
                        HomeDirectory = HomeDirectory,
                        Timeout = Timeout
                    });

                Available = true;
            }
            catch (IOException)
            {
                Available = false;
            }
            catch (UnauthorizedAccessException)
            {
                Available = false;
            }
        }

        public bool Available { get; }

        public string HomeDirectory { get; }

        public string Fingerprint { get; private set; } = string.Empty;

        public TimeSpan Timeout { get; }

        public GpgService Service { get; private set; } = null!;

        public ExternalProcessRunner Runner => _runner;

        public byte[] Encrypt(byte[] plaintext)
        {
            var plaintextPath = System.IO.Path.Combine(
                _directory.Path,
                "plain-" + Guid.NewGuid().ToString("N")[..8] + ".bin");

            var ciphertextPath = System.IO.Path.Combine(
                _directory.Path,
                "cipher-" + Guid.NewGuid().ToString("N")[..8] + ".pgp");

            File.WriteAllBytes(plaintextPath, plaintext);

            var result = _runner.RunAsync(
                "gpg",
                [
                    "--homedir", HomeDirectory,
                    "--batch",
                    "--no-tty",
                    "--yes",
                    "--trust-model", "always",
                    "--output", ciphertextPath,
                    "--encrypt",
                    "--recipient", Fingerprint,
                    plaintextPath
                ],
                Timeout,
                CancellationToken.None).GetAwaiter().GetResult();

            if (!result.Succeeded || !File.Exists(ciphertextPath))
            {
                throw new InvalidOperationException("Failed to encrypt test data with gpg.");
            }

            return File.ReadAllBytes(ciphertextPath);
        }

        public void Dispose()
        {
            _directory.Dispose();
        }

        private List<string> BuildGenerationArguments()
        {
            return
            [
                "--homedir", HomeDirectory,
                "--batch",
                "--no-tty",
                "--pinentry-mode", "loopback",
                "--passphrase", string.Empty,
                "--quick-generate-key",
                "Dn42 Security Test <security-test@dn42.invalid>",
                "rsa2048",
                "sign,encr",
                "0"
            ];
        }
    }
}
