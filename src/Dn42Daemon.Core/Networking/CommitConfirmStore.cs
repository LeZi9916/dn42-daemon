using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Core.Networking
{
    public sealed class CommitConfirmDocument
    {
        public int SchemaVersion { get; init; } = 1;

        public string? OperationId { get; init; }

        public DateTimeOffset ArmedAt { get; init; }

        public DateTimeOffset Deadline { get; init; }

        public string Summary { get; init; } = string.Empty;

        public NetworkSnapshot? Snapshot { get; init; }
    }

    public sealed class PendingCommit
    {
        public required string OperationId { get; init; }

        public required DateTimeOffset ArmedAt { get; init; }

        public required DateTimeOffset Deadline { get; init; }

        public string Summary { get; init; } = string.Empty;

        public required NetworkSnapshot Snapshot { get; init; }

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

    public interface ICommitConfirmStore
    {
        CommitConfirmDocument? Load();

        void Save(CommitConfirmDocument document);

        void Clear();
    }

    /// <summary>
    /// In-memory store; the pending operation is lost when the process exits.
    /// </summary>
    public sealed class InMemoryCommitConfirmStore : ICommitConfirmStore
    {
        private CommitConfirmDocument? _document;

        public CommitConfirmDocument? Load()
        {
            return _document;
        }

        public void Save(CommitConfirmDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);
            _document = document;
        }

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
        private readonly string _path;

        public FileCommitConfirmStore(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            _path = Path.GetFullPath(path);
        }

        public string FilePath => _path;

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

        public void Clear()
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
            }
        }
    }
}
