using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Daemon.Configuration;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Daemon.LocalControl;
using Dn42Daemon.Daemon.Versioning;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Trust;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.Cli
{
    public static class CliApplication
    {
        public const string DefaultConfigPath = "/etc/dn42-daemon/daemon.json";

        public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
        {
            if (args.Length == 0 || IsHelp(args[0]))
            {
                PrintUsage();
                return ExitCodes.Success;
            }

            var command = args[0];
            var options = ParseOptions(args.Skip(1).ToArray());
            if (args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal))
            {
                options["action"] = args[1];
            }

            try
            {
                return command switch
                {
                    "version" => PrintVersion(),
                    "run" => await RunDaemonAsync(options, cancellationToken).ConfigureAwait(false),
                    "init" => await InitializeAsync(options, cancellationToken).ConfigureAwait(false),
                    "identity" => await IdentityAsync(options, cancellationToken).ConfigureAwait(false),
                    "trust" => await TrustAsync(options, cancellationToken).ConfigureAwait(false),
                    "status" => await LocalControlAsync("status", options, cancellationToken).ConfigureAwait(false),
                    "confirm" => await LocalControlAsync("confirm", options, cancellationToken).ConfigureAwait(false),
                    "rollback" => await LocalControlAsync("rollback", options, cancellationToken).ConfigureAwait(false),
                    "doctor" => Doctor(options),
                    "help" or "--help" or "-h" => PrintUsageAndSuccess(),
                    _ => NotImplemented(command)
                };
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or FileNotFoundException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"error: {exception.Message}");
                return ExitCodes.Failure;
            }
        }

        private static async Task<int> RunDaemonAsync(
            IReadOnlyDictionary<string, string?> options,
            CancellationToken cancellationToken)
        {
            var configPath = GetOption(options, "config") ?? DefaultConfigPath;
            var configuration = DaemonConfigLoader.Load(configPath);
            var identity = LoadIdentity(configuration);
            await DaemonHost.RunAsync(
                configuration,
                identity,
                cancellationToken).ConfigureAwait(false);
            return ExitCodes.Success;
        }

        private static async Task<int> InitializeAsync(
            IReadOnlyDictionary<string, string?> options,
            CancellationToken cancellationToken)
        {
            var nodeName = GetOption(options, "node-name");
            if (string.IsNullOrWhiteSpace(nodeName))
            {
                Console.Error.WriteLine("error: init requires --node-name <name>");
                return ExitCodes.Usage;
            }

            var configPath = GetOption(options, "config") ?? DefaultConfigPath;
            var storageRoot = GetOption(options, "storage") ?? "/var/lib/dn42-daemon";
            if (!PathRules.IsValidNodeName(nodeName))
            {
                Console.Error.WriteLine($"error: invalid node name '{nodeName}'");
                return ExitCodes.Usage;
            }

            if (File.Exists(configPath) && !HasFlag(options, "force"))
            {
                Console.Error.WriteLine($"error: config already exists: {configPath} (use --force to overwrite)");
                return ExitCodes.Conflict;
            }

            var configuration = new DaemonConfiguration
            {
                NodeName = nodeName,
                Storage = new StorageOptions { Root = storageRoot }
            };

            var configDirectory = Path.GetDirectoryName(Path.GetFullPath(configPath));
            if (!string.IsNullOrEmpty(configDirectory))
            {
                Directory.CreateDirectory(configDirectory);
                Directory.CreateDirectory(Path.Combine(storageRoot, "identity"));
                Directory.CreateDirectory(Path.Combine(storageRoot, "trusted"));
                Directory.CreateDirectory(Path.Combine(storageRoot, "generations"));
                Directory.CreateDirectory(Path.Combine(storageRoot, "blobs"));
                Directory.CreateDirectory(Path.Combine(storageRoot, "secrets"));
                Directory.CreateDirectory(Path.Combine(storageRoot, "gnupg"));
            }

            var typeInfo = Dn42JsonContext.Default.GetTypeInfo(typeof(DaemonConfiguration)) as JsonTypeInfo<DaemonConfiguration>
                ?? throw new InvalidOperationException("DaemonConfiguration JSON type info is missing.");
            var json = JsonSerializer.Serialize(configuration, typeInfo);
            File.WriteAllText(configPath, json, new System.Text.UTF8Encoding(false));

            try
            {
                var manager = CreateGpgKeyManager(configuration);
                var key = await manager.EnsureNodeKeyAsync(
                    $"dn42-daemon {nodeName} <{nodeName}@dn42>",
                    cancellationToken).ConfigureAwait(false);
                var identityDirectory = Path.Combine(storageRoot, "identity");
                Directory.CreateDirectory(identityDirectory);
                WriteText(Path.Combine(identityDirectory, "node.pub.asc"), key.PublicKeyArmored);
                WriteText(Path.Combine(identityDirectory, "node.fingerprint"), key.Fingerprint);
                Console.WriteLine($"Node PGP fingerprint: {key.Fingerprint}");
                Console.WriteLine("Trust this fingerprint from the frontend before the first session.");
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("warning: node PGP identity was not created: " + exception.Message);
                Console.Error.WriteLine("Install GnuPG and run 'dn42-daemon identity init' later.");
            }

            Console.WriteLine($"Initialized node '{nodeName}'.");
            Console.WriteLine($"Config:  {configPath}");
            Console.WriteLine($"Storage: {storageRoot}");
            Console.WriteLine("Next: add admin trust entries and start the daemon.");
            return ExitCodes.Success;
        }

        private static async Task<int> IdentityAsync(
            IReadOnlyDictionary<string, string?> options,
            CancellationToken cancellationToken)
        {
            var configPath = GetOption(options, "config") ?? DefaultConfigPath;
            var configuration = DaemonConfigLoader.Load(configPath);
            var identityDirectory = Path.Combine(configuration.Storage.Root, "identity");
            var publicKeyPath = Path.Combine(identityDirectory, "node.pub.asc");
            var fingerprintPath = Path.Combine(identityDirectory, "node.fingerprint");
            if (!File.Exists(publicKeyPath) || !File.Exists(fingerprintPath))
            {
                Console.Error.WriteLine("error: node identity is not initialized. Run 'dn42-daemon identity init'.");
                return ExitCodes.Failure;
            }

            var fingerprint = File.ReadAllText(fingerprintPath).Trim();
            var publicKey = File.ReadAllText(publicKeyPath);
            if (HasFlag(options, "export"))
            {
                Console.Write(publicKey);
                return ExitCodes.Success;
            }

            Console.WriteLine($"Node:        {configuration.NodeName}");
            Console.WriteLine($"Fingerprint: {fingerprint}");
            Console.WriteLine($"Public key:  {publicKeyPath}");
            Console.WriteLine();
            Console.Write(publicKey);
            await Task.CompletedTask.ConfigureAwait(false);
            return ExitCodes.Success;
        }

        private static async Task<int> TrustAsync(
            IReadOnlyDictionary<string, string?> options,
            CancellationToken cancellationToken)
        {
            var configPath = GetOption(options, "config") ?? DefaultConfigPath;
            var configuration = DaemonConfigLoader.Load(configPath);
            var trustRoot = Path.Combine(configuration.Storage.Root, configuration.Security.TrustedRoot);
            using var trust = new TrustStore(trustRoot);
            await trust.LoadAsync(cancellationToken).ConfigureAwait(false);
            var action = GetOption(options, "action") ?? "list";

            if (string.Equals(action, "list", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var entry in trust.Entries)
                {
                    Console.WriteLine($"{entry.Method,-8} {entry.Role,-8} {entry.Name,-16} {entry.Identity}");
                }

                return ExitCodes.Success;
            }

            if (string.Equals(action, "add", StringComparison.OrdinalIgnoreCase))
            {
                var type = GetOption(options, "type") ?? "pgp";
                var name = GetOption(options, "name") ?? throw new InvalidDataException("--name is required.");
                var roleText = GetOption(options, "role") ?? "admin";
                var role = string.Equals(roleText, "admin", StringComparison.OrdinalIgnoreCase)
                    ? TrustRole.Admin
                    : TrustRole.ReadOnly;
                var file = GetOption(options, "file") ?? throw new InvalidDataException("--file is required.");
                var content = File.ReadAllText(file);

                if (string.Equals(type, "pgp", StringComparison.OrdinalIgnoreCase))
                {
                    var manager = CreateGpgKeyManager(configuration);
                    var fingerprint = await manager.ImportPublicKeyAsync(content, cancellationToken).ConfigureAwait(false);
                    var entry = new TrustEntry
                    {
                        Name = name,
                        Method = AuthenticationMethod.OpenPgp,
                        Identity = "pgp:" + fingerprint,
                        Role = role,
                        Fingerprint = fingerprint,
                        AddedAt = DateTimeOffset.UtcNow
                    };
                    var result = await trust.AddAsync(entry, null, cancellationToken).ConfigureAwait(false);
                    return PrintTrustResult(result, entry.Identity);
                }

                if (string.Equals(type, "ssh", StringComparison.OrdinalIgnoreCase))
                {
                    var principal = GetOption(options, "principal")
                                    ?? throw new InvalidDataException("--principal is required for SSH trust.");
                    var entry = new TrustEntry
                    {
                        Name = name,
                        Method = AuthenticationMethod.Ssh,
                        Identity = "ssh:" + principal,
                        Role = role,
                        Fingerprint = GetOption(options, "fingerprint"),
                        AddedAt = DateTimeOffset.UtcNow
                    };
                    var result = await trust.AddAsync(entry, content.Trim(), cancellationToken).ConfigureAwait(false);
                    return PrintTrustResult(result, entry.Identity);
                }

                throw new InvalidDataException("--type must be pgp or ssh.");
            }

            if (string.Equals(action, "remove", StringComparison.OrdinalIgnoreCase))
            {
                var identity = GetOption(options, "identity") ?? throw new InvalidDataException("--identity is required.");
                var type = GetOption(options, "type") ?? "pgp";
                var method = string.Equals(type, "ssh", StringComparison.OrdinalIgnoreCase)
                    ? AuthenticationMethod.Ssh
                    : AuthenticationMethod.OpenPgp;
                var result = await trust.RemoveAsync(identity, method, cancellationToken).ConfigureAwait(false);
                return PrintTrustResult(result, identity);
            }

            Console.Error.WriteLine($"error: unknown trust action '{action}'.");
            return ExitCodes.Usage;
        }

        private static async Task<int> LocalControlAsync(
            string command,
            IReadOnlyDictionary<string, string?> options,
            CancellationToken cancellationToken)
        {
            var configPath = GetOption(options, "config") ?? DefaultConfigPath;
            var configuration = DaemonConfigLoader.Load(configPath);
            var socketPath = Path.Combine(configuration.Storage.RuntimeDirectory, "control.sock");
            try
            {
                var response = await LocalControlClient.SendAsync(
                    socketPath,
                    new LocalControlRequest
                    {
                        Command = command,
                        OperationId = GetOption(options, "operation")
                    },
                    cancellationToken).ConfigureAwait(false);
                Console.WriteLine(response.Message);
                if (!string.IsNullOrEmpty(response.Data))
                {
                    Console.WriteLine(response.Data);
                }

                return response.Success ? ExitCodes.Success : ExitCodes.Failure;
            }
            catch (Exception exception) when (exception is IOException or SocketException or PlatformNotSupportedException)
            {
                Console.Error.WriteLine("error: local control socket is unavailable: " + exception.Message);
                return ExitCodes.Failure;
            }
        }

        private static int PrintTrustResult(TrustChangeResult result, string identity)
        {
            if (!result.Success)
            {
                Console.Error.WriteLine($"error: trust update failed: {result.Failure}");
                return ExitCodes.Failure;
            }

            Console.WriteLine($"Trust updated: {identity}");
            return ExitCodes.Success;
        }

        private static GpgKeyManager CreateGpgKeyManager(DaemonConfiguration configuration)
        {
            return new GpgKeyManager(
                new ExternalProcessRunner(),
                new GpgOptions
                {
                    BinaryPath = configuration.Security.GpgBinary,
                    HomeDirectory = Path.Combine(configuration.Storage.Root, configuration.Security.GpgHome),
                    Timeout = TimeSpan.FromSeconds(60)
                });
        }

        private static void WriteText(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
        }

        private static int Doctor(IReadOnlyDictionary<string, string?> options)
        {
            var configPath = GetOption(options, "config") ?? DefaultConfigPath;
            try
            {
                var configuration = DaemonConfigLoader.Load(configPath);
                var errors = new List<string>();

                if (!Directory.Exists(configuration.Storage.Root))
                {
                    errors.Add($"Storage root does not exist: {configuration.Storage.Root}");
                }

                if (configuration.Bird.Enabled && !Directory.Exists(configuration.Bird.Root))
                {
                    errors.Add($"Bird root does not exist: {configuration.Bird.Root}");
                }

                if (errors.Count > 0)
                {
                    foreach (var error in errors)
                    {
                        Console.Error.WriteLine("error: " + error);
                    }

                    return ExitCodes.Failure;
                }

                Console.WriteLine("doctor: basic configuration checks passed.");
                return ExitCodes.Success;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or FileNotFoundException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine("error: " + exception.Message);
                return ExitCodes.Failure;
            }
        }

        private static DaemonIdentity LoadIdentity(DaemonConfiguration configuration)
        {
            var identityDirectory = Path.Combine(configuration.Storage.Root, "identity");
            var publicKeyPath = Path.Combine(identityDirectory, "node.pub.asc");
            var fingerprintPath = Path.Combine(identityDirectory, "node.fingerprint");
            var publicKey = File.Exists(publicKeyPath) ? File.ReadAllText(publicKeyPath) : string.Empty;
            var fingerprint = File.Exists(fingerprintPath) ? File.ReadAllText(fingerprintPath).Trim() : string.Empty;
            var authMethods = new List<AuthenticationMethod>();
            if (!string.IsNullOrEmpty(publicKey))
            {
                authMethods.Add(AuthenticationMethod.OpenPgp);
            }

            return new DaemonIdentity
            {
                NodeName = configuration.NodeName,
                DaemonVersion = DaemonVersionInfo.Version,
                PgpFingerprint = fingerprint,
                PgpPublicKeyArmored = publicKey,
                AuthMethods = authMethods
            };
        }

        private static Dictionary<string, string?> ParseOptions(string[] args)
        {
            var options = new Dictionary<string, string?>(StringComparer.Ordinal);
            for (var index = 0; index < args.Length; index++)
            {
                var argument = args[index];
                if (!argument.StartsWith("--", StringComparison.Ordinal))
                {
                    continue;
                }

                var key = argument[2..];
                if (index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    options[key] = args[index + 1];
                    index++;
                }
                else
                {
                    options[key] = null;
                }
            }

            return options;
        }

        private static string? GetOption(IReadOnlyDictionary<string, string?> options, string key)
        {
            return options.TryGetValue(key, out var value) ? value : null;
        }

        private static bool HasFlag(IReadOnlyDictionary<string, string?> options, string key)
        {
            return options.ContainsKey(key);
        }

        private static int PrintVersion()
        {
            Console.WriteLine(DaemonVersionInfo.Version);
            return ExitCodes.Success;
        }

        private static int PrintUsageAndSuccess()
        {
            PrintUsage();
            return ExitCodes.Success;
        }

        private static int NotImplemented(string command)
        {
            Console.Error.WriteLine($"error: command '{command}' is not implemented yet.");
            return ExitCodes.NotImplemented;
        }

        private static bool IsHelp(string argument)
        {
            return argument is "help" or "--help" or "-h";
        }

        private static void PrintUsage()
        {
            Console.WriteLine("dn42-daemon " + DaemonVersionInfo.Version);
            Console.WriteLine("Usage: dn42-daemon <command> [options]");
            Console.WriteLine();
            Console.WriteLine("Commands:");
            Console.WriteLine("  run              Run the HTTP daemon");
            Console.WriteLine("  init             Create a daemon configuration");
            Console.WriteLine("  doctor           Check basic configuration and paths");
            Console.WriteLine("  version          Print version");
            Console.WriteLine();
            Console.WriteLine("Options:");
            Console.WriteLine("  --config <path>  daemon.json path (default " + DefaultConfigPath + ")");
            Console.WriteLine("  --node-name <n>  node name for init");
            Console.WriteLine("  --storage <dir>  state directory for init");
            Console.WriteLine("  --force          overwrite config on init");
        }
    }

    public static class ExitCodes
    {
        public const int Success = 0;
        public const int Failure = 1;
        public const int Usage = 2;
        public const int NotFound = 3;
        public const int NotImplemented = 4;
        public const int Conflict = 5;
    }
}
