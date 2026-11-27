using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Validation;
using System.Text;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// File-system secret store: <c>%APPDATA%/Dn42Daemon/secrets/&lt;node&gt;/&lt;secretId&gt;</c>.
/// Values are written atomically with owner-only permissions on Unix; on Windows the file inherits
/// the user profile ACL, which is why the README and docs/security.md treat the vault as
/// protection against accidental disclosure (project files, logs, git) rather than against a
/// local attacker with the same user account.
/// </summary>
public sealed class SecretVault : ISecretVault
{
    /// <summary>
    /// Defines the app Directory Name constant.
    /// </summary>
    private const string AppDirectoryName = "Dn42Daemon";
    /// <summary>
    /// Defines the vault Directory Name constant.
    /// </summary>
    private const string VaultDirectoryName = "secrets";
    /// <summary>
    /// Backing field that stores the gate.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// Retrieves the active project path for scoped secret storage.
    /// </summary>
    private readonly Func<string?>? _projectRoot;

    /// <summary>
    /// Retrieves the locally approved host pin for a project node.
    /// </summary>
    private readonly Func<string, string?>? _hostFingerprint;

    /// <summary>
    /// Initializes a new instance of the SecretVault class.
    /// </summary>
    public SecretVault()
        : this(GetDefaultRoot())
    {
    }

    /// <summary>Overload for tests and for a portable/roaming profile.</summary>
    /// <param name="rootPath">The base local vault directory.</param>
    /// <param name="projectRoot">The optional source of the current project path.</param>
    /// <param name="hostFingerprint">The optional lookup of the node’s local SSH pin.</param>
    /// <exception cref="ArgumentException">The base path is blank or invalid.</exception>
    public SecretVault(string rootPath, Func<string?>? projectRoot = null, Func<string, string?>? hostFingerprint = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        RootPath = Path.GetFullPath(rootPath);
        _projectRoot = projectRoot;
        _hostFingerprint = hostFingerprint;
    }

    /// <summary>
    /// Gets or sets the root Path.
    /// </summary>
    public string RootPath { get; }

    /// <summary>
    /// Attempts to get.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="secretId">The secret Id.</param>
    /// <param name="value">The value to assign.</param>
    /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    public bool TryGet(string nodeName, string secretId, out string value)
    {
        value = string.Empty;
        var path = TryResolve(nodeName, secretId);
        if (path is null || !File.Exists(path))
        {
            return false;
        }

        lock (_gate)
        {
            try
            {
                value = File.ReadAllText(path, Encoding.UTF8).Trim();
                return value.Length > 0;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Performs list Ids.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <returns>The collection of i Read Only List&lt;string&gt;.</returns>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    public IReadOnlyList<string> ListIds(string nodeName)
    {
        if (string.IsNullOrWhiteSpace(nodeName) || !PathRules.IsValidNodeName(nodeName.Trim()))
        {
            return [];
        }

        var directory = GetNodeDirectory(nodeName.Trim());
        if (!Directory.Exists(directory))
        {
            return [];
        }

        try
        {
            return
            [
                .. Directory.EnumerateFiles(directory)
                    .Select(Path.GetFileName)
                    .Where(static name => !string.IsNullOrWhiteSpace(name))
                    .Cast<string>()
                    .Where(PathRules.IsValidBlockId)
                    .OrderBy(static name => name, StringComparer.Ordinal)
            ];
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Sets the value.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="secretId">The secret Id.</param>
    /// <param name="value">The value to assign.</param>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    public void SetValue(string nodeName, string secretId, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var path = Resolve(nodeName, secretId);
        var directory = Path.GetDirectoryName(path)!;

        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            SetDirectoryMode(directory);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, value.Trim(), new UTF8Encoding(false));
            SetFileMode(temporary);
            File.Move(temporary, path, overwrite: true);
        }
    }

    /// <summary>
    /// Removes the the value.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="secretId">The secret Id.</param>
    /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    public bool Remove(string nodeName, string secretId)
    {
        var path = TryResolve(nodeName, secretId);
        if (path is null || !File.Exists(path))
        {
            return false;
        }

        lock (_gate)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Removes the node.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    public void RemoveNode(string nodeName)
    {
        if (string.IsNullOrWhiteSpace(nodeName) || !PathRules.IsValidNodeName(nodeName.Trim()))
        {
            return;
        }

        var directory = GetNodeDirectory(nodeName.Trim());
        if (!Directory.Exists(directory))
        {
            return;
        }

        lock (_gate)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// Gets the path.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="secretId">The secret Id.</param>
    /// <returns>The resulting string.</returns>
    public string GetPath(string nodeName, string secretId)
    {
        return Resolve(nodeName, secretId);
    }

    /// <summary>
    /// SHA-256 of a secret value, matching the daemon's descriptor hash so the client can tell
    /// whether a value must be uploaded.
    /// </summary>
    public static string ComputeFingerprint(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return ContentHash.Sha256Hex(value.Trim());
    }

    /// <summary>
    /// Gets the default Root.
    /// </summary>
    /// <returns>The resulting string.</returns>
    public static string GetDefaultRoot()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDirectoryName,
            VaultDirectoryName);
    }

    /// <summary>
    /// Performs resolve.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="secretId">The secret Id.</param>
    /// <returns>The string.</returns>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    private string Resolve(string nodeName, string secretId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeName);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretId);

        var node = nodeName.Trim();
        var id = secretId.Trim();
        if (!PathRules.IsValidNodeName(node))
        {
            throw new ArgumentException($"Invalid node name '{nodeName}'.", nameof(nodeName));
        }

        if (!PathRules.IsValidBlockId(id))
        {
            throw new ArgumentException($"Invalid secret id '{secretId}'.", nameof(secretId));
        }

        return Path.Combine(GetNodeDirectory(node), id);
    }

    /// <summary>
    /// Determines the directory isolated by local project and approved node host key.
    /// </summary>
    /// <param name="node">The validated node name.</param>
    /// <returns>The directory for the node's secret values.</returns>
    private string GetNodeDirectory(string node)
    {
        if (_projectRoot is null)
        {
            return Path.Combine(RootPath, node);
        }

        var root = _projectRoot();
        var projectScope = root is null ? "unassigned" : ConnectionProfileStore.GetProjectScope(root);
        var fingerprint = _hostFingerprint?.Invoke(node);
        var nodeScope = string.IsNullOrWhiteSpace(fingerprint) ? "unenrolled" : ContentHash.Sha256Hex(fingerprint);
        return Path.Combine(RootPath, "projects", projectScope, nodeScope, node);
    }

    /// <summary>
    /// Attempts to resolve.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="secretId">The secret Id.</param>
    /// <returns>The resulting string, or `null` when unavailable.</returns>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    private string? TryResolve(string nodeName, string secretId)
    {
        try
        {
            return Resolve(nodeName, secretId);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Sets the file Mode.
    /// </summary>
    /// <param name="path">The path to the resource.</param>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    private static void SetFileMode(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// Sets the directory Mode.
    /// </summary>
    /// <param name="path">The path to the resource.</param>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    private static void SetDirectoryMode(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
