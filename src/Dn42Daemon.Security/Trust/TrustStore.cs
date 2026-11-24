using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Internal;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Security.Trust
{
    /// <summary>
    /// File-backed trust store. Entries live in "trust.json" under the configured trusted root; SSH
    /// public keys are kept in the "ssh" child directory and are referenced by their SHA256
    /// fingerprint. Private keys are never stored.
    /// </summary>
    public sealed class TrustStore : ITrustStore, IDisposable
    {
        private const int SchemaVersion = 1;
        private const long MaxDocumentBytes = 16 * 1024 * 1024;
        private const int MaxSshPublicKeyCharacters = 16_384;

        private readonly string _rootDirectory;
        private readonly string _trustFilePath;
        private readonly string _sshKeyDirectory;
        private readonly SemaphoreSlim _mutex = new(1, 1);
        private readonly object _sync = new();

        private TrustEntry[] _entries = [];
        private Dictionary<string, string> _sshKeys = new(StringComparer.Ordinal);
        private string _version;
        private long _revision;

        public TrustStore(string trustedRoot)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(trustedRoot);

            _rootDirectory = Path.GetFullPath(trustedRoot);
            _trustFilePath = Path.Combine(_rootDirectory, "trust.json");
            _sshKeyDirectory = Path.Combine(_rootDirectory, "ssh");
            _version = ComputeVersion([]);
        }

        public void Dispose()
        {
            _mutex.Dispose();
        }

        public string Version
        {
            get
            {
                lock (_sync)
                {
                    return _version;
                }
            }
        }

        public long Revision
        {
            get
            {
                lock (_sync)
                {
                    return _revision;
                }
            }
        }

        public IReadOnlyList<TrustEntry> Entries
        {
            get
            {
                lock (_sync)
                {
                    return Array.AsReadOnly((TrustEntry[])_entries.Clone());
                }
            }
        }

        /// <summary>
        /// Creates a store and loads its trust.json if present.
        /// </summary>
        public static async Task<TrustStore> OpenAsync(string trustedRoot, CancellationToken cancellationToken)
        {
            var store = new TrustStore(trustedRoot);
            await store.LoadAsync(cancellationToken).ConfigureAwait(false);
            return store;
        }

        public bool TryFind(
            string identity,
            AuthenticationMethod method,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TrustEntry? entry)
        {
            entry = null;
            if (string.IsNullOrWhiteSpace(identity))
            {
                return false;
            }

            lock (_sync)
            {
                foreach (var candidate in _entries)
                {
                    if (candidate.Method == method &&
                        string.Equals(candidate.Identity, identity, StringComparison.Ordinal))
                    {
                        entry = candidate;
                        return true;
                    }
                }
            }

            return false;
        }

        public bool TryGetSshPublicKey(
            string identity,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? publicKey)
        {
            publicKey = null;
            if (string.IsNullOrWhiteSpace(identity))
            {
                return false;
            }

            lock (_sync)
            {
                return _sshKeys.TryGetValue(identity, out publicKey);
            }
        }

        public async Task LoadAsync(CancellationToken cancellationToken)
        {
            await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var document = await ReadDocumentAsync(cancellationToken).ConfigureAwait(false);
                if (document.Entries is null)
                {
                    throw new TrustStoreException(
                        TrustFailureReason.InvalidDocument,
                        "trust.json does not contain an entries list.");
                }

                var entries = new List<TrustEntry>(document.Entries.Count);
                var keys = new Dictionary<string, string>(StringComparer.Ordinal);
                var seen = new HashSet<string>(StringComparer.Ordinal);

                foreach (var rawEntry in document.Entries)
                {
                    string? sshFingerprint = null;
                    string? sshPublicKey = null;

                    if (rawEntry.Method == AuthenticationMethod.Ssh)
                    {
                        sshPublicKey = TryReadSshPublicKey(rawEntry.Identity);
                        if (sshPublicKey is not null &&
                            !FingerprintText.TryComputeSshFingerprint(sshPublicKey, out sshFingerprint))
                        {
                            throw new TrustStoreException(
                                TrustFailureReason.InvalidDocument,
                                "An SSH public key in the trust store is malformed.");
                        }

                        if (sshFingerprint is not null &&
                            !string.IsNullOrWhiteSpace(rawEntry.Fingerprint) &&
                            !FingerprintText.FingerprintsEqual(sshFingerprint, rawEntry.Fingerprint))
                        {
                            throw new TrustStoreException(
                                TrustFailureReason.FingerprintMismatch,
                                "An SSH public key does not match its stored fingerprint.");
                        }
                    }

                    var normalized = NormalizeEntry(rawEntry, sshFingerprint);
                    if (!seen.Add(GetIdentityKey(normalized)))
                    {
                        throw new TrustStoreException(
                            TrustFailureReason.InvalidDocument,
                            "The trust document contains duplicate identity/method entries.");
                    }

                    entries.Add(normalized);
                    if (sshPublicKey is not null)
                    {
                        keys[normalized.Identity] = sshPublicKey;
                    }
                }

                Commit(entries.ToArray(), keys);
            }
            finally
            {
                _mutex.Release();
            }
        }

        public async Task<TrustChangeResult> AddAsync(
            TrustEntry entry,
            string? sshPublicKey,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(entry);

            string? normalizedKey = null;
            string? computedFingerprint = null;

            if (entry.Method == AuthenticationMethod.Ssh)
            {
                if (string.IsNullOrWhiteSpace(sshPublicKey))
                {
                    return TrustChangeResult.Failed(TrustFailureReason.KeyMissing);
                }

                normalizedKey = NormalizeSshPublicKey(sshPublicKey);
                if (normalizedKey is null ||
                    !FingerprintText.TryComputeSshFingerprint(normalizedKey, out computedFingerprint))
                {
                    return TrustChangeResult.Failed(TrustFailureReason.InvalidEntry);
                }

                if (!string.IsNullOrWhiteSpace(entry.Fingerprint) &&
                    !FingerprintText.FingerprintsEqual(computedFingerprint, entry.Fingerprint))
                {
                    return TrustChangeResult.Failed(TrustFailureReason.FingerprintMismatch);
                }
            }

            TrustEntry normalized;
            try
            {
                normalized = NormalizeEntry(entry, computedFingerprint);
            }
            catch (TrustStoreException exception)
            {
                return TrustChangeResult.Failed(exception.Reason);
            }

            await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                TrustEntry[] current;
                Dictionary<string, string> currentKeys;
                lock (_sync)
                {
                    current = _entries;
                    currentKeys = _sshKeys;
                }

                if (current.Any(candidate => string.Equals(
                    GetIdentityKey(candidate),
                    GetIdentityKey(normalized),
                    StringComparison.Ordinal)))
                {
                    return TrustChangeResult.Failed(TrustFailureReason.DuplicateEntry);
                }

                var nextEntries = new TrustEntry[current.Length + 1];
                Array.Copy(current, nextEntries, current.Length);
                nextEntries[^1] = normalized;

                var nextKeys = new Dictionary<string, string>(currentKeys, StringComparer.Ordinal);
                string? keyPath = null;

                if (normalized.Method == AuthenticationMethod.Ssh)
                {
                    keyPath = GetSshKeyPath(normalized.Identity);
                    try
                    {
                        SecureFile.CreateOwnerOnlyDirectory(_sshKeyDirectory);
                        SecureFile.WriteAllText(keyPath, normalizedKey + "\n");
                    }
                    catch (IOException)
                    {
                        return TrustChangeResult.Failed(TrustFailureReason.IoError);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        return TrustChangeResult.Failed(TrustFailureReason.IoError);
                    }

                    nextKeys[normalized.Identity] = normalizedKey!;
                }

                try
                {
                    await WriteDocumentAsync(nextEntries, cancellationToken).ConfigureAwait(false);
                }
                catch (TrustStoreException)
                {
                    TryDeleteFile(keyPath);
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }
                catch (IOException)
                {
                    TryDeleteFile(keyPath);
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }
                catch (UnauthorizedAccessException)
                {
                    TryDeleteFile(keyPath);
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }
                catch (OperationCanceledException)
                {
                    TryDeleteFile(keyPath);
                    throw;
                }

                return TrustChangeResult.Changed(Commit(nextEntries, nextKeys));
            }
            finally
            {
                _mutex.Release();
            }
        }

        public async Task<TrustChangeResult> RemoveAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(identity))
            {
                return TrustChangeResult.Failed(TrustFailureReason.InvalidEntry);
            }

            await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                TrustEntry[] current;
                lock (_sync)
                {
                    current = _entries;
                }

                var index = Array.FindIndex(
                    current,
                    candidate => candidate.Method == method &&
                        string.Equals(candidate.Identity, identity, StringComparison.Ordinal));

                if (index < 0)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.EntryNotFound);
                }

                var nextEntries = new TrustEntry[current.Length - 1];
                Array.Copy(current, 0, nextEntries, 0, index);
                Array.Copy(current, index + 1, nextEntries, index, current.Length - index - 1);

                var nextKeys = new Dictionary<string, string>(_sshKeys, StringComparer.Ordinal);
                if (method == AuthenticationMethod.Ssh)
                {
                    nextKeys.Remove(identity);
                }

                try
                {
                    await WriteDocumentAsync(nextEntries, cancellationToken).ConfigureAwait(false);
                }
                catch (TrustStoreException)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }
                catch (IOException)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }
                catch (UnauthorizedAccessException)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }

                if (method == AuthenticationMethod.Ssh)
                {
                    TryDeleteFile(GetSshKeyPath(identity));
                }

                return TrustChangeResult.Changed(Commit(nextEntries, nextKeys));
            }
            finally
            {
                _mutex.Release();
            }
        }

        public async Task<TrustChangeResult> SetRoleAsync(
            string identity,
            AuthenticationMethod method,
            TrustRole role,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(identity) ||
                role is not (TrustRole.Admin or TrustRole.ReadOnly))
            {
                return TrustChangeResult.Failed(TrustFailureReason.InvalidEntry);
            }

            await _mutex.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                TrustEntry[] current;
                lock (_sync)
                {
                    current = _entries;
                }

                var index = Array.FindIndex(
                    current,
                    candidate => candidate.Method == method &&
                        string.Equals(candidate.Identity, identity, StringComparison.Ordinal));

                if (index < 0)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.EntryNotFound);
                }

                var nextEntries = (TrustEntry[])current.Clone();
                var existing = current[index];
                nextEntries[index] = new TrustEntry
                {
                    Name = existing.Name,
                    Method = existing.Method,
                    Identity = existing.Identity,
                    Role = role,
                    Fingerprint = existing.Fingerprint,
                    AddedAt = existing.AddedAt
                };

                try
                {
                    await WriteDocumentAsync(nextEntries, cancellationToken).ConfigureAwait(false);
                }
                catch (TrustStoreException)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }
                catch (IOException)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }
                catch (UnauthorizedAccessException)
                {
                    return TrustChangeResult.Failed(TrustFailureReason.IoError);
                }

                Dictionary<string, string> currentKeys;
                lock (_sync)
                {
                    currentKeys = _sshKeys;
                }

                return TrustChangeResult.Changed(Commit(nextEntries, currentKeys));
            }
            finally
            {
                _mutex.Release();
            }
        }

        private async Task<TrustStoreDocument> ReadDocumentAsync(CancellationToken cancellationToken)
        {
            if (!File.Exists(_trustFilePath))
            {
                return new TrustStoreDocument();
            }

            try
            {
                var info = new FileInfo(_trustFilePath);
                if (info.Length > MaxDocumentBytes)
                {
                    throw new TrustStoreException(
                        TrustFailureReason.InvalidDocument,
                        "trust.json is larger than the supported limit.");
                }

                await using var stream = new FileStream(
                    _trustFilePath,
                    new FileStreamOptions
                    {
                        Mode = FileMode.Open,
                        Access = FileAccess.Read,
                        Share = FileShare.Read,
                        Options = FileOptions.Asynchronous | FileOptions.SequentialScan
                    });

                var document = await JsonSerializer
                    .DeserializeAsync(stream, Dn42JsonContext.Default.TrustStoreDocument, cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new TrustStoreException(
                        TrustFailureReason.InvalidDocument,
                        "trust.json is empty.");

                if (document.SchemaVersion != SchemaVersion)
                {
                    throw new TrustStoreException(
                        TrustFailureReason.InvalidDocument,
                        "trust.json uses an unsupported schema version.");
                }

                return document;
            }
            catch (JsonException exception)
            {
                throw new TrustStoreException(
                    TrustFailureReason.InvalidDocument,
                    "trust.json is not a valid trust document.",
                    exception);
            }
            catch (IOException exception)
            {
                throw new TrustStoreException(
                    TrustFailureReason.IoError,
                    "trust.json could not be read.",
                    exception);
            }
            catch (UnauthorizedAccessException exception)
            {
                throw new TrustStoreException(
                    TrustFailureReason.IoError,
                    "trust.json could not be read.",
                    exception);
            }
        }

        private async Task WriteDocumentAsync(TrustEntry[] entries, CancellationToken cancellationToken)
        {
            var sorted = entries
                .OrderBy(static entry => entry.Identity, StringComparer.Ordinal)
                .ThenBy(static entry => entry.Method)
                .ToArray();

            var document = new TrustStoreDocument
            {
                SchemaVersion = SchemaVersion,
                Entries = sorted.ToList()
            };

            byte[] json;
            try
            {
                json = JsonSerializer.SerializeToUtf8Bytes(document, Dn42JsonContext.Default.TrustStoreDocument);
            }
            catch (NotSupportedException exception)
            {
                throw new TrustStoreException(
                    TrustFailureReason.InvalidDocument,
                    "The trust document could not be serialized.",
                    exception);
            }

            SecureFile.CreateOwnerOnlyDirectory(_rootDirectory);

            var temporaryPath = _trustFilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                await File.WriteAllBytesAsync(temporaryPath, json, cancellationToken).ConfigureAwait(false);
                SecureFile.EnsureOwnerReadWrite(temporaryPath);
                File.Move(temporaryPath, _trustFilePath, overwrite: true);
                SecureFile.EnsureOwnerReadWrite(_trustFilePath);
            }
            finally
            {
                TryDeleteFile(temporaryPath);
            }
        }

        private string Commit(TrustEntry[] entries, Dictionary<string, string> keys)
        {
            var version = ComputeVersion(entries);
            lock (_sync)
            {
                _entries = entries;
                _sshKeys = keys;
                _version = version;
                _revision++;
            }

            return version;
        }

        private string? TryReadSshPublicKey(string identity)
        {
            if (string.IsNullOrWhiteSpace(identity))
            {
                return null;
            }

            var path = GetSshKeyPath(identity);
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var info = new FileInfo(path);
                if (info.Length > MaxSshPublicKeyCharacters)
                {
                    return null;
                }

                var key = File.ReadAllText(path).Trim();
                return NormalizeSshPublicKey(key);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        private static TrustEntry NormalizeEntry(TrustEntry entry, string? sshFingerprint)
        {
            if (string.IsNullOrWhiteSpace(entry.Name) ||
                entry.Name.Length > 256 ||
                ContainsLineBreak(entry.Name))
            {
                throw new TrustStoreException(TrustFailureReason.InvalidEntry, "Trust entry name is invalid.");
            }

            if (string.IsNullOrWhiteSpace(entry.Identity) ||
                entry.Identity.Length > 256 ||
                ContainsLineBreak(entry.Identity))
            {
                throw new TrustStoreException(TrustFailureReason.InvalidEntry, "Trust entry identity is invalid.");
            }

            if (entry.Method is not (AuthenticationMethod.OpenPgp or AuthenticationMethod.Ssh))
            {
                throw new TrustStoreException(
                    TrustFailureReason.InvalidEntry,
                    "Trust entry authentication method is invalid.");
            }

            if (entry.Role is not (TrustRole.Admin or TrustRole.ReadOnly))
            {
                throw new TrustStoreException(TrustFailureReason.InvalidEntry, "Trust entry role is invalid.");
            }

            string fingerprint;
            if (entry.Method == AuthenticationMethod.OpenPgp)
            {
                if (!FingerprintText.TryNormalizeOpenPgpFingerprint(entry.Fingerprint, out fingerprint))
                {
                    throw new TrustStoreException(
                        TrustFailureReason.InvalidEntry,
                        "Trust entry fingerprint is not a valid OpenPGP fingerprint.");
                }
            }
            else if (sshFingerprint is not null)
            {
                fingerprint = sshFingerprint;
            }
            else if (!FingerprintText.TryNormalizeSshFingerprint(entry.Fingerprint, out fingerprint))
            {
                throw new TrustStoreException(
                    TrustFailureReason.InvalidEntry,
                    "Trust entry fingerprint is not a valid SSH fingerprint.");
            }

            return new TrustEntry
            {
                Name = entry.Name.Trim(),
                Method = entry.Method,
                Identity = entry.Identity,
                Role = entry.Role,
                Fingerprint = fingerprint,
                AddedAt = entry.AddedAt == default ? DateTimeOffset.UtcNow : entry.AddedAt
            };
        }

        private static string? NormalizeSshPublicKey(string publicKey)
        {
            var normalized = publicKey.Trim();
            if (normalized.Length == 0 ||
                normalized.Length > MaxSshPublicKeyCharacters ||
                normalized.Contains('\r', StringComparison.Ordinal) ||
                normalized.Contains('\n', StringComparison.Ordinal))
            {
                return null;
            }

            return normalized;
        }

        private string GetSshKeyPath(string identity)
        {
            return Path.Combine(_sshKeyDirectory, GetIdentityHash(identity) + ".pub");
        }

        private static string GetIdentityHash(string identity)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string GetIdentityKey(TrustEntry entry)
        {
            return entry.Identity + "\u001f" + entry.Method;
        }

        private static bool ContainsLineBreak(string value)
        {
            return value.Contains('\r', StringComparison.Ordinal) ||
                value.Contains('\n', StringComparison.Ordinal);
        }

        private static string ComputeVersion(IReadOnlyList<TrustEntry> entries)
        {
            var builder = new StringBuilder();
            foreach (var entry in entries
                .OrderBy(static candidate => candidate.Identity, StringComparer.Ordinal)
                .ThenBy(static candidate => candidate.Method))
            {
                builder
                    .Append(entry.Identity)
                    .Append('\u001f')
                    .Append(entry.Method)
                    .Append('\u001f')
                    .Append(entry.Name)
                    .Append('\u001f')
                    .Append(entry.Role)
                    .Append('\u001f')
                    .Append(entry.Fingerprint)
                    .Append('\u001e');
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))
                .ToLowerInvariant();
        }

        private static void TryDeleteFile(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
