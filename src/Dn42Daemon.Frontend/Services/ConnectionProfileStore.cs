using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Document stored at <c>%APPDATA%/Dn42Daemon/connections.json</c>. Only profile data without
    /// passphrases or private key material is serialized.
    /// </summary>
    public sealed class ConnectionProfileDocument
    {
        public int SchemaVersion { get; init; } = 1;

        public string? LastNodeName { get; init; }

        public List<ConnectionProfileModel> Profiles { get; init; } = [];
    }

    public sealed class ConnectionProfileStore
    {
        public const string AppDirectoryName = "Dn42Daemon";
        public const string FileName = "connections.json";

        private static readonly JsonSerializerOptions s_jsonOptions = new()
        {
            WriteIndented = true
        };

        private readonly string _storePath;

        public ConnectionProfileStore()
            : this(GetDefaultPath())
        {
        }

        public ConnectionProfileStore(string storePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(storePath);
            _storePath = Path.GetFullPath(storePath);
        }

        public string StorePath => _storePath;

        public static string GetDefaultPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppDirectoryName,
                FileName);
        }

        public ConnectionProfileDocument Load()
        {
            try
            {
                if (!File.Exists(_storePath))
                {
                    return new ConnectionProfileDocument();
                }

                var json = File.ReadAllText(_storePath, Encoding.UTF8);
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

        public void Save(ConnectionProfileDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);
            var directory = Path.GetDirectoryName(_storePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(document, s_jsonOptions);
            var temporaryPath = _storePath + ".tmp";
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            File.Move(temporaryPath, _storePath, overwrite: true);
        }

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

        private static ConnectionProfileModel NormalizeProfile(ConnectionProfileModel profile)
        {
            return new ConnectionProfileModel
            {
                NodeName = profile.NodeName?.Trim() ?? string.Empty,
                BaseUrl = profile.BaseUrl?.Trim() ?? string.Empty,
                UseSshTunnel = profile.UseSshTunnel,
                SshHost = profile.SshHost?.Trim() ?? string.Empty,
                SshUser = profile.SshUser?.Trim() ?? string.Empty,
                SshPort = profile.SshPort,
                RemotePort = profile.RemotePort,
                SshPrincipal = profile.SshPrincipal?.Trim() ?? string.Empty,
                SshPrivateKeyPath = profile.SshPrivateKeyPath?.Trim() ?? string.Empty,
                AuthenticationMethod = profile.AuthenticationMethod,
                PinnedPgpFingerprint = NodeConnectionResolver.NormalizeFingerprintOrEmpty(profile.PinnedPgpFingerprint),
                PinnedPgpPublicKeyArmored = profile.PinnedPgpPublicKeyArmored?.Trim() ?? string.Empty,
                AdminSecretKeyPath = profile.AdminSecretKeyPath?.Trim() ?? string.Empty
            };
        }
    }
}
