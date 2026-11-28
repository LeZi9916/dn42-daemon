using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Daemon.Configuration;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Daemon.LocalControl;
using Dn42Daemon.Daemon.Versioning;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.Cli;

/// <summary>
/// Implements the daemon command-line interface.
/// The application dispatches version, run, init, SSH bridging, local-control, doctor, and help commands.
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
                "ssh-stdio" => await BridgeAsync(args.Length, cancellationToken).ConfigureAwait(false),
                "access-reload" => await LocalControlAsync("access-reload", options, cancellationToken).ConfigureAwait(false),
                "status" => await LocalControlAsync("status", options, cancellationToken).ConfigureAwait(false),
                "confirm" => await LocalControlAsync("confirm", options, cancellationToken).ConfigureAwait(false),
                "rollback" => await LocalControlAsync("rollback", options, cancellationToken).ConfigureAwait(false),
                "doctor" => Doctor(options),
                "help" or "--help" or "-h" => PrintUsageAndSuccess(),
                _ => NotImplemented(command)
            };
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or PlatformNotSupportedException or SocketException)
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
        var configuration = DaemonConfigLoader.LoadPrivileged(configPath);
        if (backend is not null)
        {
            configuration = DaemonConfigLoader.WithNetworkBackend(configuration, backend);
        }

        var identity = LoadIdentity(configuration);
        await DaemonHost.RunAsync(
            configuration,
            identity,
            Path.GetFullPath(configPath),
            cancellationToken).ConfigureAwait(false);
        return ExitCodes.Success;
    }

    /// <summary>
    /// Creates a daemon configuration and its storage directory layout.
    /// The initial SSH policy is empty and grants no remote application access.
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
            Directory.CreateDirectory(Path.Combine(storageRoot, "generations"));
            Directory.CreateDirectory(Path.Combine(storageRoot, "blobs"));
            Directory.CreateDirectory(Path.Combine(storageRoot, "secrets"));
        }

        var typeInfo = Dn42JsonContext.Default.GetTypeInfo(typeof(DaemonConfiguration)) as JsonTypeInfo<DaemonConfiguration>
            ?? throw new InvalidOperationException("DaemonConfiguration JSON type info is missing.");
        var json = JsonSerializer.Serialize(configuration, typeInfo);
        await File.WriteAllTextAsync(configPath, json, cancellationToken).ConfigureAwait(false);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(configPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Console.WriteLine($"Initialized node '{nodeName}'.");
        Console.WriteLine($"Config:  {configPath}");
        Console.WriteLine($"Storage: {storageRoot}");
        Console.WriteLine("Next: provision SSH accounts, configure sshAccess.principals, and start the daemon.");
        return ExitCodes.Success;
    }

    /// <summary>
    /// Connects the fixed SSH command to the local API without writing text to stdout.
    /// </summary>
    /// <param name="argumentCount">Number of command-line arguments received by the forced bridge.</param>
    /// <param name="cancellationToken">Token that cancels the relay.</param>
    /// <returns>The bridge exit status.</returns>
    /// <exception cref="IOException">The local socket or stream relay fails.</exception>
    /// <exception cref="SocketException">The local API socket is unavailable.</exception>
    /// <exception cref="OperationCanceledException">The relay is canceled.</exception>
    /// <exception cref="PlatformNotSupportedException">The operating system is not Linux.</exception>
    private static async Task<int> BridgeAsync(int argumentCount, CancellationToken cancellationToken)
    {
        if (argumentCount != 1 || !SshStdioBridge.IsExpectedCommand(Environment.GetEnvironmentVariable("SSH_ORIGINAL_COMMAND")))
        {
            Console.Error.WriteLine("error: unsupported SSH command.");
            return ExitCodes.Usage;
        }

        await SshStdioBridge.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), cancellationToken)
            .ConfigureAwait(false);
        return ExitCodes.Success;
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
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or PlatformNotSupportedException or SocketException)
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
        if (configuration.Bird.Enabled && !BirdConfigValidator.UsesSystemd)
        {
            AddFileWarning(warnings, "/usr/bin/bwrap", "BIRD validation Bubblewrap executable");
            AddFileWarning(warnings, "/usr/bin/prlimit", "BIRD validation prlimit executable");
            AddFileWarning(warnings, "/usr/bin/ldd", "BIRD validation ldd executable");
        }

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
    /// Builds node identification and loads the optional audit signing fingerprint.
    /// </summary>
    /// <param name="configuration">The configuration supplying the node name and audit settings.</param>
    /// <returns>The node identification used by the daemon.</returns>
    /// <exception cref="IOException">The enabled audit signer's fingerprint cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The enabled audit signer's fingerprint cannot be accessed.</exception>
    private static DaemonIdentity LoadIdentity(DaemonConfiguration configuration)
    {
        var fingerprint = string.Empty;
        if (configuration.AuditAnchor.Enabled)
        {
            var fingerprintPath = Path.Combine(configuration.Storage.Root, "identity", "node.fingerprint");
            fingerprint = File.Exists(fingerprintPath) ? File.ReadAllText(fingerprintPath).Trim() : string.Empty;
        }

        return new DaemonIdentity
        {
            NodeName = configuration.NodeName,
            DaemonVersion = DaemonVersionInfo.Version,
            AuditSigningFingerprint = fingerprint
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
        Console.WriteLine("  run              Run the daemon on its local Unix socket");
        Console.WriteLine("  init             Create a daemon configuration");
        Console.WriteLine("  doctor           Check basic configuration and paths");
        Console.WriteLine("  access-reload    Reload SSH access through the root-only control socket");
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
