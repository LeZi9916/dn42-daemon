using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Ssh;

namespace Dn42Daemon.Security.Tests.TestSupport
{
    /// <summary>
    /// Generates a throwaway ed25519 key for ssh-keygen tests. The key is shared for the whole test
    /// process because OpenSSH for Windows protects private keys with an ACL that the sandboxed test
    /// host cannot delete; generating one key per run keeps the footprint to a single directory.
    /// Some OpenSSH-for-Windows builds fail to write the public-key file, so the public key is
    /// derived with "ssh-keygen -y".
    /// </summary>
    public sealed class SshTestEnvironment : IDisposable
    {
        private const int TimeoutSeconds = 30;

        private static readonly object s_gate = new();
        private static bool s_initialized;
        private static bool s_available;
        private static string s_privateKeyPath = string.Empty;
        private static string s_publicKey = string.Empty;
        private static string s_fingerprint = string.Empty;
        private static SshKeygenService? s_service;

        public SshTestEnvironment()
        {
            lock (s_gate)
            {
                if (!s_initialized)
                {
                    Initialize();
                    s_initialized = true;
                }

                PrivateKeyPath = s_privateKeyPath;
                PublicKey = s_publicKey;
                Fingerprint = s_fingerprint;
                Available = s_available;
                Service = s_service!;
            }
        }

        public bool Available { get; }

        public string PrivateKeyPath { get; }

        public string PublicKey { get; }

        public string Fingerprint { get; }

        public SshKeygenService Service { get; }

        public void Dispose()
        {
        }

        private static void Initialize()
        {
            var root = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "dn42-security-ssh-fixture");

            try
            {
                Directory.CreateDirectory(root);

                var privateKeyPath = System.IO.Path.Combine(root, "id_ed25519");
                var runner = new ExternalProcessRunner();

                var probe = runner.RunAsync(
                    "ssh-keygen",
                    ["-Y"],
                    TimeSpan.FromSeconds(10),
                    CancellationToken.None).GetAwaiter().GetResult();

                if (!probe.Started)
                {
                    return;
                }

                if (!File.Exists(privateKeyPath))
                {
                    runner.RunAsync(
                        "ssh-keygen",
                        ["-q", "-t", "ed25519", "-N", string.Empty, "-f", privateKeyPath],
                        TimeSpan.FromSeconds(TimeoutSeconds),
                        CancellationToken.None).GetAwaiter().GetResult();
                }

                if (!File.Exists(privateKeyPath))
                {
                    return;
                }

                var derived = runner.RunAsync(
                    "ssh-keygen",
                    ["-y", "-f", privateKeyPath],
                    TimeSpan.FromSeconds(TimeoutSeconds),
                    CancellationToken.None).GetAwaiter().GetResult();

                var publicKey = derived.GetStandardOutputText().Trim();
                if (!derived.Succeeded || publicKey.Length == 0)
                {
                    return;
                }

                if (!FingerprintText.TryComputeSshFingerprint(publicKey, out var fingerprint))
                {
                    return;
                }

                s_privateKeyPath = privateKeyPath;
                s_publicKey = publicKey;
                s_fingerprint = fingerprint;
                s_service = new SshKeygenService(
                    runner,
                    new SshKeygenOptions
                    {
                        Timeout = TimeSpan.FromSeconds(TimeoutSeconds)
                    });

                s_available = true;
            }
            catch (IOException)
            {
                s_available = false;
            }
            catch (UnauthorizedAccessException)
            {
                s_available = false;
            }
        }
    }
}
