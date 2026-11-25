using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Represents the Commit confirm document.
    /// </summary>
    public sealed class CommitConfirmDocument
    {
        /// <summary>
        /// Gets or initializes the schema version.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the operation id.
        /// </summary>
        public string? OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the armed at.
        /// </summary>
        public DateTimeOffset ArmedAt { get; init; }

        /// <summary>
        /// Gets or initializes the deadline.
        /// </summary>
        public DateTimeOffset Deadline { get; init; }

        /// <summary>
        /// Gets or initializes the summary.
        /// </summary>
        public string Summary { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the snapshot.
        /// </summary>
        public NetworkSnapshot? Snapshot { get; init; }
    }

    /// <summary>
    /// Represents the Pending commit.
    /// </summary>
    public sealed class PendingCommit
    {
        /// <summary>
        /// Gets or initializes the operation id.
        /// </summary>
        public required string OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the armed at.
        /// </summary>
        public required DateTimeOffset ArmedAt { get; init; }

        /// <summary>
        /// Gets or initializes the deadline.
        /// </summary>
        public required DateTimeOffset Deadline { get; init; }

        /// <summary>
        /// Gets or initializes the summary.
        /// </summary>
        public string Summary { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the snapshot.
        /// </summary>
        public required NetworkSnapshot Snapshot { get; init; }

        /// <summary>
        /// Performs the to contract operation.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        public PendingConfirmation ToContract()
        {
            return new PendingConfirmation
            {
                OperationId = OperationId,
                Deadline = Deadline,
                Summary = Summary
            };
        }
    }

    /// <summary>
    /// Defines the contract for icommit confirm store.
    /// </summary>
    public interface ICommitConfirmStore
    {
        /// <summary>
        /// Loads the pending commit.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        CommitConfirmDocument? Load();

        /// <summary>
        /// Saves the pending commit.
        /// </summary>
        /// <param name="document">The document.</param>
        void Save(CommitConfirmDocument document);

        /// <summary>
        /// Clears the pending commit.
        /// </summary>
        void Clear();
    }

    /// <summary>
    /// In-memory store; the pending operation is lost when the process exits.
    /// </summary>
    public sealed class InMemoryCommitConfirmStore : ICommitConfirmStore
    {
        /// <summary>
        /// Stores the  document.
        /// </summary>
        private CommitConfirmDocument? _document;

        /// <summary>
        /// Loads the in memory commit confirm store.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        public CommitConfirmDocument? Load()
        {
            return _document;
        }

        /// <summary>
        /// Saves the in memory commit confirm store.
        /// </summary>
        /// <param name="document">The document.</param>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public void Save(CommitConfirmDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);
            _document = document;
        }

        /// <summary>
        /// Clears the in memory commit confirm store.
        /// </summary>
        public void Clear()
        {
            _document = null;
        }
    }

    /// <summary>
    /// Persists the pending commit-confirm operation so it can be restored after a daemon restart.
    /// </summary>
    public sealed class FileCommitConfirmStore : ICommitConfirmStore
    {
        /// <summary>
        /// Stores the  path.
        /// </summary>
        private readonly string _path;

        /// <summary>
        /// Initializes a new instance of the FileCommitConfirmStore class.
        /// </summary>
        /// <param name="path">The path.</param>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public FileCommitConfirmStore(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            _path = Path.GetFullPath(path);
        }

        /// <summary>
        /// Gets the file path.
        /// </summary>
        public string FilePath => _path;

        /// <summary>
        /// Loads the file commit confirm store.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="NetworkManagementException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public CommitConfirmDocument? Load()
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return null;
                }

                return JsonSerializer.Deserialize(text, NetworkingJsonContext.Default.CommitConfirmDocument);
            }
            catch (JsonException exception)
            {
                throw new NetworkManagementException(
                    $"Unable to read pending commit-confirm state '{_path}'.",
                    exception);
            }
        }

        /// <summary>
        /// Saves the file commit confirm store.
        /// </summary>
        /// <param name="document">The document.</param>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public void Save(CommitConfirmDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);

            var json = JsonSerializer.Serialize(document, NetworkingJsonContext.Default.CommitConfirmDocument);
            var directory = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = _path + ".tmp." + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
            try
            {
                File.WriteAllText(temporary, json, new UTF8Encoding(false));
                if (OperatingSystem.IsLinux())
                {
                    File.SetUnixFileMode(
                        temporary,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite);
                }

                File.Move(temporary, _path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        /// <summary>
        /// Clears the file commit confirm store.
        /// </summary>
        public void Clear()
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }
    }
}
