using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.State
{
    public sealed class StateStore
    {
        private readonly string _root;
        private readonly TimeProvider _timeProvider;
        private readonly string _statePath;
        private readonly string _generationsDirectory;
        private readonly string _blobsDirectory;
        private readonly string _secretsDirectory;

        public StateStore(string root, TimeProvider? timeProvider = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            _root = Path.GetFullPath(root);
            _timeProvider = timeProvider ?? TimeProvider.System;
            _statePath = Path.Combine(_root, "state.json");
            _generationsDirectory = Path.Combine(_root, "generations");
            _blobsDirectory = Path.Combine(_root, "blobs");
            _secretsDirectory = Path.Combine(_root, "secrets");
        }

        public string Root => _root;

        public StateSnapshot? LoadState()
        {
            if (!File.Exists(_statePath))
            {
                return null;
            }

            var state = ReadJson<StateSnapshot>(_statePath);
            if (state.SchemaVersion != Contracts.SchemaVersions.State)
            {
                throw new InvalidDataException($"Unsupported state schema version {state.SchemaVersion}.");
            }

            return state;
        }

        public void SaveState(StateSnapshot state)
        {
            ArgumentNullException.ThrowIfNull(state);
            EnsureDirectories();
            WriteJson(_statePath, state, privateFile: true);
        }

        public bool HasBlob(string sha256)
        {
            return ContentHash.IsValidSha256Hex(sha256) && File.Exists(GetBlobPath(sha256));
        }

        public bool TryGetBlob(string sha256, out byte[] content)
        {
            content = [];
            if (!ContentHash.IsValidSha256Hex(sha256))
            {
                return false;
            }

            var path = GetBlobPath(sha256);
            if (!File.Exists(path))
            {
                return false;
            }

            content = File.ReadAllBytes(path);
            return string.Equals(ContentHash.Sha256Hex(content), sha256, StringComparison.Ordinal);
        }

        public string PutBlob(byte[] content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var hash = ContentHash.Sha256Hex(content);
            var path = GetBlobPath(hash);
            if (!File.Exists(path))
            {
                WriteBytes(path, content, privateFile: false);
            }

            return hash;
        }

        public void PutSecret(string id, string value)
        {
            if (!PathRules.IsValidBlockId(id))
            {
                throw new ArgumentException($"Invalid secret id '{id}'.", nameof(id));
            }

            EnsureDirectories();
            WriteBytes(Path.Combine(_secretsDirectory, id), System.Text.Encoding.UTF8.GetBytes(value), privateFile: true);
        }

        public bool TryGetSecret(string id, out string value)
        {
            value = string.Empty;
            if (!PathRules.IsValidBlockId(id))
            {
                return false;
            }

            var path = Path.Combine(_secretsDirectory, id);
            if (!File.Exists(path))
            {
                return false;
            }

            value = File.ReadAllText(path);
            return true;
        }

        public bool HasSecret(string id)
        {
            return PathRules.IsValidBlockId(id) && File.Exists(Path.Combine(_secretsDirectory, id));
        }

        /// <summary>
        /// Deletes a stored secret. Returns true when a file was actually removed.
        /// </summary>
        public bool DeleteSecret(string id)
        {
            if (!PathRules.IsValidBlockId(id))
            {
                return false;
            }

            var path = Path.Combine(_secretsDirectory, id);
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }

        public IReadOnlyList<string> ListSecretIds()
        {
            if (!Directory.Exists(_secretsDirectory))
            {
                return [];
            }

            return Directory.EnumerateFiles(_secretsDirectory)
                .Select(Path.GetFileName)
                .Where(static name => name is not null)
                .Cast<string>()
                .OrderBy(static name => name, StringComparer.Ordinal)
                .ToList();
        }

        public void SaveGeneration(GenerationRecord record, IReadOnlyDictionary<string, byte[]> files)
        {
            ArgumentNullException.ThrowIfNull(record);
            ArgumentNullException.ThrowIfNull(files);

            var directory = GetGenerationDirectory(record.Generation);
            Directory.CreateDirectory(directory);
            var birdDirectory = Path.Combine(directory, "bird");
            Directory.CreateDirectory(birdDirectory);

            foreach (var pair in files)
            {
                if (!PathRules.TryNormalizeRelativePath(pair.Key, out var relativePath))
                {
                    throw new InvalidDataException($"Invalid generation file path '{pair.Key}'.");
                }

                var target = Path.Combine(birdDirectory, relativePath.Replace('/', Path.DirectorySeparatorChar));
                WriteBytes(target, pair.Value, privateFile: false);
            }

            WriteJson(Path.Combine(directory, "generation.json"), record, privateFile: false);
        }

        public GenerationRecord? LoadGeneration(long generation)
        {
            var directory = GetGenerationDirectory(generation);
            var recordPath = Path.Combine(directory, "generation.json");
            return File.Exists(recordPath) ? ReadJson<GenerationRecord>(recordPath) : null;
        }

        public IReadOnlyDictionary<string, byte[]> LoadGenerationFiles(long generation)
        {
            var birdDirectory = Path.Combine(GetGenerationDirectory(generation), "bird");
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            if (!Directory.Exists(birdDirectory))
            {
                return files;
            }

            foreach (var path in Directory.EnumerateFiles(birdDirectory, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(birdDirectory, path).Replace(Path.DirectorySeparatorChar, '/');
                files[relative] = File.ReadAllBytes(path);
            }

            return files;
        }

        public IReadOnlyList<GenerationRecord> ListGenerations()
        {
            if (!Directory.Exists(_generationsDirectory))
            {
                return [];
            }

            var records = new List<GenerationRecord>();
            foreach (var directory in Directory.EnumerateDirectories(_generationsDirectory))
            {
                var recordPath = Path.Combine(directory, "generation.json");
                if (File.Exists(recordPath))
                {
                    records.Add(ReadJson<GenerationRecord>(recordPath));
                }
            }

            return records.OrderByDescending(static record => record.Generation).ToList();
        }

        public void PruneGenerations(int keep, long? protectedGeneration = null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);

            var records = ListGenerations().ToList();
            var keepSet = new HashSet<long>(
                records.Take(keep).Select(static record => record.Generation),
                EqualityComparer<long>.Default);
            if (protectedGeneration is not null)
            {
                keepSet.Add(protectedGeneration.Value);
            }

            var referencedBlobs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var record in records)
            {
                if (keepSet.Contains(record.Generation))
                {
                    foreach (var block in record.Blocks)
                    {
                        referencedBlobs.Add(block.Sha256);
                    }

                    foreach (var asset in record.Assets)
                    {
                        referencedBlobs.Add(asset.Sha256);
                    }
                }
                else
                {
                    var directory = GetGenerationDirectory(record.Generation);
                    if (Directory.Exists(directory))
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                }
            }

            GarbageCollectBlobs(referencedBlobs);
        }

        public void GarbageCollectBlobs(IReadOnlySet<string> referencedBlobs)
        {
            ArgumentNullException.ThrowIfNull(referencedBlobs);
            if (!Directory.Exists(_blobsDirectory))
            {
                return;
            }

            foreach (var path in Directory.EnumerateFiles(_blobsDirectory, "*", SearchOption.AllDirectories))
            {
                var hash = Path.GetFileName(path);
                if (!referencedBlobs.Contains(hash))
                {
                    File.Delete(path);
                }
            }
        }

        public DateTimeOffset UtcNow => _timeProvider.GetUtcNow();

        private void EnsureDirectories()
        {
            Directory.CreateDirectory(_root);
            Directory.CreateDirectory(_generationsDirectory);
            Directory.CreateDirectory(_blobsDirectory);
            Directory.CreateDirectory(_secretsDirectory);
            SetUnixMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            SetUnixMode(_secretsDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        private string GetGenerationDirectory(long generation)
        {
            return Path.Combine(_generationsDirectory, generation.ToString("D6", CultureInfo.InvariantCulture));
        }

        private string GetBlobPath(string sha256)
        {
            return Path.Combine(_blobsDirectory, sha256[..2], sha256);
        }

        private static T ReadJson<T>(string path)
        {
            var typeInfo = GetTypeInfo<T>();
            var text = File.ReadAllText(path);
            return JsonSerializer.Deserialize(text, typeInfo)
                   ?? throw new InvalidDataException($"Unable to deserialize '{path}'.");
        }

        private static void WriteJson<T>(string path, T value, bool privateFile)
        {
            var typeInfo = GetTypeInfo<T>();
            var json = JsonSerializer.Serialize(value, typeInfo);
            WriteBytes(path, System.Text.Encoding.UTF8.GetBytes(json), privateFile);
        }

        private static JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }

        private static void WriteBytes(string path, byte[] content, bool privateFile)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporaryPath = path + ".tmp." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            if (privateFile)
            {
                SetUnixMode(temporaryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }

        private static void SetUnixMode(string path, UnixFileMode mode)
        {
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(path, mode);
            }
        }
    }
}
