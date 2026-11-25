using Dn42Daemon.Contracts;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Networking.Persistence;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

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

        var text = File.ReadAllText(fullPath);
        var typeInfo = Dn42JsonContext.Default.GetTypeInfo(typeof(DaemonConfiguration)) as JsonTypeInfo<DaemonConfiguration>
            ?? throw new InvalidOperationException("DaemonConfiguration JSON type info is missing.");
        var parsed = JsonSerializer.Deserialize(text, typeInfo)
            ?? throw new InvalidDataException("Unable to deserialize daemon.json.");
        var configuration = Normalize(parsed);

        Validate(configuration);
        return configuration;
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
            Listen = parsed.Listen ?? [.. defaults.Listen],
            AllowedCidrs = parsed.AllowedCidrs ?? [.. defaults.AllowedCidrs],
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
            Listen = [.. normalized.Listen],
            AllowedCidrs = [.. normalized.AllowedCidrs],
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

        if (configuration.Listen.Count == 0)
        {
            throw new InvalidDataException("At least one listen URL is required.");
        }

        var hasNonLoopback = false;
        foreach (var listen in configuration.Listen)
        {
            if (!Uri.TryCreate(listen, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Listen URL '{listen}' must be an absolute http:// URL.");
            }

            if (!IsLoopback(uri.Host))
            {
                hasNonLoopback = true;
            }
        }

        if (hasNonLoopback && configuration.AllowedCidrs.Count == 0)
        {
            throw new InvalidDataException("Non-loopback listen URLs require at least one allowed CIDR.");
        }

        foreach (var cidr in configuration.AllowedCidrs)
        {
            if (!NetworkRules.TryParseCidr(cidr, out _))
            {
                throw new InvalidDataException($"Invalid allowed CIDR '{cidr}'.");
            }
        }

        if (configuration.Storage.KeepGenerations < 1)
        {
            throw new InvalidDataException("storage.keepGenerations must be at least 1.");
        }

        if (configuration.Security.MaxBodyBytes < 1024)
        {
            throw new InvalidDataException("security.maxBodyBytes is too small.");
        }

        if (configuration.Security.SessionIdleMinutes < 1 ||
            configuration.Security.SessionMaxHours < 1 ||
            configuration.Security.ClockSkewSeconds < 0)
        {
            throw new InvalidDataException("Invalid session security limits.");
        }

        if (string.IsNullOrWhiteSpace(configuration.Bird.ConfigFile) ||
            !PathRules.TryNormalizeRelativePath(configuration.Bird.ConfigFile, out _))
        {
            throw new InvalidDataException("bird.configFile must be a simple relative file name.");
        }

        if (configuration.Network.CommitConfirmSeconds is < 0 or > 3600)
        {
            throw new InvalidDataException("network.commitConfirmSeconds must be between 0 and 3600.");
        }

        if (!NetworkBackendNames.TryParse(configuration.Network.Backend, out _))
        {
            throw new InvalidDataException(
                "network.backend must be one of " + NetworkBackendNames.FormatSupported() + ".");
        }

        if (configuration.AuditAnchor.Enabled)
        {
            if (!Uri.TryCreate(configuration.AuditAnchor.Endpoint, UriKind.Absolute, out var anchorUri) ||
                (anchorUri.Scheme != Uri.UriSchemeHttp && anchorUri.Scheme != Uri.UriSchemeHttps))
            {
                throw new InvalidDataException("auditAnchor.endpoint must be an absolute http/https URL when enabled.");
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
    /// Determines whether a host string represents a loopback address.
    /// </summary>
    /// <param name="host">The host name or IP address to check.</param>
    /// <returns><see langword="true"/> when the host is localhost or a loopback IP; otherwise <see langword="false"/>.</returns>
    public static bool IsLoopback(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);
    }
}
