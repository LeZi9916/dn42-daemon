using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.State
{
    /// <summary>
    /// Represents the History store.
    /// </summary>
    public sealed class HistoryStore
    {
        /// <summary>
        /// Stores the  path.
        /// </summary>
        private readonly string _path;

        /// <summary>
        /// Initializes a new instance of the HistoryStore class.
        /// </summary>
        /// <param name="root">The root.</param>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public HistoryStore(string root)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(root);
            _path = Path.Combine(Path.GetFullPath(root), "history.jsonl");
        }

        /// <summary>
        /// Appends the history store.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public void Append(HistoryEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var typeInfo = GetTypeInfo<HistoryEntry>();
            var line = JsonSerializer.Serialize(entry, typeInfo);
            using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine(line);
            writer.Flush();
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        /// <summary>
        /// Reads the history store.
        /// </summary>
        /// <param name="limit">The limit.</param>
        /// <returns>The resulting collection.</returns>
        public IReadOnlyList<HistoryEntry> Read(int limit)
        {
            if (limit < 1 || !File.Exists(_path))
            {
                return [];
            }

            var entries = new List<HistoryEntry>();
            foreach (var line in File.ReadLines(_path))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var entry = JsonSerializer.Deserialize(line, GetTypeInfo<HistoryEntry>());
                    if (entry is not null)
                    {
                        entries.Add(entry);
                    }
                }
                catch (JsonException)
                {
                }
            }

            return entries.TakeLast(limit).Reverse().ToList();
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
    }
}
