namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Read access to secret values that a push manifest needs. Kept narrow so
    /// <see cref="ApplyManifestBuilder"/> can be unit-tested without touching the file system.
    /// </summary>
    public interface ISecureValueSource
    {
        /// <summary>
        /// Returns the secret value for <paramref name="nodeName"/>/<paramref name="secretId"/> when
        /// one is stored locally. Values are never read from the project directory.
        /// </summary>
        bool TryGet(string nodeName, string secretId, out string value);
    }

    /// <summary>
    /// Local-only secret store used for WireGuard private keys and preshared keys. Values live under
    /// the per-user application data directory (never inside the project, which is plain text and
    /// usually version controlled) and are written with owner-only permissions.
    /// </summary>
    public interface ISecretVault : ISecureValueSource
    {
        string RootPath { get; }

        IReadOnlyList<string> ListIds(string nodeName);

        void SetValue(string nodeName, string secretId, string value);

        bool Remove(string nodeName, string secretId);

        void RemoveNode(string nodeName);

        /// <summary>
        /// Full path of the stored value, for diagnostics only. The UI never shows this to end users.
        /// </summary>
        string GetPath(string nodeName, string secretId);
    }
}
