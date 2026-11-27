using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking;
using Dn42Daemon.Core.Networking.Persistence;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Daemon.Apply;

/// <summary>Holds the one node change that may still require compensation or finalization.</summary>
internal sealed class ApplyRecoveryJournal(string root)
{
    /// <summary>Stores the absolute path of the private recovery record.</summary>
    private readonly string _path = Path.Combine(Path.GetFullPath(root), "apply-recovery.json");

    /// <summary>Reads the private recovery record or returns null when no change is in progress.</summary>
    /// <returns>The current recovery record.</returns>
    /// <exception cref="IOException">The record cannot be read.</exception>
    /// <exception cref="JsonException">The record is malformed.</exception>
    internal ApplyRecoveryRecord? Read()
    {
        return DurableApplyFile.Read(_path, ApplyRecoveryJsonContext.Default.ApplyRecoveryRecord);
    }

    /// <summary>Saves a recovery checkpoint before the corresponding effect is allowed to run.</summary>
    /// <param name="record">The new durable checkpoint.</param>
    /// <exception cref="IOException">The checkpoint cannot be persisted.</exception>
    internal void Save(ApplyRecoveryRecord record)
    {
        DurableApplyFile.Write(_path, record, ApplyRecoveryJsonContext.Default.ApplyRecoveryRecord);
    }

    /// <summary>Removes the recovery record after the terminal outcome is durable.</summary>
    /// <exception cref="IOException">The record cannot be deleted or synchronized.</exception>
    internal void Clear()
    {
        File.Delete(_path);
        DurableApplyFile.SyncDirectory(Path.GetDirectoryName(_path)!);
    }
}

/// <summary>Identifies the intended action when a node change is interrupted.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApplyRecoveryPhase>))]
internal enum ApplyRecoveryPhase
{
    /// <summary>Side effects may have started and must be compensated on restart.</summary>
    Applying,
    /// <summary>The candidate state is committed provisionally until its deadline.</summary>
    AwaitingConfirmation,
    /// <summary>The candidate must be finalized, even if the process stops.</summary>
    Committed,
    /// <summary>Compensation could not be completed and requires repair.</summary>
    RecoveryRequired
}

/// <summary>Contains the private before-images and write-ahead inverses of one node change.</summary>
internal sealed class ApplyRecoveryRecord
{
    /// <summary>Gets the operation ID used for the recovery record and outcome.</summary>
    public required string OperationId { get; init; }

    /// <summary>Gets the configured persistence backend at admission.</summary>
    public required string Backend { get; init; }

    /// <summary>Gets the active state before this operation, if it existed.</summary>
    public StateSnapshot? PreviousState { get; init; }

    /// <summary>Gets or sets the progress checkpoint of the operation.</summary>
    public ApplyRecoveryPhase Phase { get; set; }

    /// <summary>Gets or sets the proposed generation, which can be removed on rollback.</summary>
    public long? CandidateGeneration { get; set; }

    /// <summary>Gets or sets the pending confirmation deadline for the candidate.</summary>
    public PendingConfirmation? Pending { get; set; }

    /// <summary>Gets or sets true when the secret store may have been changed.</summary>
    public bool SecretsTouched { get; set; }

    /// <summary>Gets the previous values of secrets that can change. Null means the ID was absent.</summary>
    public Dictionary<string, string?> PreviousSecrets { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Gets the previously observed attributes of changed interfaces.</summary>
    public Dictionary<string, NetworkInterfaceState> PreviousInterfaces { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Gets the interface inverse commands in the order in which they should be replayed.</summary>
    public List<NetworkCommand> InterfaceInverse { get; init; } = [];

    /// <summary>Gets the ordered tunnel before-images for changes the operation started.</summary>
    public List<TunnelRecoveryRecord> Tunnels { get; init; } = [];

    /// <summary>Gets or sets the file backups prepared by the persistence backend, before its writes.</summary>
    public PersistenceSnapshot? Persistence { get; set; }

    /// <summary>Gets or sets the saved live managed BIRD files, or null if BIRD was untouched.</summary>
    public Dictionary<string, byte[]>? PreviousBird { get; set; }

    /// <summary>Gets or sets true if the operation had effects, for terminal receipts.</summary>
    public bool Changed { get; set; }
}

/// <summary>Describes a tracked tunnel before a live apply or removal.</summary>
internal sealed class TunnelRecoveryRecord
{
    /// <summary>Gets the planned tunnel, used for its name and kind if it was newly created.</summary>
    public required TunnelDesired Target { get; init; }

    /// <summary>Gets the known reproducible prior settings, or null if the link did not exist.</summary>
    public TunnelDesired? Previous { get; init; }
}

/// <summary>Provides AOT-safe serialization for the private operation recovery document.</summary>
[JsonSerializable(typeof(ApplyRecoveryRecord))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class ApplyRecoveryJsonContext : JsonSerializerContext
{
}

/// <summary>Atomically writes and synchronizes private operation records.</summary>
internal static class DurableApplyFile
{
    /// <summary>Loads an atomic private document, allowing it to be replaced while reading.</summary>
    /// <typeparam name="T">The source-generated document type.</typeparam>
    /// <param name="path">The private file path.</param>
    /// <param name="type">The JSON metadata.</param>
    /// <returns>The loaded document, or null if absent.</returns>
    /// <exception cref="IOException">The document cannot be read.</exception>
    /// <exception cref="JsonException">The document is malformed.</exception>
    public static T? Read<T>(string path, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return JsonSerializer.Deserialize(stream, type) ?? throw new InvalidDataException("The recovery file is empty.");
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Flushes a private document and atomically replaces its directory entry.</summary>
    /// <typeparam name="T">The source-generated document type.</typeparam>
    /// <param name="path">The destination path.</param>
    /// <param name="value">The document.</param>
    /// <param name="type">The JSON metadata.</param>
    /// <exception cref="IOException">A write, rename or synchronization failed.</exception>
    public static void Write<T>(string path, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        var directory = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(directory))
        {
            if (OperatingSystem.IsLinux())
            {
                Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            else
            {
                Directory.CreateDirectory(directory);
            }

            SyncDirectory(Path.GetDirectoryName(directory)!);
        }

        var temporary = path + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (OperatingSystem.IsLinux())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temporary, options))
            {
                JsonSerializer.Serialize(stream, value, type);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
            SyncDirectory(directory);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Synchronizes a Linux directory following an atomic rename or removal.</summary>
    /// <param name="path">The directory whose metadata changed.</param>
    /// <exception cref="IOException">The directory could not be synchronized by Linux.</exception>
    public static void SyncDirectory(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        const int CloseOnExec = 0x80000;
        var directoryFlag = RuntimeInformation.ProcessArchitecture is Architecture.Arm or Architecture.Arm64
            ? 0x4000
            : 0x10000;
        var descriptor = Open(path, directoryFlag | CloseOnExec);
        if (descriptor < 0)
        {
            throw new IOException("Unable to open the operation journal directory.");
        }

        try
        {
            if (Sync(descriptor) != 0)
            {
                throw new IOException("Unable to synchronize the operation journal directory.");
            }
        }
        finally
        {
            _ = Close(descriptor);
        }
    }

    /// <summary>Opens a Linux directory for synchronization.</summary>
    /// <param name="path">The trusted directory path.</param>
    /// <param name="flags">Linux directory and descriptor flags.</param>
    /// <returns>A file descriptor, or a negative value on failure.</returns>
    [DllImport("libc", EntryPoint = "open", CharSet = CharSet.Ansi)]
    private static extern int Open(string path, int flags);

    /// <summary>Synchronizes an open directory descriptor.</summary>
    /// <param name="descriptor">The directory descriptor.</param>
    /// <returns>Zero when the operation succeeds.</returns>
    [DllImport("libc", EntryPoint = "fsync")]
    private static extern int Sync(int descriptor);

    /// <summary>Releases a Linux descriptor.</summary>
    /// <param name="descriptor">The directory descriptor.</param>
    /// <returns>Zero when the operation succeeds.</returns>
    [DllImport("libc", EntryPoint = "close")]
    private static extern int Close(int descriptor);
}
