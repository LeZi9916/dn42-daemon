using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.State
{
    public sealed class AuditChainStatus
    {
        public bool Valid { get; init; }

        public int Count { get; init; }

        public string? Error { get; init; }
    }

    public sealed class AuditChainHead
    {
        public required AuditEntry Entry { get; init; }

        public int Count { get; init; }

        public required string Month { get; init; }
    }

    public sealed class AuditLog
    {
        private const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";
        private readonly string _root;
        private readonly string _lockPath;

        public AuditLog(string stateRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(stateRoot);
            _root = Path.Combine(Path.GetFullPath(stateRoot), "audit");
            _lockPath = Path.Combine(_root, ".lock");
        }

        public void Append(AuditEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Directory.CreateDirectory(_root);
            using var lockFile = AcquireLock();
            var now = entry.Timestamp == default ? DateTimeOffset.UtcNow : entry.Timestamp;
            var previousHash = GetLastHash();
            var withChain = Copy(entry, previousHash, string.Empty, now);
            var hash = ComputeHash(withChain);
            var final = Copy(withChain, previousHash, hash, now);
            var month = now.UtcDateTime.ToString("yyyyMM", CultureInfo.InvariantCulture);
            var path = Path.Combine(_root, $"audit-{month}.jsonl");
            var line = JsonSerializer.Serialize(final, GetTypeInfo<AuditEntry>());

            using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine(line);
            writer.Flush();
            stream.Flush(flushToDisk: true);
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

        public AuditChainHead? GetHead()
        {
            var files = GetAuditFiles().OrderBy(static path => path, StringComparer.Ordinal).ToList();
            if (files.Count == 0)
            {
                return null;
            }

            var status = VerifyChain();
            if (!status.Valid)
            {
                throw new InvalidDataException("Audit hash chain is invalid: " + (status.Error ?? "unknown"));
            }

            var path = files[^1];
            var last = File.ReadLines(path).LastOrDefault(static line => !string.IsNullOrWhiteSpace(line));
            if (last is null)
            {
                return null;
            }

            var entry = JsonSerializer.Deserialize(last, GetTypeInfo<AuditEntry>())
                        ?? throw new InvalidDataException("Audit chain head is invalid.");
            var month = entry.Timestamp.UtcDateTime.ToString("yyyyMM", CultureInfo.InvariantCulture);
            return new AuditChainHead
            {
                Entry = entry,
                Count = status.Count,
                Month = month
            };
        }

        public AuditChainStatus VerifyChain()
        {
            var expected = GenesisHash;
            var count = 0;
            foreach (var path in GetAuditFiles().OrderBy(static path => path, StringComparer.Ordinal))
            {
                foreach (var line in File.ReadLines(path))
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    AuditEntry? entry;
                    try
                    {
                        entry = JsonSerializer.Deserialize(line, GetTypeInfo<AuditEntry>());
                    }
                    catch (JsonException)
                    {
                        return new AuditChainStatus { Valid = false, Count = count, Error = $"invalid_json:{Path.GetFileName(path)}" };
                    }

                    if (entry is null)
                    {
                        return new AuditChainStatus { Valid = false, Count = count, Error = $"empty_entry:{Path.GetFileName(path)}" };
                    }

                    if (string.IsNullOrEmpty(entry.Hash) || string.IsNullOrEmpty(entry.PreviousHash))
                    {
                        return new AuditChainStatus { Valid = false, Count = count, Error = $"missing_hash:{entry.RequestId}" };
                    }

                    if (!string.Equals(entry.PreviousHash, expected, StringComparison.Ordinal))
                    {
                        return new AuditChainStatus { Valid = false, Count = count, Error = $"previous_hash_mismatch:{entry.RequestId}" };
                    }

                    var actual = ComputeHash(entry);
                    if (!string.Equals(actual, entry.Hash, StringComparison.Ordinal))
                    {
                        return new AuditChainStatus { Valid = false, Count = count, Error = $"hash_mismatch:{entry.RequestId}" };
                    }

                    expected = entry.Hash;
                    count++;
                }
            }

            return new AuditChainStatus { Valid = true, Count = count };
        }

        private string GetLastHash()
        {
            foreach (var path in GetAuditFiles().OrderByDescending(static path => path, StringComparer.Ordinal))
            {
                var last = File.ReadLines(path).LastOrDefault(static line => !string.IsNullOrWhiteSpace(line));
                if (last is null)
                {
                    continue;
                }

                try
                {
                    var entry = JsonSerializer.Deserialize(last, GetTypeInfo<AuditEntry>());
                    if (!string.IsNullOrEmpty(entry?.Hash))
                    {
                        return entry.Hash;
                    }
                }
                catch (JsonException)
                {
                }
            }

            return GenesisHash;
        }

        private IEnumerable<string> GetAuditFiles()
        {
            return Directory.Exists(_root)
                ? Directory.EnumerateFiles(_root, "audit-*.jsonl")
                : [];
        }

        private FileStream AcquireLock()
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                try
                {
                    return new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException) when (attempt < 99)
                {
                    Thread.Sleep(10);
                }
            }

            throw new IOException("Unable to acquire the audit log lock.");
        }

        private static string ComputeHash(AuditEntry entry)
        {
            var unsigned = Copy(entry, entry.PreviousHash, string.Empty, entry.Timestamp);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(unsigned, GetTypeInfo<AuditEntry>());
            return ContentHash.Sha256Hex(bytes);
        }

        private static AuditEntry Copy(
            AuditEntry entry,
            string previousHash,
            string hash,
            DateTimeOffset timestamp)
        {
            return new AuditEntry
            {
                Timestamp = timestamp,
                Actor = entry.Actor,
                AuthMethod = entry.AuthMethod,
                RequestId = entry.RequestId,
                OperationId = entry.OperationId,
                NodeName = entry.NodeName,
                Action = entry.Action,
                BaseGeneration = entry.BaseGeneration,
                TargetGeneration = entry.TargetGeneration,
                ChangedFiles = entry.ChangedFiles,
                ChangedResources = entry.ChangedResources,
                Result = entry.Result,
                DurationMilliseconds = entry.DurationMilliseconds,
                ErrorCode = entry.ErrorCode,
                PreviousHash = previousHash,
                Hash = hash
            };
        }

        private static JsonTypeInfo<T> GetTypeInfo<T>()
        {
            return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
                   ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
        }
    }
}
