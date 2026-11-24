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

                document.Profiles.RemoveAll(static profile => string.IsNullOrWhiteSpace(profile.NodeName));
                return document;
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

            var document = Load();
            var profiles = document.Profiles
                .Where(existing => !string.Equals(existing.NodeName, profile.NodeName, StringComparison.Ordinal))
                .ToList();
            profiles.Insert(0, profile);
            Save(new ConnectionProfileDocument
            {
                SchemaVersion = document.SchemaVersion,
                LastNodeName = profile.NodeName,
                Profiles = profiles
            });
        }

        public ConnectionProfileModel? Find(string? nodeName)
        {
            if (string.IsNullOrWhiteSpace(nodeName))
            {
                return null;
            }

            return Load().Profiles.FirstOrDefault(
                profile => string.Equals(profile.NodeName, nodeName, StringComparison.Ordinal));
        }
    }
}
