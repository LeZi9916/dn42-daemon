using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Core.State
{
    /// <summary>
    /// Represents the Audit chain status.
    /// </summary>
    public sealed class AuditChainStatus
    {
        /// <summary>
        /// Gets or initializes the valid.
        /// </summary>
        public bool Valid { get; init; }

        /// <summary>
        /// Gets or initializes the count.
        /// </summary>
        public int Count { get; init; }

        /// <summary>
        /// Gets or initializes the error.
        /// </summary>
        public string? Error { get; init; }
    }

    /// <summary>
    /// Represents the Audit chain head.
    /// </summary>
    public sealed class AuditChainHead
    {
        /// <summary>
        /// Gets or initializes the entry.
        /// </summary>
        public required AuditEntry Entry { get; init; }

        /// <summary>
        /// Gets or initializes the count.
        /// </summary>
        public int Count { get; init; }

        /// <summary>
        /// Gets or initializes the month.
        /// </summary>
        public required string Month { get; init; }
    }

    /// <summary>
    /// Represents the Audit log.
    /// </summary>
    public sealed class AuditLog
    {
        /// <summary>
        /// Defines the genesis hash constant.
        /// </summary>
        private const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";
        /// <summary>
        /// Stores the  root.
        /// </summary>
        private readonly string _root;
        /// <summary>
        /// Stores the  lock path.
        /// </summary>
        private readonly string _lockPath;

        /// <summary>
        /// Initializes a new instance of the AuditLog class.
        /// </summary>
        /// <param name="stateRoot">The state root.</param>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public AuditLog(string stateRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(stateRoot);
            _root = Path.Combine(Path.GetFullPath(stateRoot), "audit");
            _lockPath = Path.Combine(_root, ".lock");
        }

        /// <summary>
        /// Appends the audit log.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Reads the audit log.
        /// </summary>
        /// <param name="month">The month.</param>
        /// <param name="limit">The limit.</param>
        /// <returns>The resulting collection.</returns>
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

        /// <summary>
        /// Gets the head.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="InvalidDataException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Verifies the chain.
        /// </summary>
        /// <returns>The result of the operation.</returns>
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

        /// <summary>
        /// Gets the last hash.
        /// </summary>
        /// <returns>The resulting string.</returns>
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

        /// <summary>
        /// Gets the audit files.
        /// </summary>
        /// <returns>The resulting collection.</returns>
        private IEnumerable<string> GetAuditFiles()
        {
            return Directory.Exists(_root)
                ? Directory.EnumerateFiles(_root, "audit-*.jsonl")
                : [];
        }

        /// <summary>
        /// Performs the acquire lock operation.
        /// </summary>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="IOException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Computes the hash.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <returns>The resulting string.</returns>
        private static string ComputeHash(AuditEntry entry)
        {
            var unsigned = Copy(entry, entry.PreviousHash, string.Empty, entry.Timestamp);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(unsigned, GetTypeInfo<AuditEntry>());
            return ContentHash.Sha256Hex(bytes);
        }

        /// <summary>
        /// Copies the audit log.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <param name="previousHash">The previous hash.</param>
        /// <param name="hash">The hash.</param>
        /// <param name="timestamp">The timestamp.</param>
        /// <returns>The result of the operation.</returns>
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
