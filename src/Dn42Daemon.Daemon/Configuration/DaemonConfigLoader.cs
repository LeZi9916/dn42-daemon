using Dn42Daemon.Contracts;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Daemon.Hosting;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Daemon.Configuration;

/// <summary>
/// Loads, normalizes and validates the daemon configuration file.
/// </summary>
public static class DaemonConfigLoader
{
    /// <summary>
    /// Loads and validates a daemon configuration file.
    /// </summary>
    /// <param name="path">The path of the daemon.json file.</param>
    /// <returns>The validated configuration.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is empty or whitespace.</exception>
    /// <exception cref="FileNotFoundException">Thrown when the configuration file does not exist.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the JSON type information is missing.</exception>
    /// <exception cref="InvalidDataException">Thrown when the file cannot be deserialized or fails validation.</exception>
    public static DaemonConfiguration Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("daemon.json was not found.", fullPath);
        }

        return Parse(File.ReadAllText(fullPath));
    }

    /// <summary>
    /// Loads the daemon configuration from a root-owned Linux file protected from other writers.
    /// </summary>
    /// <param name="path">Path of the configuration file.</param>
    /// <returns>The validated daemon configuration.</returns>
    /// <exception cref="IOException">The file or an ancestor directory is insecure or inaccessible.</exception>
    /// <exception cref="InvalidDataException">The document is invalid or requires migration.</exception>
    /// <exception cref="PlatformNotSupportedException">The current operating system is not Linux.</exception>
    public static DaemonConfiguration LoadPrivileged(string path)
    {
        using var stream = LinuxLocalSecurity.OpenRootConfiguration(path);
        using var reader = new StreamReader(stream);
        var configuration = Parse(reader.ReadToEnd());
        if (!string.IsNullOrWhiteSpace(configuration.AuditAnchor.BearerToken))
        {
            LinuxLocalSecurity.RequireOwnerOnly(stream);
        }

        return configuration;
    }

    /// <summary>
    /// Reads the persisted schema version before deserializing the strict configuration DTO.
    /// </summary>
    /// <param name="text">The configuration document.</param>
    /// <returns>The normalized and validated configuration.</returns>
    /// <exception cref="InvalidDataException">The document is invalid or requires migration.</exception>
    private static DaemonConfiguration Parse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("schemaVersion", out var version) ||
                version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var schemaVersion) || schemaVersion != SchemaVersions.DaemonConfig)
            {
                throw new InvalidDataException(
                    "Migrate daemon.json to schemaVersion 2. Remove listen, allowedCidrs and legacy authentication settings, then configure sshAccess.principals.");
            }

            var parsed = JsonSerializer.Deserialize(text, Dn42JsonContext.Default.DaemonConfiguration)
                ?? throw new InvalidDataException("Unable to deserialize daemon.json.");
            var configuration = Normalize(parsed);
            Validate(configuration);
            return configuration;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("daemon.json contains invalid or unsupported configuration fields.", exception);
        }
    }

    /// <summary>
    /// Fills in section defaults for properties the JSON omitted.
    /// <para>
    /// The source-generated deserializer binds <see cref="DaemonConfiguration"/> through a
    /// parameterized creator (the type has a <c>required</c> member), so an absent JSON member is
    /// passed as <c>null</c> and explicitly assigned, overwriting the property initializer. A
    /// hand-written <c>daemon.json</c> that omits e.g. <c>auditAnchor</c> would otherwise
    /// dereference null during validation. <c>init</c>-only properties cannot be mutated, hence the
    /// copy.
    /// </para>
    /// </summary>
    /// <param name="parsed">The deserialized configuration to normalize.</param>
    /// <returns>A configuration with all omitted sections populated with defaults.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="parsed"/> is null.</exception>
    public static DaemonConfiguration Normalize(DaemonConfiguration parsed)
    {
        ArgumentNullException.ThrowIfNull(parsed);

        var defaults = new DaemonConfiguration { NodeName = string.Empty };
        return new DaemonConfiguration
        {
            SchemaVersion = parsed.SchemaVersion,
            NodeName = parsed.NodeName ?? string.Empty,
            SshAccess = parsed.SshAccess ?? defaults.SshAccess,
            Storage = parsed.Storage ?? defaults.Storage,
            Bird = parsed.Bird ?? defaults.Bird,
            Network = NormalizeNetwork(parsed.Network),
            Security = parsed.Security ?? defaults.Security,
            AuditAnchor = parsed.AuditAnchor ?? defaults.AuditAnchor,
            Tools = parsed.Tools ?? defaults.Tools,
            Logging = parsed.Logging ?? defaults.Logging
        };
    }

    /// <summary>
    /// Fills missing network paths and the backend name with their defaults. The source
    /// generator binds an incomplete JSON section with null or zero values, so a partial
    /// <c>network</c> section must not make an ifupdown path null.
    /// </summary>
    /// <param name="network">The deserialized network section, or null when it was omitted.</param>
    /// <returns>A network section with string defaults applied.</returns>
    private static NetworkOptions NormalizeNetwork(NetworkOptions? network)
    {
        var defaults = new NetworkOptions();
        if (network is null)
        {
            return defaults;
        }

        return new NetworkOptions
        {
            Backend = string.IsNullOrWhiteSpace(network.Backend) ? defaults.Backend : network.Backend,
            CommitConfirmSeconds = network.CommitConfirmSeconds,
            ReconcileSeconds = network.ReconcileSeconds,
            InterfacesFile = string.IsNullOrWhiteSpace(network.InterfacesFile)
                ? defaults.InterfacesFile
                : network.InterfacesFile,
            InterfacesDirectory = string.IsNullOrWhiteSpace(network.InterfacesDirectory)
                ? defaults.InterfacesDirectory
                : network.InterfacesDirectory,
            IfUpDirectory = string.IsNullOrWhiteSpace(network.IfUpDirectory)
                ? defaults.IfUpDirectory
                : network.IfUpDirectory
        };
    }

    /// <summary>
    /// Returns a copy of the configuration with the backend replaced by the supplied
    /// command-line override. All other values, including the ifupdown paths, are preserved.
    /// </summary>
    /// <param name="configuration">The loaded configuration.</param>
    /// <param name="backend">The backend name supplied on the command line.</param>
    /// <returns>A new configuration whose network backend is the canonical override value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="configuration"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="backend"/> is not supported.</exception>
    public static DaemonConfiguration WithNetworkBackend(DaemonConfiguration configuration, string backend)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (!NetworkBackendNames.TryParse(backend, out var kind))
        {
            throw new ArgumentException(
                $"Unsupported network backend '{backend}'. Supported backends: {NetworkBackendNames.FormatSupported()}.",
                nameof(backend));
        }

        var normalized = Normalize(configuration);
        var canonical = NetworkBackendNames.ToName(kind);
        return new DaemonConfiguration
        {
            SchemaVersion = normalized.SchemaVersion,
            NodeName = normalized.NodeName,
            SshAccess = normalized.SshAccess,
            Storage = normalized.Storage,
            Bird = normalized.Bird,
            Network = CloneNetwork(normalized.Network, canonical),
            Security = normalized.Security,
            AuditAnchor = normalized.AuditAnchor,
            Tools = normalized.Tools,
            Logging = normalized.Logging
        };
    }

    /// <summary>
    /// Copies a network section while replacing its backend.
    /// </summary>
    /// <param name="network">Source network section.</param>
    /// <param name="backend">Canonical backend name.</param>
    /// <returns>The copied network section.</returns>
    private static NetworkOptions CloneNetwork(NetworkOptions network, string backend)
    {
        return new NetworkOptions
        {
            Backend = backend,
            CommitConfirmSeconds = network.CommitConfirmSeconds,
            ReconcileSeconds = network.ReconcileSeconds,
            InterfacesFile = network.InterfacesFile,
            InterfacesDirectory = network.InterfacesDirectory,
            IfUpDirectory = network.IfUpDirectory
        };
    }

    /// <summary>
    /// Validates the schema version, node name, listeners and security limits of a configuration.
    /// </summary>
    /// <param name="configuration">The configuration to validate.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="configuration"/> is null.</exception>
    /// <exception cref="InvalidDataException">Thrown when any configuration value is invalid.</exception>
    public static void Validate(DaemonConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (configuration.SchemaVersion != SchemaVersions.DaemonConfig)
        {
            throw new InvalidDataException($"Unsupported daemon config schema version {configuration.SchemaVersion}.");
        }

        if (!PathRules.IsValidNodeName(configuration.NodeName))
        {
            throw new InvalidDataException($"Invalid node name '{configuration.NodeName}'.");
        }

        ValidateSshAccess(configuration.SshAccess);

        if (configuration.Storage.KeepGenerations < 1)
        {
            throw new InvalidDataException("storage.keepGenerations must be at least 1.");
        }

        if (configuration.Security.MaxBodyBytes is < 1024 or > 8_388_608)
        {
            throw new InvalidDataException("security.maxBodyBytes must be between 1024 and 8388608.");
        }

        if (string.IsNullOrWhiteSpace(configuration.Bird.ConfigFile) ||
            !PathRules.TryNormalizeRelativePath(configuration.Bird.ConfigFile, out var configFile) ||
            configFile.Contains('/', StringComparison.Ordinal))
        {
            throw new InvalidDataException("bird.configFile must be a simple relative file name.");
        }

        var bird = configuration.Bird;
        if (bird.Enabled &&
            (string.IsNullOrWhiteSpace(bird.Root) || !Path.IsPathFullyQualified(bird.Root) ||
             string.IsNullOrWhiteSpace(bird.Binary) || !Path.IsPathFullyQualified(bird.Binary) ||
             bird.ValidationTimeoutSeconds is < 1 or > 300))
        {
            throw new InvalidDataException(
                "Enabled BIRD validation requires absolute bird.root and bird.binary paths and a timeout of 1 to 300 seconds.");
        }

        // Linux filesystem Unix sockets allow 107 bytes plus a terminating NUL.
        if (string.IsNullOrWhiteSpace(bird.QuerySocketPath) ||
            !bird.QuerySocketPath.StartsWith('/') ||
            bird.QuerySocketPath.Any(char.IsControl) ||
            Encoding.UTF8.GetByteCount(bird.QuerySocketPath) > 107)
        {
            throw new InvalidDataException("bird.querySocketPath must be an absolute Unix socket path of at most 107 UTF-8 bytes.");
        }

        if (bird.QueryRefreshSeconds is < 5 or > 60)
        {
            throw new InvalidDataException("bird.queryRefreshSeconds must be between 5 and 60.");
        }

        if (bird.AllowedNodeIncludes is null ||
            bird.AllowedNodeIncludes.Count > BirdIncludePolicy.MaximumNodeFiles ||
            bird.AllowedNodeIncludes.Any(static path => !BirdIncludePolicy.IsSupportedNodePath(path)) ||
            bird.AllowedNodeIncludes.Distinct(StringComparer.Ordinal).Count() != bird.AllowedNodeIncludes.Count)
        {
            throw new InvalidDataException("bird.allowedNodeIncludes must contain distinct absolute file names without glob syntax.");
        }

        if (string.IsNullOrWhiteSpace(bird.ConfigReadGroup) || bird.ConfigReadGroup.Length > 32 ||
            bird.ConfigReadGroup.Any(static character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-')))
        {
            throw new InvalidDataException("bird.configReadGroup must be a local group name.");
        }

        if (configuration.Network.CommitConfirmSeconds is < 1 or > 3600)
        {
            throw new InvalidDataException("network.commitConfirmSeconds must be between 1 and 3600.");
        }

        if (!NetworkBackendNames.TryParse(configuration.Network.Backend, out _))
        {
            throw new InvalidDataException(
                "network.backend must be one of " + NetworkBackendNames.FormatSupported() + ".");
        }

        if (configuration.AuditAnchor.Enabled)
        {
            if (!Uri.TryCreate(configuration.AuditAnchor.Endpoint, UriKind.Absolute, out var anchorUri) ||
                anchorUri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(anchorUri.UserInfo))
            {
                throw new InvalidDataException("auditAnchor.endpoint must be an HTTPS URL without embedded credentials when enabled.");
            }

            if (configuration.AuditAnchor.IntervalSeconds is < 5 or > 86400)
            {
                throw new InvalidDataException("auditAnchor.intervalSeconds must be between 5 and 86400.");
            }

            if (configuration.AuditAnchor.TimeoutSeconds is < 1 or > 120)
            {
                throw new InvalidDataException("auditAnchor.timeoutSeconds must be between 1 and 120.");
            }

            if (configuration.AuditAnchor.MaxPending is < 1 or > 10000)
            {
                throw new InvalidDataException("auditAnchor.maxPending must be between 1 and 10000.");
            }
        }
    }

    /// <summary>
    /// Rejects malformed role assignments before they can replace an active policy.
    /// </summary>
    /// <param name="options">The configured application access policy.</param>
    /// <exception cref="InvalidDataException">The policy contains an invalid or duplicate principal.</exception>
    public static void ValidateSshAccess(SshAccessOptions options)
    {
        if (options?.Principals is null || options.Principals.Count > 256)
        {
            throw new InvalidDataException("sshAccess.principals must contain at most 256 principals.");
        }

        var uids = new HashSet<uint>();
        var accounts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var principal in options.Principals)
        {
            if (principal is null || principal.Uid is 0 or uint.MaxValue ||
                !IsValidAccount(principal.Account) || principal.Role is not ("ReadOnly" or "Admin") ||
                !uids.Add(principal.Uid) || !accounts.Add(principal.Account))
            {
                throw new InvalidDataException("sshAccess.principals requires distinct non-root UIDs and local account names, with role ReadOnly or Admin.");
            }
        }
    }

    /// <summary>
    /// Checks an account name against the supported Linux login name format.
    /// </summary>
    /// <param name="account">The configured account name.</param>
    /// <returns>Whether the name can be used in an SSH access principal.</returns>
    private static bool IsValidAccount(string? account)
    {
        return account is { Length: >= 1 and <= 32 } &&
               (char.IsAsciiLetterLower(account[0]) || account[0] == '_') &&
               account.All(character => char.IsAsciiLetterLower(character) ||
                                        char.IsAsciiDigit(character) || character is '_' or '-');
    }
}
