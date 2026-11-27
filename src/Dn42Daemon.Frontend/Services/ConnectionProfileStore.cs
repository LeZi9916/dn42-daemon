using Dn42Daemon.Contracts.Hashing;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Document stored at <c>%APPDATA%/Dn42Daemon/connections.json</c>. Only profile data without
/// passphrases or private key material is serialized.
/// </summary>
public sealed class ConnectionProfileDocument
{
    /// <summary>
    /// Gets or sets the schema Version.
    /// </summary>
    public int SchemaVersion { get; init; } = 2;

    /// <summary>
    /// Gets or sets the last Node Name.
    /// </summary>
    public string? LastNodeName { get; init; }

    /// <summary>
    /// Gets or sets the profiles.
    /// </summary>
    public List<ConnectionProfileModel> Profiles { get; init; } = [];
}

/// <summary>
/// Stores and retrieves connection Profile data.
/// </summary>
public sealed class ConnectionProfileStore
{
    /// <summary>
    /// Defines the app Directory Name constant.
    /// </summary>
    public const string AppDirectoryName = "Dn42Daemon";
    /// <summary>
    /// Defines the file Name constant.
    /// </summary>
    public const string FileName = "connections.json";

    /// <summary>
    /// Shared static state for json Options.
    /// </summary>
    private static readonly JsonSerializerOptions s_jsonOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// Backing field that stores the store Path.
    /// </summary>
    private readonly string _storePath;

    /// <summary>
    /// Retrieves the local project directory used to isolate connection records.
    /// </summary>
    private readonly Func<string?>? _projectRoot;

    /// <summary>
    /// Initializes a new instance of the ConnectionProfileStore class.
    /// </summary>
    public ConnectionProfileStore()
        : this(GetDefaultPath())
    {
    }

    /// <summary>
    /// Initializes a new instance of the ConnectionProfileStore class.
    /// </summary>
    /// <param name="storePath">The local settings path.</param>
    /// <param name="projectRoot">The optional source of the active project directory.</param>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    public ConnectionProfileStore(string storePath, Func<string?>? projectRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storePath);
        _storePath = Path.GetFullPath(storePath);
        _projectRoot = projectRoot;
    }

    /// <summary>
    /// Gets or sets the store Path.
    /// </summary>
    public string StorePath
    {
        get
        {
            if (_projectRoot is null)
            {
                return _storePath;
            }

            var projectRoot = _projectRoot();
            var projectKey = projectRoot is null ? "unassigned" : GetProjectScope(projectRoot);
            return Path.Combine(Path.GetDirectoryName(_storePath)!, "projects", projectKey, Path.GetFileName(_storePath));
        }
    }

    /// <summary>
    /// Returns the local storage scope for a project directory.
    /// </summary>
    /// <param name="projectRoot">The project directory.</param>
    /// <returns>A stable digest of the canonical local path.</returns>
    internal static string GetProjectScope(string projectRoot)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        return ContentHash.Sha256Hex(OperatingSystem.IsWindows() ? normalized.ToUpperInvariant() : normalized);
    }

    /// <summary>
    /// Gets the default Path.
    /// </summary>
    /// <returns>The resulting string.</returns>
    public static string GetDefaultPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDirectoryName,
            FileName);
    }

    /// <summary>
    /// Loads the the value.
    /// </summary>
    /// <returns>The connection Profile Document.</returns>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="JsonException">Thrown when JSON parsing or serialization fails.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    public ConnectionProfileDocument Load()
    {
        try
        {
            var path = StorePath;
            if (!File.Exists(path))
            {
                return new ConnectionProfileDocument();
            }

            var json = File.ReadAllText(path, Encoding.UTF8);
            var document = JsonSerializer.Deserialize<ConnectionProfileDocument>(json, s_jsonOptions);
            if (document is null)
            {
                return new ConnectionProfileDocument();
            }

            return new ConnectionProfileDocument
            {
                SchemaVersion = document.SchemaVersion,
                LastNodeName = string.IsNullOrWhiteSpace(document.LastNodeName)
                    ? null
                    : document.LastNodeName.Trim(),
                Profiles = Canonicalize(document.Profiles)
            };
        }
        catch (IOException)
        {
            return new ConnectionProfileDocument();
        }
        catch (UnauthorizedAccessException)
        {
            return new ConnectionProfileDocument();
        }
        catch (JsonException)
        {
            return new ConnectionProfileDocument();
        }
    }

    /// <summary>
    /// Saves the the value.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public void Save(ConnectionProfileDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var path = StorePath;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(document, s_jsonOptions);
        var temporaryPath = path + ".tmp";
        File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
        File.Move(temporaryPath, path, overwrite: true);
    }

    /// <summary>
    /// Saves the profile.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    public void SaveProfile(ConnectionProfileModel profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.NodeName);

        var canonical = NormalizeProfile(profile);
        var document = Load();
        var profiles = document.Profiles
            .Where(existing => !string.Equals(existing.NodeName, canonical.NodeName, StringComparison.Ordinal))
            .ToList();
        profiles.Insert(0, canonical);
        Save(new ConnectionProfileDocument
        {
            SchemaVersion = document.SchemaVersion,
            LastNodeName = canonical.NodeName,
            Profiles = profiles
        });
    }

    /// <summary>
    /// Removes the profile for <paramref name="nodeName"/>. Returns true when a profile was
    /// removed. When the removed node was the last selected node, the selection moves to the
    /// first remaining profile.
    /// </summary>
    public bool Remove(string? nodeName)
    {
        if (string.IsNullOrWhiteSpace(nodeName))
        {
            return false;
        }

        var key = nodeName.Trim();
        var document = Load();
        var removed = document.Profiles.RemoveAll(
            profile => string.Equals(profile.NodeName, key, StringComparison.Ordinal)) > 0;
        if (!removed)
        {
            return false;
        }

        var lastNodeName = document.LastNodeName;
        if (string.Equals(lastNodeName, key, StringComparison.Ordinal))
        {
            lastNodeName = document.Profiles.FirstOrDefault()?.NodeName;
        }

        Save(new ConnectionProfileDocument
        {
            SchemaVersion = document.SchemaVersion,
            LastNodeName = lastNodeName,
            Profiles = document.Profiles
        });
        return true;
    }

    /// <summary>
    /// Finds the the value.
    /// </summary>
    /// <param name="nodeName">The optional node Name.</param>
    /// <returns>The resulting connection Profile Model, or `null` when unavailable.</returns>
    public ConnectionProfileModel? Find(string? nodeName)
    {
        if (string.IsNullOrWhiteSpace(nodeName))
        {
            return null;
        }

        var key = nodeName.Trim();
        return Load().Profiles.FirstOrDefault(
            profile => string.Equals(profile.NodeName, key, StringComparison.Ordinal));
    }

    /// <summary>
    /// Trims profile text fields, drops blank node names and keeps the first profile for each
    /// node name. Serialized connections.json entries from older builds may contain duplicates
    /// or padded values.
    /// </summary>
    public static List<ConnectionProfileModel> Canonicalize(IEnumerable<ConnectionProfileModel>? profiles)
    {
        var result = new List<ConnectionProfileModel>();
        if (profiles is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in profiles)
        {
            if (profile is null || string.IsNullOrWhiteSpace(profile.NodeName))
            {
                continue;
            }

            var canonical = NormalizeProfile(profile);
            if (seen.Add(canonical.NodeName))
            {
                result.Add(canonical);
            }
        }

        return result;
    }

    /// <summary>
    /// Performs normalize Profile.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <returns>The connection Profile Model.</returns>
    private static ConnectionProfileModel NormalizeProfile(ConnectionProfileModel profile)
    {
        return new ConnectionProfileModel
        {
            NodeName = profile.NodeName?.Trim() ?? string.Empty,
            SshHost = profile.SshHost?.Trim() ?? string.Empty,
            SshUser = profile.SshUser?.Trim() ?? string.Empty,
            SshPort = profile.SshPort,
            SshHostKeyFingerprint = profile.SshHostKeyFingerprint?.Trim() ?? string.Empty,
            SshPrivateKeyPath = profile.SshPrivateKeyPath?.Trim() ?? string.Empty,
            SshAgentKeyFingerprint = profile.SshAgentKeyFingerprint?.Trim() ?? string.Empty
        };
    }
}
