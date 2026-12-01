using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.State;

/// <summary>
/// Represents state store data.
/// </summary>
public sealed class StateStore
{
    /// <summary>
    /// Stores the  root.
    /// </summary>
    private readonly string _root;
    /// <summary>
    /// Stores the  time provider.
    /// </summary>
    private readonly TimeProvider _timeProvider;
    /// <summary>
    /// Stores the  state path.
    /// </summary>
    private readonly string _statePath;
    /// <summary>
    /// Stores the  generations directory.
    /// </summary>
    private readonly string _generationsDirectory;
    /// <summary>
    /// Stores the  blobs directory.
    /// </summary>
    private readonly string _blobsDirectory;
    /// <summary>
    /// Stores the  secrets directory.
    /// </summary>
    private readonly string _secretsDirectory;

    /// <summary>
    /// Initializes a new instance of the StateStore class.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="timeProvider">The time provider.</param>
    /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

    /// <summary>
    /// Gets the root.
    /// </summary>
    public string Root => _root;

    /// <summary>
    /// Loads the state.
    /// </summary>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

    /// <summary>
    /// Saves the state.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public void SaveState(StateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        EnsureDirectories();
        WriteJson(_statePath, state, privateFile: true);
    }

    /// <summary>Restores an uninitialized node by removing the provisional state file.</summary>
    /// <exception cref="IOException">The state file cannot be removed.</exception>
    public void ClearState()
    {
        File.Delete(_statePath);
    }

    /// <summary>Discards a provisional generation after restoring its predecessor.</summary>
    /// <param name="generation">The canceled generation number.</param>
    /// <exception cref="IOException">The generation directory cannot be removed.</exception>
    public void DiscardGeneration(long generation)
    {
        var path = GetGenerationDirectory(generation);
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    /// Determines whether blob is present.
    /// </summary>
    /// <param name="sha256">The sha256.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    public bool HasBlob(string sha256)
    {
        return ContentHash.IsValidSha256Hex(sha256) && File.Exists(GetBlobPath(sha256));
    }

    /// <summary>
    /// Attempts to get blob.
    /// </summary>
    /// <param name="sha256">The sha256.</param>
    /// <param name="content">The content.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    public bool TryGetBlob(string sha256, out byte[] content)
    {
        return TryGetBlob(sha256, int.MaxValue, out content);
    }

    /// <summary>Reads and verifies a blob whose bytes fit within the supplied limit.</summary>
    /// <param name="sha256">Expected content digest.</param>
    /// <param name="maxBytes">Maximum bytes to allocate for blob content.</param>
    /// <param name="content">Verified content when the blob exists and matches its digest.</param>
    /// <returns>Whether a verified blob was available.</returns>
    /// <exception cref="InvalidDataException">The blob is larger than the limit.</exception>
    public bool TryGetBlob(string sha256, long maxBytes, out byte[] content)
    {
        content = [];
        if (!ContentHash.IsValidSha256Hex(sha256))
        {
            return false;
        }

        try
        {
            using var stream = File.OpenRead(GetBlobPath(sha256));
            var length = stream.Length;
            if (length > maxBytes || length > int.MaxValue)
            {
                throw new InvalidDataException("The blob exceeds the permitted size.");
            }

            var bytes = new byte[(int)length];
            stream.ReadExactly(bytes);
            if (!string.Equals(ContentHash.Sha256Hex(bytes), sha256, StringComparison.Ordinal))
            {
                return false;
            }

            content = bytes;
            return true;
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Performs the put blob operation.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <returns>The resulting string.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

    /// <summary>
    /// Performs the put secret operation.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="value">The value.</param>
    /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public void PutSecret(string id, string value)
    {
        if (!PathRules.IsValidBlockId(id))
        {
            throw new ArgumentException($"Invalid secret id '{id}'.", nameof(id));
        }

        EnsureDirectories();
        WriteBytes(Path.Combine(_secretsDirectory, id), System.Text.Encoding.UTF8.GetBytes(value), privateFile: true);
    }

    /// <summary>
    /// Attempts to get secret.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <param name="value">The value.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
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

    /// <summary>
    /// Determines whether secret is present.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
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

    /// <summary>
    /// Performs the list secret ids operation.
    /// </summary>
    /// <returns>The resulting collection.</returns>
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

    /// <summary>
    /// Saves the generation.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <param name="files">The files.</param>
    /// <param name="includeSnapshots">Captured node inputs retained outside the deployable BIRD tree.</param>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public void SaveGeneration(GenerationRecord record, IReadOnlyDictionary<string, byte[]> files,
        IReadOnlyDictionary<string, byte[]>? includeSnapshots = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(files);

        var directory = GetGenerationDirectory(record.Generation);
        Directory.CreateDirectory(directory);
        SaveGenerationFiles(Path.Combine(directory, "bird"), files);
        if (includeSnapshots is { Count: > 0 })
        {
            SaveGenerationFiles(Path.Combine(directory, "bird-includes"), includeSnapshots);
        }

        WriteJson(Path.Combine(directory, "generation.json"), record, privateFile: false);
    }

    /// <summary>Persists each relative path in a generation subtree.</summary>
    /// <param name="directory">The generation subtree.</param>
    /// <param name="files">Paths and contents to persist.</param>
    /// <exception cref="InvalidDataException">A generation path is invalid.</exception>
    /// <exception cref="IOException">A generation file cannot be written.</exception>
    private static void SaveGenerationFiles(string directory, IReadOnlyDictionary<string, byte[]> files)
    {
        Directory.CreateDirectory(directory);
        foreach (var pair in files)
        {
            if (!PathRules.TryNormalizeRelativePath(pair.Key, out var relativePath))
            {
                throw new InvalidDataException($"Invalid generation file path '{pair.Key}'.");
            }

            var target = Path.Combine(directory, relativePath.Replace('/', Path.DirectorySeparatorChar));
            WriteBytes(target, pair.Value, privateFile: false);
        }
    }

    /// <summary>
    /// Loads the generation.
    /// </summary>
    /// <param name="generation">The generation.</param>
    /// <returns>The result of the operation.</returns>
    public GenerationRecord? LoadGeneration(long generation)
    {
        var directory = GetGenerationDirectory(generation);
        var recordPath = Path.Combine(directory, "generation.json");
        return File.Exists(recordPath) ? ReadJson<GenerationRecord>(recordPath) : null;
    }

    /// <summary>
    /// Loads the generation files.
    /// </summary>
    /// <param name="generation">The generation.</param>
    /// <returns>The result of the operation.</returns>
    public IReadOnlyDictionary<string, byte[]> LoadGenerationFiles(long generation)
    {
        return ReadGenerationFiles(Path.Combine(GetGenerationDirectory(generation), "bird"));
    }

    /// <summary>Enumerates deployed files without reading their contents.</summary>
    /// <param name="generation">The generation whose deployed files are enumerated.</param>
    /// <returns>The BIRD-relative and stored paths of each deployed file.</returns>
    /// <exception cref="IOException">The generation directory cannot be enumerated.</exception>
    /// <exception cref="UnauthorizedAccessException">The generation directory cannot be accessed.</exception>
    public IEnumerable<(string RelativePath, string StoredPath)> EnumerateGenerationFilePaths(long generation)
    {
        return EnumerateFilePaths(Path.Combine(GetGenerationDirectory(generation), "bird"));
    }

    /// <summary>Loads the exact bytes of a deployed file in a generation.</summary>
    /// <param name="generation">The generation that owns the file.</param>
    /// <param name="path">The file path relative to the BIRD root.</param>
    /// <returns>The stored file, or null if unavailable.</returns>
    /// <exception cref="InvalidDataException">The requested path is invalid.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public byte[]? LoadGenerationFile(long generation, string path)
    {
        if (!PathRules.TryNormalizeRelativePath(path, out var relativePath))
        {
            throw new InvalidDataException($"Invalid generation file path '{path}'.");
        }

        var file = Path.Combine(GetGenerationDirectory(generation), "bird", relativePath.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            return File.ReadAllBytes(file);
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Loads captured node inputs, including the snapshots embedded in older generation trees.</summary>
    /// <param name="generation">The generation whose inputs are being replayed.</param>
    /// <returns>The captured files keyed by their reserved BIRD asset paths.</returns>
    /// <exception cref="IOException">A captured input cannot be read.</exception>
    public IReadOnlyDictionary<string, byte[]> LoadGenerationIncludes(long generation)
    {
        var directory = GetGenerationDirectory(generation);
        var captured = Path.Combine(directory, "bird-includes");
        return Directory.Exists(captured)
            ? ReadGenerationFiles(captured)
            : ReadGenerationFiles(Path.Combine(directory, "bird",
                BirdIncludePolicy.SnapshotPrefix.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar)))
                .ToDictionary(static pair => BirdIncludePolicy.SnapshotPrefix + pair.Key,
                    static pair => pair.Value, StringComparer.Ordinal);
    }

    /// <summary>Reads all the relative paths and contents in a generation subtree.</summary>
    /// <param name="directory">The path of the generation subtree.</param>
    /// <returns>The captured relative paths and file contents.</returns>
    /// <exception cref="IOException">A generation file cannot be read.</exception>
    private static Dictionary<string, byte[]> ReadGenerationFiles(string directory)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (relativePath, storedPath) in EnumerateFilePaths(directory))
        {
            files[relativePath] = File.ReadAllBytes(storedPath);
        }

        return files;
    }

    /// <summary>Enumerates normalized paths under a generation subtree.</summary>
    /// <param name="directory">The root of the subtree to enumerate.</param>
    /// <returns>The relative and stored paths in enumeration order.</returns>
    /// <exception cref="IOException">The directory cannot be enumerated.</exception>
    /// <exception cref="UnauthorizedAccessException">The directory cannot be accessed.</exception>
    private static IEnumerable<(string RelativePath, string StoredPath)> EnumerateFilePaths(string directory)
    {
        if (!Directory.Exists(directory))
        {
            yield break;
        }

        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            yield return (Path.GetRelativePath(directory, path).Replace(Path.DirectorySeparatorChar, '/'), path);
        }
    }

    /// <summary>
    /// Performs the list generations operation.
    /// </summary>
    /// <returns>The resulting collection.</returns>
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

    /// <summary>
    /// Performs the prune generations operation.
    /// </summary>
    /// <param name="keep">The keep.</param>
    /// <param name="protectedGeneration">The protected generation.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

    /// <summary>
    /// Performs the garbage collect blobs operation.
    /// </summary>
    /// <param name="referencedBlobs">The referenced blobs.</param>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

    /// <summary>
    /// Gets the utc now.
    /// </summary>
    public DateTimeOffset UtcNow => _timeProvider.GetUtcNow();

    /// <summary>
    /// Ensures the directories.
    /// </summary>
    private void EnsureDirectories()
    {
        Directory.CreateDirectory(_root);
        Directory.CreateDirectory(_generationsDirectory);
        Directory.CreateDirectory(_blobsDirectory);
        Directory.CreateDirectory(_secretsDirectory);
        SetUnixMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        SetUnixMode(_secretsDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>
    /// Gets the generation directory.
    /// </summary>
    /// <param name="generation">The generation.</param>
    /// <returns>The resulting string.</returns>
    private string GetGenerationDirectory(long generation)
    {
        return Path.Combine(_generationsDirectory, generation.ToString("D6", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Gets the blob path.
    /// </summary>
    /// <param name="sha256">The sha256.</param>
    /// <returns>The resulting string.</returns>
    private string GetBlobPath(string sha256)
    {
        return Path.Combine(_blobsDirectory, sha256[..2], sha256);
    }

    /// <summary>
    /// Reads the json.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static T ReadJson<T>(string path)
    {
        var typeInfo = GetTypeInfo<T>();
        var text = File.ReadAllText(path);
        return JsonSerializer.Deserialize(text, typeInfo)
               ?? throw new InvalidDataException($"Unable to deserialize '{path}'.");
    }

    /// <summary>
    /// Writes the json.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="value">The value.</param>
    /// <param name="privateFile">The private file.</param>
    private static void WriteJson<T>(string path, T value, bool privateFile)
    {
        var typeInfo = GetTypeInfo<T>();
        var json = JsonSerializer.Serialize(value, typeInfo);
        WriteBytes(path, System.Text.Encoding.UTF8.GetBytes(json), privateFile);
    }

    /// <summary>
    /// Gets the type info.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static JsonTypeInfo<T> GetTypeInfo<T>()
    {
        return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
               ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
    }

    /// <summary>
    /// Writes the bytes.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="content">The content.</param>
    /// <param name="privateFile">The private file.</param>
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

    /// <summary>
    /// Sets the unix mode.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="mode">The mode.</param>
    private static void SetUnixMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(path, mode);
        }
    }
}
