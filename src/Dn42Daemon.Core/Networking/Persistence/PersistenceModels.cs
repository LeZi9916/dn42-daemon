namespace Dn42Daemon.Core.Networking.Persistence
{
    public sealed class PersistenceApplyContext
    {
        public static PersistenceApplyContext Default { get; } = new();

        /// <summary>
        /// When true no file is written and no validation command is executed.
        /// </summary>
        public bool DryRun { get; init; }

        public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(15);
    }

    public sealed class PersistenceFileBackup
    {
        public required string Path { get; init; }

        /// <summary>
        /// Previous file content, or <see langword="null"/> when the file did not exist.
        /// </summary>
        public string? PreviousContent { get; init; }

        public UnixFileMode? PreviousMode { get; init; }
    }

    public sealed class PersistenceSnapshot
    {
        public string Backend { get; init; } = string.Empty;

        public List<PersistenceFileBackup> Files { get; init; } = [];
    }

    public sealed class PersistenceApplyResult
    {
        public required string Backend { get; init; }

        public bool Changed { get; init; }

        /// <summary>
        /// True when the persistence files were written but a boot-time fallback is required,
        /// for example because <c>/etc/network/interfaces</c> does not source
        /// <c>interfaces.d</c>.
        /// </summary>
        public bool FallbackRequired { get; init; }

        public bool InterfacesDirectorySourced { get; init; }

        public List<string> Warnings { get; init; } = [];

        public List<string> WrittenFiles { get; init; } = [];

        public List<string> RemovedFiles { get; init; } = [];

        public PersistenceSnapshot Snapshot { get; init; } = new();
    }

    public sealed class PersistenceRollbackResult
    {
        public List<string> RestoredFiles { get; init; } = [];

        public List<string> DeletedFiles { get; init; } = [];

        public List<string> Failures { get; init; } = [];

        public bool Succeeded => Failures.Count == 0;
    }
}
