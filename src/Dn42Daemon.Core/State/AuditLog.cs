using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.State
{
    public sealed class AuditLog
    {
        private readonly string _root;

        public AuditLog(string stateRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(stateRoot);
            _root = Path.Combine(Path.GetFullPath(stateRoot), "audit");
        }

        public void Append(AuditEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Directory.CreateDirectory(_root);
            var month = entry.Timestamp.UtcDateTime.ToString("yyyyMM", CultureInfo.InvariantCulture);
            var path = Path.Combine(_root, $"audit-{month}.jsonl");
            var typeInfo = GetTypeInfo<AuditEntry>();
            var line = JsonSerializer.Serialize(entry, typeInfo);

            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine(line);
            writer.Flush();
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }

        public IReadOnlyList<AuditEntry> Read(DateTimeOffset month, int limit)
        {
            if (limit < 1)
            {
                return [];
            }

            var path = Path.Combine(_root, $"audit-{month.UtcDateTime.ToString("yyyyMM", CultureInfo.InvariantCulture)}.jsonl");
            if (!File.Exists(path))
            {
                return [];
            }

            var entries = new List<AuditEntry>();
            foreach (var line in File.ReadLines(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var entry = JsonSerializer.Deserialize(line, GetTypeInfo<AuditEntry>());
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

        private static JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }
    }
}
