using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Daemon.Admin;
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

namespace Dn42Daemon.Daemon.Cli;

/// <summary>
/// Implements the daemon command-line interface.
/// The application dispatches version, run, init, identity, trust, local-control, doctor, and help commands.
/// </summary>
public static class CliApplication
{
    /// <summary>
    /// Default path to the daemon configuration file when --config is not supplied.
    /// </summary>
    public const string DefaultConfigPath = "/etc/dn42-daemon/daemon.json";

    /// <summary>
    /// Parses command-line arguments and dispatches the requested command.
    /// Usage errors and known file errors are reported on the console and converted to exit codes.
    /// </summary>
    /// <param name="args">Command name followed by its options.</param>
    /// <param name="cancellationToken">Token passed to asynchronous command implementations.</param>
    /// <returns>Process exit code: zero for success, one for failure, two for usage, or four for unimplemented commands.</returns>
    /// <exception cref="FileNotFoundException">A required file cannot be found.</exception>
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

    /// <summary>
    /// Loads the daemon configuration and runs the HTTP host until cancellation or shutdown.
    /// </summary>
    /// <param name="options">Parsed command-line options containing an optional config path.</param>
    /// <param name="cancellationToken">Token that stops the daemon host.</param>
    /// <returns>Exit code indicating successful shutdown.</returns>
    /// <exception cref="InvalidDataException">The configuration file is invalid.</exception>
    /// <exception cref="IOException">The configuration file cannot be read.</exception>
    /// <exception cref="OperationCanceledException">The daemon host is canceled.</exception>
    /// <exception cref="UnauthorizedAccessException">The configuration file cannot be read.</exception>
    private static async Task<int> RunDaemonAsync(
        IReadOnlyDictionary<string, string?> options,
        CancellationToken cancellationToken)
    {
        if (!TryGetNetworkBackend(options, out var backend, out var exitCode))
        {
            return exitCode;
        }

        var configPath = GetOption(options, "config") ?? DefaultConfigPath;
        var configuration = DaemonConfigLoader.Load(configPath);
        if (backend is not null)
        {
            configuration = DaemonConfigLoader.WithNetworkBackend(configuration, backend);
        }

        var identity = LoadIdentity(configuration);
        await DaemonHost.RunAsync(
            configuration,
            identity,
            cancellationToken).ConfigureAwait(false);
        return ExitCodes.Success;
    }

    /// <summary>
    /// Creates a daemon configuration and its storage directory layout.
    /// An attempt is made to create the node PGP identity, but failure is reported as a warning so initialization can still succeed.
    /// </summary>
    /// <param name="options">Parsed options containing node name, config path, storage root, and force flag.</param>
    /// <param name="cancellationToken">Token passed to node key generation.</param>
    /// <returns>Exit code indicating success, usage error, or configuration conflict.</returns>
    /// <exception cref="IOException">The configuration or storage directories cannot be written.</exception>
    /// <exception cref="InvalidOperationException">Source-generated configuration JSON metadata is missing.</exception>
    /// <exception cref="OperationCanceledException">Node key generation is canceled.</exception>
    /// <exception cref="UnauthorizedAccessException">The configuration or storage directories cannot be written.</exception>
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

    /// <summary>
    /// Prints the node identity fingerprint and armored public key.
    /// The export option writes only the armored public key for distribution to clients.
    /// </summary>
    /// <param name="options">Parsed options containing an optional config path and the export flag.</param>
    /// <param name="cancellationToken">Token retained for command-shape consistency with other commands.</param>
    /// <returns>Exit code indicating success or a missing identity.</returns>
    /// <exception cref="IOException">Identity files cannot be read.</exception>
    /// <exception cref="OperationCanceledException">The operation is canceled.</exception>
    /// <exception cref="UnauthorizedAccessException">Identity files cannot be read.</exception>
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

    /// <summary>
    /// Lists, adds, or removes trust store entries from the command line.
    /// PGP keys are imported to derive a fingerprint; SSH entries store the supplied authorized-key line.
    /// </summary>
    /// <param name="options">Parsed options containing config path, action, type, name, role, file, identity, and key fields.</param>
    /// <param name="cancellationToken">Token passed to trust store and GPG operations.</param>
    /// <returns>Exit code indicating success, failure, or a usage error.</returns>
    /// <exception cref="InvalidDataException">A required option is missing or the trust type is unsupported.</exception>
    /// <exception cref="IOException">A key file or trust document cannot be read or written.</exception>
    /// <exception cref="OperationCanceledException">A trust or GPG operation is canceled.</exception>
    /// <exception cref="UnauthorizedAccessException">A key file or trust document cannot be accessed.</exception>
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

    /// <summary>
    /// Sends a local control command to the running daemon over its Unix domain socket.
    /// The daemon response message and optional data are printed to standard output.
    /// </summary>
    /// <param name="command">Local control command name, such as status, confirm, or rollback.</param>
    /// <param name="options">Parsed options containing config path and optional operation identifier.</param>
    /// <param name="cancellationToken">Token passed to the control socket client.</param>
    /// <returns>Exit code reflecting whether the daemon reported success.</returns>
    /// <exception cref="IOException">The local control socket cannot be read or written.</exception>
    /// <exception cref="OperationCanceledException">The control request is canceled.</exception>
    /// <exception cref="PlatformNotSupportedException">The local control socket is not supported on this platform.</exception>
    /// <exception cref="SocketException">The local control socket cannot be connected.</exception>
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

    /// <summary>
    /// Prints the outcome of a trust store mutation.
    /// </summary>
    /// <param name="result">Result returned by the trust store.</param>
    /// <param name="identity">Identity whose mutation result is reported.</param>
    /// <returns>Exit code indicating success or trust update failure.</returns>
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

    /// <summary>
    /// Creates a GPG key manager configured from the daemon settings.
    /// </summary>
    /// <param name="configuration">Daemon configuration containing the GPG binary and home directory.</param>
    /// <returns>A key manager backed by an external process runner.</returns>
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

    /// <summary>
    /// Writes UTF-8 text without a byte-order mark, creating the parent directory when needed.
    /// </summary>
    /// <param name="path">Destination file path.</param>
    /// <param name="content">Text to write.</param>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file or directory cannot be accessed.</exception>
    private static void WriteText(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new System.Text.UTF8Encoding(false));
    }

    /// <summary>
    /// Runs basic configuration and path checks and prints any errors found.
    /// </summary>
    /// <param name="options">Parsed options containing an optional config path.</param>
    /// <returns>Exit code indicating whether all basic checks passed.</returns>
    /// <exception cref="FileNotFoundException">The configuration file cannot be found.</exception>
    private static int Doctor(IReadOnlyDictionary<string, string?> options)
    {
        if (!TryGetNetworkBackend(options, out var backend, out var exitCode))
        {
            return exitCode;
        }

        var configPath = GetOption(options, "config") ?? DefaultConfigPath;
        try
        {
            var configuration = DaemonConfigLoader.Load(configPath);
            if (backend is not null)
            {
                configuration = DaemonConfigLoader.WithNetworkBackend(configuration, backend);
            }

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

            var canonicalBackend = NetworkBackendNames.TryParse(configuration.Network.Backend, out var kind)
                ? NetworkBackendNames.ToName(kind)
                : configuration.Network.Backend;
            Console.WriteLine("network backend: " + canonicalBackend);
            foreach (var warning in GetBackendWarnings(configuration, kind))
            {
                Console.Error.WriteLine("warning: " + warning);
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

    /// <summary>
    /// Collects non-fatal checks for the selected network backend.
    /// </summary>
    /// <param name="configuration">Effective daemon configuration.</param>
    /// <param name="kind">Parsed backend kind.</param>
    /// <returns>Warning messages for missing directories, tools, or helper units.</returns>
    private static List<string> GetBackendWarnings(
        DaemonConfiguration configuration,
        NetworkPersistenceBackendKind kind)
    {
        var warnings = new List<string>();
        var paths = NetworkBackendPaths.Default;
        switch (kind)
        {
            case NetworkPersistenceBackendKind.Ifupdown:
                AddDirectoryWarning(warnings, configuration.Network.InterfacesDirectory, "ifupdown interfaces.d");
                break;
            case NetworkPersistenceBackendKind.SystemdNetworkd:
                AddDirectoryWarning(warnings, paths.SystemdNetworkDirectory, "systemd-networkd");
                AddFileWarning(warnings, paths.HookUnitPath, "physical persistence unit");
                AddToolWarning(warnings, "networkctl");
                break;
            case NetworkPersistenceBackendKind.Netplan:
                AddDirectoryWarning(warnings, paths.NetplanDirectory, "netplan");
                AddFileWarning(warnings, paths.HookUnitPath, "physical persistence unit");
                AddToolWarning(warnings, "netplan");
                break;
            case NetworkPersistenceBackendKind.NetworkManager:
                AddDirectoryWarning(warnings, paths.NetworkManagerConnectionDirectory, "NetworkManager connections");
                AddDirectoryWarning(warnings, paths.NetworkManagerDispatcherDirectory, "NetworkManager dispatcher");
                AddFileWarning(warnings, paths.NetworkManagerDispatcherScriptPath, "NetworkManager dispatcher script");
                AddFileWarning(warnings, paths.HookUnitPath, "physical persistence unit");
                AddToolWarning(warnings, "nmcli");
                break;
            case NetworkPersistenceBackendKind.RuntimeOnly:
                warnings.Add("network.backend=runtime-only: interface persistence is disabled; state is lost after reboot.");
                break;
        }

        return warnings;
    }

    /// <summary>
    /// Adds a warning when a directory does not exist.
    /// </summary>
    /// <param name="warnings">Warning collection.</param>
    /// <param name="path">Directory path.</param>
    /// <param name="label">Human-readable label.</param>
    private static void AddDirectoryWarning(List<string> warnings, string path, string label)
    {
        if (!string.IsNullOrWhiteSpace(path) && !Directory.Exists(path))
        {
            warnings.Add($"{label} directory does not exist: {path}");
        }
    }

    /// <summary>
    /// Adds a warning when a file does not exist.
    /// </summary>
    /// <param name="warnings">Warning collection.</param>
    /// <param name="path">File path.</param>
    /// <param name="label">Human-readable label.</param>
    private static void AddFileWarning(List<string> warnings, string path, string label)
    {
        if (!File.Exists(path))
        {
            warnings.Add($"{label} is not installed: {path}");
        }
    }

    /// <summary>
    /// Adds a warning when an executable cannot be resolved.
    /// </summary>
    /// <param name="warnings">Warning collection.</param>
    /// <param name="binary">Executable name.</param>
    private static void AddToolWarning(List<string> warnings, string binary)
    {
        if (DiagnosticsService.Probe(binary) is null)
        {
            warnings.Add($"'{binary}' was not found on PATH.");
        }
    }

    /// <summary>
    /// Loads the stored node public key and fingerprint into a daemon identity.
    /// Missing identity files produce empty values rather than an error.
    /// </summary>
    /// <param name="configuration">Daemon configuration whose storage root contains identity files.</param>
    /// <returns>Identity populated with available PGP key material and supported authentication methods.</returns>
    /// <exception cref="IOException">An identity file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">An identity file cannot be read.</exception>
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

    /// <summary>
    /// Parses long-form command options into a case-sensitive dictionary.
    /// An option without a following non-option token is recorded with a null value.
    /// </summary>
    /// <param name="args">Option tokens to parse, each beginning with two hyphens.</param>
    /// <returns>Dictionary mapping option names to their values or null for flags.</returns>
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

    /// <summary>
    /// Gets an option value by key.
    /// </summary>
    /// <param name="options">Parsed option dictionary.</param>
    /// <param name="key">Option name without the leading hyphens.</param>
    /// <returns>Option value, or null when the option is absent or is a flag.</returns>
    private static string? GetOption(IReadOnlyDictionary<string, string?> options, string key)
    {
        return options.TryGetValue(key, out var value) ? value : null;
    }

    /// <summary>
    /// Reads and validates the optional <c>--network-backend</c> command-line override.
    /// </summary>
    /// <param name="options">Parsed option dictionary.</param>
    /// <param name="backend">Canonical backend name, or null when no override was supplied.</param>
    /// <param name="exitCode">Usage exit code when the option is invalid.</param>
    /// <returns><see langword="true"/> when the option is absent or valid; otherwise <see langword="false"/>.</returns>
    private static bool TryGetNetworkBackend(
        IReadOnlyDictionary<string, string?> options,
        out string? backend,
        out int exitCode)
    {
        backend = null;
        exitCode = ExitCodes.Success;
        if (!options.TryGetValue("network-backend", out var value))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            Console.Error.WriteLine("error: --network-backend requires a value.");
            Console.Error.WriteLine("Supported backends: " + NetworkBackendNames.FormatSupported());
            exitCode = ExitCodes.Usage;
            return false;
        }

        if (!NetworkBackendNames.TryParse(value, out var kind))
        {
            Console.Error.WriteLine($"error: unsupported network backend '{value}'.");
            Console.Error.WriteLine("Supported backends: " + NetworkBackendNames.FormatSupported());
            exitCode = ExitCodes.Usage;
            return false;
        }

        backend = NetworkBackendNames.ToName(kind);
        return true;
    }

    /// <summary>
    /// Determines whether a named option was supplied, regardless of its value.
    /// </summary>
    /// <param name="options">Parsed option dictionary.</param>
    /// <param name="key">Option name without the leading hyphens.</param>
    /// <returns>True when the option is present; otherwise false.</returns>
    private static bool HasFlag(IReadOnlyDictionary<string, string?> options, string key)
    {
        return options.ContainsKey(key);
    }

    /// <summary>
    /// Prints the daemon version to standard output.
    /// </summary>
    /// <returns>Success exit code.</returns>
    private static int PrintVersion()
    {
        Console.WriteLine(DaemonVersionInfo.Version);
        return ExitCodes.Success;
    }

    /// <summary>
    /// Prints command usage and returns a success exit code for help requests.
    /// </summary>
    /// <returns>Success exit code.</returns>
    private static int PrintUsageAndSuccess()
    {
        PrintUsage();
        return ExitCodes.Success;
    }

    /// <summary>
    /// Reports that a recognized command is not implemented.
    /// </summary>
    /// <param name="command">Command name that was requested.</param>
    /// <returns>Not-implemented exit code.</returns>
    private static int NotImplemented(string command)
    {
        Console.Error.WriteLine($"error: command '{command}' is not implemented yet.");
        return ExitCodes.NotImplemented;
    }

    /// <summary>
    /// Determines whether an argument is one of the supported help tokens.
    /// </summary>
    /// <param name="argument">First command-line argument.</param>
    /// <returns>True when the argument requests help; otherwise false.</returns>
    private static bool IsHelp(string argument)
    {
        return argument is "help" or "--help" or "-h";
    }

    /// <summary>
    /// Prints supported commands and options to standard output.
    /// </summary>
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
        Console.WriteLine("  --network-backend <name>  override network.backend ("
            + NetworkBackendNames.FormatSupported() + ")");
        Console.WriteLine("  --node-name <n>  node name for init");
        Console.WriteLine("  --storage <dir>  state directory for init");
        Console.WriteLine("  --force          overwrite config on init");
    }
}

/// <summary>
/// Defines process exit codes returned by the command-line application.
/// </summary>
public static class ExitCodes
{
    /// <summary>
    /// Exit code for a successfully completed command.
    /// </summary>
    public const int Success = 0;
    /// <summary>
    /// Exit code for a command that failed at runtime.
    /// </summary>
    public const int Failure = 1;
    /// <summary>
    /// Exit code for invalid or missing command-line arguments.
    /// </summary>
    public const int Usage = 2;
    /// <summary>
    /// Exit code for a requested resource that does not exist.
    /// </summary>
    public const int NotFound = 3;
    /// <summary>
    /// Exit code for a recognized command that has no implementation.
    /// </summary>
    public const int NotImplemented = 4;
    /// <summary>
    /// Exit code for a command that conflicts with existing state.
    /// </summary>
    public const int Conflict = 5;
}
