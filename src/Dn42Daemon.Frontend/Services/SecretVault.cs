using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Validation;
using System.Text;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// File-system secret store: <c>%APPDATA%/Dn42Daemon/secrets/&lt;node&gt;/&lt;secretId&gt;</c>.
    /// Values are written atomically with owner-only permissions on Unix; on Windows the file inherits
    /// the user profile ACL, which is why the README and docs/security.md treat the vault as
    /// protection against accidental disclosure (project files, logs, git) rather than against a
    /// local attacker with the same user account.
    /// </summary>
    public sealed class SecretVault : ISecretVault
    {
        private const string AppDirectoryName = "Dn42Daemon";
        private const string VaultDirectoryName = "secrets";
        private readonly object _gate = new();

        public SecretVault()
            : this(GetDefaultRoot())
        {
        }

        /// <summary>Overload for tests and for a portable/roaming profile.</summary>
        public SecretVault(string rootPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
            RootPath = Path.GetFullPath(rootPath);
        }

        public string RootPath { get; }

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

        public IReadOnlyList<string> ListIds(string nodeName)
        {
            if (string.IsNullOrWhiteSpace(nodeName) || !PathRules.IsValidNodeName(nodeName.Trim()))
            {
                return [];
            }

            var directory = Path.Combine(RootPath, nodeName.Trim());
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

        public void RemoveNode(string nodeName)
        {
            if (string.IsNullOrWhiteSpace(nodeName) || !PathRules.IsValidNodeName(nodeName.Trim()))
            {
                return;
            }

            var directory = Path.Combine(RootPath, nodeName.Trim());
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

        public static string GetDefaultRoot()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppDirectoryName,
                VaultDirectoryName);
        }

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

            return Path.Combine(RootPath, node, id);
        }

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
}
