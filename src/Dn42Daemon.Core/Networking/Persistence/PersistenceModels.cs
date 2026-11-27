namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Represents the Persistence apply context.
/// </summary>
public sealed class PersistenceApplyContext
{
    /// <summary>
    /// Gets the default.
    /// </summary>
    public static PersistenceApplyContext Default { get; } = new();

    /// <summary>
    /// When true no file is written and no validation command is executed.
    /// </summary>
    public bool DryRun { get; init; }

    /// <summary>Gets the callback that persists file backups before the backend replaces or deletes them.</summary>
    public Action<PersistenceSnapshot>? BeforeCommit { get; init; }

    /// <summary>
    /// Gets or initializes the command timeout.
    /// </summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(15);
}

/// <summary>
/// Represents the Persistence file backup.
/// </summary>
public sealed class PersistenceFileBackup
{
    /// <summary>
    /// Gets or initializes the path.
    /// </summary>
    public required string Path { get; init; }

    /// <summary>
    /// Previous file content, or <see langword="null"/> when the file did not exist.
    /// </summary>
    public string? PreviousContent { get; init; }

    /// <summary>
    /// Gets or initializes the previous mode.
    /// </summary>
    public UnixFileMode? PreviousMode { get; init; }
}

/// <summary>
/// Represents the Persistence snapshot.
/// </summary>
public sealed class PersistenceSnapshot
{
    /// <summary>
    /// Gets or initializes the backend.
    /// </summary>
    public string Backend { get; init; } = string.Empty;

    /// <summary>
    /// Gets or initializes the files.
    /// </summary>
    public List<PersistenceFileBackup> Files { get; init; } = [];
}

/// <summary>
/// Represents the Persistence apply result.
/// </summary>
public sealed class PersistenceApplyResult
{
    /// <summary>
    /// Gets or initializes the backend.
    /// </summary>
    public required string Backend { get; init; }

    /// <summary>
    /// Gets or initializes the changed.
    /// </summary>
    public bool Changed { get; init; }

    /// <summary>
    /// True when the persistence files were written but a boot-time fallback is required,
    /// for example because <c>/etc/network/interfaces</c> does not source
    /// <c>interfaces.d</c>.
    /// </summary>
    public bool FallbackRequired { get; init; }

    /// <summary>
    /// Gets or initializes the interfaces directory sourced.
    /// </summary>
    public bool InterfacesDirectorySourced { get; init; }

    /// <summary>
    /// True when the generated configuration is loaded by the system at boot. This is the
    /// generic equivalent of <see cref="InterfacesDirectorySourced"/> for the native backends.
    /// </summary>
    public bool BootActivationConfigured { get; init; }

    /// <summary>
    /// Gets or initializes the warnings.
    /// </summary>
    public List<string> Warnings { get; init; } = [];

    /// <summary>
    /// Gets or initializes the written files.
    /// </summary>
    public List<string> WrittenFiles { get; init; } = [];

    /// <summary>
    /// Gets or initializes the removed files.
    /// </summary>
    public List<string> RemovedFiles { get; init; } = [];

    /// <summary>
    /// Gets or initializes the snapshot.
    /// </summary>
    public PersistenceSnapshot Snapshot { get; init; } = new();
}

/// <summary>
/// Represents the Persistence rollback result.
/// </summary>
public sealed class PersistenceRollbackResult
{
    /// <summary>
    /// Gets or initializes the restored files.
    /// </summary>
    public List<string> RestoredFiles { get; init; } = [];

    /// <summary>
    /// Gets or initializes the deleted files.
    /// </summary>
    public List<string> DeletedFiles { get; init; } = [];

    /// <summary>
    /// Gets or initializes the failures.
    /// </summary>
    public List<string> Failures { get; init; } = [];

    /// <summary>
    /// Gets the succeeded.
    /// </summary>
    public bool Succeeded => Failures.Count == 0;
}
