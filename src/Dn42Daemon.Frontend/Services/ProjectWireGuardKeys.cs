using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Diagnostics;
using System.Text.Json;

namespace Dn42Daemon.Frontend.Services;

/// <summary>Identifies a WireGuard secret reference on a project node.</summary>
/// <param name="NodeName">The node that will receive the value.</param>
/// <param name="SecretId">The secret identifier expected by the node's tunnel.</param>
internal sealed record WireGuardKeyTarget(string NodeName, string SecretId);

/// <summary>Describes a project key without exposing its secret value.</summary>
/// <param name="Name">The name that identifies the key in the project.</param>
/// <param name="PublicKey">The public key, or null for a preshared key.</param>
/// <param name="PrivateNodeName">The owning node for a private key, or null for a preshared key.</param>
/// <param name="Targets">The node and secret reference assignments.</param>
internal sealed record WireGuardKeyInfo(
    string Name,
    string? PublicKey,
    string? PrivateNodeName,
    IReadOnlyList<WireGuardKeyTarget> Targets);

/// <summary>Stores WireGuard key values and their assignments together in a private project file.</summary>
internal sealed class ProjectWireGuardKeys
{
    /// <summary>The private directory containing the store and temporary files.</summary>
    private readonly string _directory;

    /// <summary>The path to the key document.</summary>
    private readonly string _path;

    /// <summary>Opens the WireGuard key store for one project.</summary>
    /// <param name="projectRoot">The path of the loaded project.</param>
    /// <exception cref="ArgumentNullException">The project directory is null.</exception>
    public ProjectWireGuardKeys(string projectRoot)
    {
        _directory = Path.Combine(projectRoot, ".dn42-secrets");
        _path = Path.Combine(_directory, "wireguard.json");
    }

    /// <summary>Lists the project keys and their current assignments.</summary>
    /// <returns>The available key metadata, ordered by name.</returns>
    /// <exception cref="IOException">The store cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    public IReadOnlyList<WireGuardKeyInfo> List()
    {
        return [.. Read().OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => new WireGuardKeyInfo(
                pair.Key,
                pair.Value.PrivateNodeName is null ? null : WireGuardKeyGenerator.DerivePublicKey(pair.Value.Value),
                pair.Value.PrivateNodeName,
                pair.Value.Targets))];
    }

    /// <summary>Finds the compatible secret references and WireGuard tunnels using them on one node.</summary>
    /// <param name="node">The node whose desired tunnels define the references.</param>
    /// <param name="isPreshared">Whether to select peer preshared key references.</param>
    /// <returns>The compatible secret identifiers and the IDs and names of their tunnels.</returns>
    public static IEnumerable<(string SecretId, (string Id, string Name)[] Tunnels)> GetReferences(
        NodeConfiguration node, bool isPreshared)
    {
        var tunnels = node.Tunnels.Where(static tunnel => tunnel.Kind == TunnelKind.WireGuard && tunnel.WireGuard is not null);
        var privateRefs = tunnels.Select(static tunnel => (SecretId: tunnel.WireGuard!.PrivateKeyRef, Tunnel: (tunnel.Id, tunnel.Name)));
        var presharedRefs = tunnels.SelectMany(static tunnel => tunnel.WireGuard!.Peers
            .Select(peer => (SecretId: peer.PresharedKeyRef, Tunnel: (tunnel.Id, tunnel.Name))));
        var incompatibleRefs = (isPreshared ? privateRefs : presharedRefs)
            .Select(static reference => reference.SecretId).ToHashSet(StringComparer.Ordinal);
        var references = isPreshared ? presharedRefs : privateRefs;
        return references
            .Where(reference => PathRules.IsValidBlockId(reference.SecretId) && !incompatibleRefs.Contains(reference.SecretId))
            .GroupBy(static reference => reference.SecretId!, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(static group => (group.Key, group.Select(static reference => reference.Tunnel).Distinct().ToArray()));
    }

    /// <summary>Reads the project key values assigned to compatible references on the given node.</summary>
    /// <param name="node">The target node and its current tunnel configuration.</param>
    /// <returns>The assigned values keyed by the secret identifier expected by that node.</returns>
    /// <exception cref="IOException">The store cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    public IReadOnlyDictionary<string, string> ReadValues(NodeConfiguration node)
    {
        var privateRefs = GetReferences(node, isPreshared: false)
            .Select(static reference => reference.SecretId).ToHashSet(StringComparer.Ordinal);
        var presharedRefs = GetReferences(node, isPreshared: true)
            .Select(static reference => reference.SecretId).ToHashSet(StringComparer.Ordinal);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (privateRefs.Count == 0 && presharedRefs.Count == 0)
        {
            return values;
        }

        foreach (var key in Read().Values)
        {
            if (key.PrivateNodeName is not null && key.PrivateNodeName != node.Name)
            {
                continue;
            }

            var references = key.PrivateNodeName is null ? presharedRefs : privateRefs;
            foreach (var target in key.Targets)
            {
                if (target.NodeName == node.Name && references.Contains(target.SecretId))
                {
                    values.Add(target.SecretId, key.Value);
                }
            }
        }

        return values;
    }

    /// <summary>Adds a new WireGuard key to the project.</summary>
    /// <param name="name">A unique name for the key.</param>
    /// <param name="value">The base64 key value.</param>
    /// <param name="privateNodeName">The owning node for a private key, or null to store a preshared key.</param>
    /// <param name="initialTarget">An optional reference for a newly generated tunnel key.</param>
    /// <exception cref="ArgumentException">The name, value, or target is invalid.</exception>
    /// <exception cref="InvalidOperationException">The name or initial target is already in use.</exception>
    /// <exception cref="IOException">The store cannot be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    public void Add(string name, string value, string? privateNodeName, WireGuardKeyTarget? initialTarget = null)
    {
        var trimmed = value.Trim();
        if (!PathRules.IsValidBlockId(name))
        {
            throw new ArgumentException("密钥名称需使用最长 64 个字符的小写字母、数字、点、下划线或连字符，并以字母或数字开头。", nameof(name));
        }

        if (!NetworkRules.IsValidWireGuardKey(trimmed))
        {
            throw new ArgumentException("请输入 32 字节 Base64 编码的 WireGuard 密钥。", nameof(value));
        }

        var targets = initialTarget is null ? new List<WireGuardKeyTarget>() : [initialTarget];
        ValidateTargets(targets);
        if (privateNodeName is not null &&
            (!PathRules.IsValidNodeName(privateNodeName) || targets.Any(target => target.NodeName != privateNodeName)))
        {
            throw new ArgumentException("WireGuard 私钥只能分配给所属节点。", nameof(privateNodeName));
        }

        using var writeLock = OpenWriteLock();
        var keys = Read();
        if (keys.ContainsKey(name) ||
            (initialTarget is not null && keys.Values.Any(key => key.Targets.Contains(initialTarget))))
        {
            throw new InvalidOperationException("密钥名称或初始引用已被使用。");
        }

        keys.Add(name, new StoredKey(trimmed, privateNodeName, targets));
        Write(keys);
        Trace.TraceInformation("Added a WireGuard key to the project.");
    }

    /// <summary>Assigns one project key to multiple references in a single update.</summary>
    /// <param name="name">The project key to assign.</param>
    /// <param name="selected">References that should use this key.</param>
    /// <param name="deselected">References that should stop using this key if currently assigned to it.</param>
    /// <exception cref="ArgumentException">A target is invalid or occurs in both sets.</exception>
    /// <exception cref="InvalidOperationException">The project key no longer exists.</exception>
    /// <exception cref="IOException">The store cannot be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    public void ApplyTargets(
        string name,
        IReadOnlyCollection<WireGuardKeyTarget> selected,
        IReadOnlyCollection<WireGuardKeyTarget> deselected)
    {
        ValidateTargets(selected);
        ValidateTargets(deselected);
        var assignments = selected.ToHashSet();
        if (assignments.Overlaps(deselected))
        {
            throw new ArgumentException("同一密钥引用不能同时选中和取消。", nameof(deselected));
        }

        using var writeLock = OpenWriteLock();
        var keys = Read();
        if (!keys.TryGetValue(name, out var selectedKey))
        {
            throw new InvalidOperationException("项目密钥已不存在。");
        }

        if (selectedKey.PrivateNodeName is { } owner && assignments.Any(target => target.NodeName != owner))
        {
            throw new ArgumentException("WireGuard 私钥只能分配给所属节点。", nameof(selected));
        }

        foreach (var key in keys.Values)
        {
            key.Targets.RemoveAll(assignments.Contains);
        }

        var removals = deselected.ToHashSet();
        selectedKey.Targets.RemoveAll(removals.Contains);
        selectedKey.Targets.AddRange(assignments);
        Write(keys);
        Trace.TraceInformation("Updated WireGuard key assignments for {0} project references.", assignments.Count);
    }

    /// <summary>Deletes a key and its assignments from the project.</summary>
    /// <param name="name">The project key to delete.</param>
    /// <exception cref="IOException">The store cannot be read or written.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    public void Remove(string name)
    {
        using var writeLock = OpenWriteLock();
        var keys = Read();
        if (keys.Remove(name))
        {
            Write(keys);
            Trace.TraceInformation("Removed a WireGuard key from the project.");
        }
    }

    /// <summary>Validates the node name and secret ID of each target.</summary>
    /// <param name="targets">The references to validate.</param>
    /// <exception cref="ArgumentException">A target contains an invalid node or secret ID.</exception>
    private static void ValidateTargets(IEnumerable<WireGuardKeyTarget> targets)
    {
        if (targets.Any(static target => !PathRules.IsValidNodeName(target.NodeName) ||
                                         !PathRules.IsValidBlockId(target.SecretId)))
        {
            throw new ArgumentException("目标节点或密钥引用无效。", nameof(targets));
        }
    }

    /// <summary>Reads and validates the current key document.</summary>
    /// <returns>The persisted keys, or an empty collection if the project has no store yet.</returns>
    /// <exception cref="IOException">The store cannot be read or is invalid.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    private Dictionary<string, StoredKey> Read()
    {
        try
        {
            RejectLink(_directory);
            RejectLink(_path);
            // Allow another client to replace the document while this reader holds the old file.
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var keys = JsonSerializer.Deserialize<Dictionary<string, StoredKey>>(stream)
                ?? throw new IOException("项目 WireGuard 密钥库的格式无效。");
            var assignedTargets = new HashSet<WireGuardKeyTarget>();
            foreach (var (name, key) in keys)
            {
                if (!PathRules.IsValidBlockId(name) || key is null ||
                    !NetworkRules.IsValidWireGuardKey(key.Value) || key.Targets is null ||
                    (key.PrivateNodeName is not null && !PathRules.IsValidNodeName(key.PrivateNodeName)))
                {
                    throw new IOException("项目 WireGuard 密钥库的格式无效。");
                }

                foreach (var target in key.Targets)
                {
                    if (target is null || !PathRules.IsValidNodeName(target.NodeName) ||
                        !PathRules.IsValidBlockId(target.SecretId) ||
                        (key.PrivateNodeName is not null && key.PrivateNodeName != target.NodeName) ||
                        !assignedTargets.Add(target))
                    {
                        throw new IOException("项目 WireGuard 密钥库的分配无效。");
                    }
                }
            }

            return keys;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new Dictionary<string, StoredKey>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            throw new IOException("项目 WireGuard 密钥库的格式无效。");
        }
    }

    /// <summary>Opens the exclusive lock shared by writers of this project store.</summary>
    /// <returns>The lock stream, held until the update completes.</returns>
    /// <exception cref="IOException">The directory cannot be created or the store is busy.</exception>
    /// <exception cref="UnauthorizedAccessException">The directory cannot be accessed.</exception>
    private FileStream OpenWriteLock()
    {
        const UnixFileMode OwnerDirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        RejectLink(_directory);
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
        }
        else
        {
            Directory.CreateDirectory(_directory, OwnerDirectoryMode);
            File.SetUnixFileMode(_directory, OwnerDirectoryMode);
        }

        var lockPath = Path.Combine(_directory, "wireguard.lock");
        RejectLink(lockPath);
        return new FileStream(lockPath, PrivateFileOptions(FileMode.OpenOrCreate));
    }

    /// <summary>Atomically replaces the key document after flushing the new file.</summary>
    /// <param name="keys">The complete project key document to persist.</param>
    /// <exception cref="IOException">The new document cannot be persisted.</exception>
    /// <exception cref="UnauthorizedAccessException">The store cannot be accessed.</exception>
    private void Write(Dictionary<string, StoredKey> keys)
    {
        var temporary = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, PrivateFileOptions(FileMode.CreateNew)))
            {
                JsonSerializer.Serialize(stream, keys);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Builds exclusive file options with owner-only permissions on Unix.</summary>
    /// <param name="mode">How the file should be opened.</param>
    /// <returns>The options for opening the file.</returns>
    private static FileStreamOptions PrivateFileOptions(FileMode mode)
    {
        var options = new FileStreamOptions { Mode = mode, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    /// <summary>Rejects links to another location before accessing private store files.</summary>
    /// <param name="path">The path to check.</param>
    /// <exception cref="IOException">The path is a link or its attributes cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The path cannot be accessed.</exception>
    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("项目 WireGuard 密钥库不能使用链接。");
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
        }
    }

    /// <summary>The serialized entry for one key and its assigned references.</summary>
    /// <param name="Value">The WireGuard key value.</param>
    /// <param name="PrivateNodeName">The owning node for a private key, or null for a preshared key.</param>
    /// <param name="Targets">The node references that use the key.</param>
    private sealed record StoredKey(string Value, string? PrivateNodeName, List<WireGuardKeyTarget> Targets);
}
