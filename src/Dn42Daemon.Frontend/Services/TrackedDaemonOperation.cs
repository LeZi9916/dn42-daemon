using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Identifies a verified daemon independently of the active desktop selection.
/// </summary>
/// <param name="ProjectScope">The local profile path derived from the project root.</param>
/// <param name="NodeName">The daemon node name.</param>
/// <param name="SshHost">The locally approved SSH host.</param>
/// <param name="SshPort">The locally approved SSH port.</param>
/// <param name="SshHostKeyFingerprint">The verified SHA-256 SSH host key fingerprint.</param>
/// <param name="SshUser">The SSH login account.</param>
public sealed record DaemonOperationTarget(
    string ProjectScope,
    string NodeName,
    string SshHost,
    int SshPort,
    string SshHostKeyFingerprint,
    string SshUser)
{
    /// <summary>Creates an immutable target identity without credential paths or key material.</summary>
    /// <param name="scope">The desktop's local project profile path.</param>
    /// <param name="profile">The profile for an authenticated SSH connection.</param>
    /// <returns>The operation target matched independently of the active connection.</returns>
    internal static DaemonOperationTarget FromProfile(string scope, ConnectionProfileModel profile)
    {
        return new DaemonOperationTarget(scope, profile.NodeName, profile.SshHost, profile.SshPort,
            profile.SshHostKeyFingerprint, profile.SshUser);
    }
}

/// <summary>Describes why an operation still needs tracking.</summary>
public enum TrackedOperationState
{
    /// <summary>The server has yet to establish the result of the latest action.</summary>
    Unknown,

    /// <summary>The server has accepted the operation and is waiting for confirmation.</summary>
    AwaitingConfirmation,

    /// <summary>The server requires a recovery decision.</summary>
    RecoveryRequired
}

/// <summary>
/// Holds the minimum local metadata required to find an unresolved operation again.
/// </summary>
/// <param name="OperationId">The canonical identifier used in the daemon request.</param>
/// <param name="Target">The original verified project and SSH endpoint.</param>
/// <param name="Action">The latest action sent or observed.</param>
/// <param name="State">The last state observed by this desktop.</param>
/// <param name="ObservedAt">The time of the last local observation.</param>
/// <param name="Revision">Identifies the latest local observation to avoid stale updates.</param>
public sealed record TrackedDaemonOperation(
    string OperationId,
    DaemonOperationTarget Target,
    string Action,
    TrackedOperationState State,
    DateTimeOffset ObservedAt,
    Guid Revision)
{
    /// <summary>Gets an operation label for the recovery picker.</summary>
    [JsonIgnore]
    public string Label => State switch
    {
        TrackedOperationState.AwaitingConfirmation => $"等待确认 · {OperationId}",
        TrackedOperationState.RecoveryRequired => $"需要恢复 · {OperationId}",
        _ => $"结果待核对 · {OperationId}"
    };
}

/// <summary>Provides operations backed by persistent, original-target recovery records.</summary>
public interface ITrackedDaemonOperations
{
    /// <summary>Gets the active target only while its original SSH profile remains verified.</summary>
    DaemonOperationTarget? ActiveOperationTarget { get; }

    /// <summary>Raised when the persistent operation records have changed.</summary>
    event EventHandler? TrackedOperationsChanged;

    /// <summary>Lists unresolved operations for the current verified target.</summary>
    /// <returns>Local recovery records, most recent first.</returns>
    IReadOnlyList<TrackedDaemonOperation> GetTrackedOperations();

    /// <summary>Queries the original connected target of an unresolved operation.</summary>
    /// <param name="operation">The local recovery record identifying the original target.</param>
    /// <param name="cancellationToken">The token that cancels the query.</param>
    /// <returns>The daemon's current operation snapshot.</returns>
    Task<OperationSnapshot> QueryTrackedOperationAsync(
        TrackedDaemonOperation operation, CancellationToken cancellationToken);
}

/// <summary>Stores one atomic, credential-free JSON record per unresolved operation.</summary>
internal sealed class TrackedDaemonOperationStore
{
    /// <summary>Serializes read-modify-write steps from the connection service.</summary>
    private readonly object _gate = new();

    /// <summary>Limits the bytes allocated for a single local receipt.</summary>
    private const int MaxRecordBytes = 16 * 1024;

    /// <summary>Reads the local record matching the operation and verified target.</summary>
    /// <param name="target">The verified target snapshot.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <returns>The record if it can be recovered.</returns>
    internal TrackedDaemonOperation? Find(DaemonOperationTarget target, string operationId)
    {
        if (!IsOperationId(operationId))
        {
            return null;
        }

        lock (_gate)
        {
            var record = ReadFile(GetPath(target, operationId), target.ProjectScope);
            return record?.Target == target && record.OperationId == operationId ? record : null;
        }
    }

    /// <summary>Lists the stored operations associated with a local project.</summary>
    /// <param name="scope">The verified local project profile path.</param>
    /// <returns>Unresolved records across this project's nodes.</returns>
    internal IReadOnlyList<TrackedDaemonOperation> List(string scope)
    {
        lock (_gate)
        {
            var directory = GetDirectory(scope);
            if (!Directory.Exists(directory))
            {
                return [];
            }

            return Directory.EnumerateFiles(directory, "*.json")
                .Select(path => ReadFile(path, scope))
                .OfType<TrackedDaemonOperation>()
                .OrderByDescending(record => record.ObservedAt)
                .ToArray();
        }
    }

    /// <summary>Writes a record before the daemon action can be dispatched.</summary>
    /// <param name="record">The pending local action and target binding.</param>
    /// <exception cref="IOException">The record could not be written.</exception>
    internal void Save(TrackedDaemonOperation record)
    {
        lock (_gate)
        {
            WriteFile(record);
        }
    }

    /// <summary>Records a pending confirmation discovered by a read when no newer record exists.</summary>
    /// <param name="record">The pending confirmation seen from the verified node.</param>
    /// <returns>Whether an observation was saved.</returns>
    internal bool Remember(TrackedDaemonOperation record)
    {
        lock (_gate)
        {
            if (File.Exists(GetPath(record.Target, record.OperationId)))
            {
                return false;
            }

            WriteFile(record);
            return true;
        }
    }

    /// <summary>Applies a result only while the observation that requested it is still current.</summary>
    /// <param name="original">The original persisted observation.</param>
    /// <param name="replacement">The new state, or null to remove a resolved record.</param>
    /// <returns>Whether the observation was updated.</returns>
    internal bool Complete(TrackedDaemonOperation original, TrackedDaemonOperation? replacement)
    {
        lock (_gate)
        {
            var path = GetPath(original.Target, original.OperationId);
            if (ReadFile(path, original.Target.ProjectScope)?.Revision != original.Revision)
            {
                return false;
            }

            if (replacement is null)
            {
                File.Delete(path);
            }
            else
            {
                WriteFile(replacement);
            }

            return true;
        }
    }

    /// <summary>Checks whether an ID may be used in a local record path.</summary>
    /// <param name="value">The ID declared by the daemon or client.</param>
    /// <returns>Whether the ID is canonical and nonempty.</returns>
    internal static bool IsOperationId(string value)
    {
        return Guid.TryParseExact(value, "N", out var parsed) &&
               parsed != Guid.Empty &&
               string.Equals(value, parsed.ToString("N"), StringComparison.Ordinal);
    }

    /// <summary>Reads a small local record and rejects invalid or unrelated data.</summary>
    /// <param name="path">The journal file location.</param>
    /// <param name="scope">The project scope expected inside the record.</param>
    /// <returns>The recovered record, if valid.</returns>
    private static TrackedDaemonOperation? ReadFile(string path, string scope)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > MaxRecordBytes)
            {
                return null;
            }

            var record = JsonSerializer.Deserialize<TrackedDaemonOperation>(stream);
            return record?.Target is not null && record.Target.ProjectScope == scope &&
                   IsOperationId(record.OperationId) && Enum.IsDefined(record.State) &&
                   string.Equals(path, GetPath(record.Target, record.OperationId), StringComparison.Ordinal)
                ? record
                : null;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes and flushes an owner-only temporary file before atomically replacing the record.</summary>
    /// <param name="record">The observation to store.</param>
    /// <exception cref="IOException">The record is invalid or could not be written.</exception>
    private static void WriteFile(TrackedDaemonOperation record)
    {
        if (!IsOperationId(record.OperationId))
        {
            throw new IOException("The operation receipt identifier is invalid.");
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(record);
        if (bytes.Length > MaxRecordBytes)
        {
            throw new IOException("The operation receipt exceeds the storage limit.");
        }

        var directory = GetDirectory(record.Target.ProjectScope);
        var path = GetPath(record.Target, record.OperationId);
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write
        };

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        else
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            using (var stream = new FileStream(temporary, options))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Gets the journal directory beside the local project profile.</summary>
    /// <param name="scope">The local profile path.</param>
    /// <returns>The operation recovery directory.</returns>
    private static string GetDirectory(string scope)
    {
        return Path.Combine(Path.GetDirectoryName(scope)!, "operation-recovery");
    }

    /// <summary>Gets the filename for one ID within its exact SSH target.</summary>
    /// <param name="target">The target bound to the record.</param>
    /// <param name="operationId">The operation identifier.</param>
    /// <returns>The full path of the operation record.</returns>
    private static string GetPath(DaemonOperationTarget target, string operationId)
    {
        var hash = ContentHash.Sha256Hex(JsonSerializer.SerializeToUtf8Bytes(target));
        return Path.Combine(GetDirectory(target.ProjectScope), $"{operationId}.{hash}.json");
    }
}
