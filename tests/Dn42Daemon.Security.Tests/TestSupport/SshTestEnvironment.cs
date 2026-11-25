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
        /// <summary>
        /// Defines the TimeoutSeconds value used by tests.
        /// </summary>
        private const int TimeoutSeconds = 30;

        /// <summary>
        /// Stores the s_gate value used by tests.
        /// </summary>
        private static readonly object s_gate = new();
        /// <summary>
        /// Stores the s_initialized value used by tests.
        /// </summary>
        private static bool s_initialized;
        /// <summary>
        /// Stores the s_available value used by tests.
        /// </summary>
        private static bool s_available;
        /// <summary>
        /// Stores the s_privateKeyPath value used by tests.
        /// </summary>
        private static string s_privateKeyPath = string.Empty;
        /// <summary>
        /// Stores the s_publicKey value used by tests.
        /// </summary>
        private static string s_publicKey = string.Empty;
        /// <summary>
        /// Stores the s_fingerprint value used by tests.
        /// </summary>
        private static string s_fingerprint = string.Empty;
        /// <summary>
        /// Stores the s_service value used by tests.
        /// </summary>
        private static SshKeygenService? s_service;

        /// <summary>
        /// Initializes a new instance of the SshTestEnvironment class.
        /// </summary>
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

        /// <summary>
        /// Gets the available.
        /// </summary>
        public bool Available { get; }

        /// <summary>
        /// Gets the private key path.
        /// </summary>
        public string PrivateKeyPath { get; }

        /// <summary>
        /// Gets the public key.
        /// </summary>
        public string PublicKey { get; }

        /// <summary>
        /// Gets the fingerprint.
        /// </summary>
        public string Fingerprint { get; }

        /// <summary>
        /// Gets the service.
        /// </summary>
        public SshKeygenService Service { get; }

        /// <summary>
        /// Releases the resources used by the object.
        /// </summary>
        public void Dispose()
        {
        }

        /// <summary>
        /// Performs initialize.
        /// </summary>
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
