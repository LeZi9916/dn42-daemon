using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Pgp;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Identifies which input supplied a resolved connection field. The enum is ordered from the
    /// strongest source (node configuration) to the weakest (built-in defaults).
    /// </summary>
    public enum ConnectionFieldSource
    {
        BuiltIn = 0,
        Settings = 1,
        LegacyProfile = 2,
        NodeConfiguration = 3
    }

    public enum ConnectionIssueSeverity
    {
        Warning,
        Error
    }

    /// <summary>
    /// Names of the <see cref="ConnectionProfileModel"/> fields used as provenance keys.
    /// </summary>
    public static class ConnectionProfileFields
    {
        public const string NodeName = nameof(ConnectionProfileModel.NodeName);
        public const string BaseUrl = nameof(ConnectionProfileModel.BaseUrl);
        public const string UseSshTunnel = nameof(ConnectionProfileModel.UseSshTunnel);
        public const string SshHost = nameof(ConnectionProfileModel.SshHost);
        public const string SshUser = nameof(ConnectionProfileModel.SshUser);
        public const string SshPort = nameof(ConnectionProfileModel.SshPort);
        public const string RemotePort = nameof(ConnectionProfileModel.RemotePort);
        public const string SshPrincipal = nameof(ConnectionProfileModel.SshPrincipal);
        public const string SshPrivateKeyPath = nameof(ConnectionProfileModel.SshPrivateKeyPath);
        public const string AuthenticationMethod = nameof(ConnectionProfileModel.AuthenticationMethod);
        public const string PinnedPgpFingerprint = nameof(ConnectionProfileModel.PinnedPgpFingerprint);
        public const string PinnedPgpPublicKeyArmored = nameof(ConnectionProfileModel.PinnedPgpPublicKeyArmored);
        public const string AdminSecretKeyPath = nameof(ConnectionProfileModel.AdminSecretKeyPath);
    }

    /// <summary>
    /// One problem found while resolving a node connection. Errors block connecting; warnings are
    /// informational.
    /// </summary>
    public sealed class ConnectionResolutionIssue
    {
        public ConnectionResolutionIssue(string field, ConnectionIssueSeverity severity, string message)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(field);
            ArgumentException.ThrowIfNullOrWhiteSpace(message);
            Field = field;
            Severity = severity;
            Message = message.Trim();
        }

        public string Field { get; }

        public ConnectionIssueSeverity Severity { get; }

        public string Message { get; }

        public bool IsError => Severity == ConnectionIssueSeverity.Error;

        public override string ToString()
        {
            return (IsError ? "错误：" : "提示：") + Message;
        }
    }

    /// <summary>
    /// Result of merging node connection settings, an optional legacy connection profile and the
    /// global application settings into one usable <see cref="ConnectionProfileModel"/>.
    /// </summary>
    public sealed class NodeConnectionResolution
    {
        private readonly Dictionary<string, ConnectionFieldSource> _fieldSources;

        public NodeConnectionResolution(
            ConnectionProfileModel profile,
            IReadOnlyDictionary<string, ConnectionFieldSource> fieldSources,
            IReadOnlyList<ConnectionResolutionIssue> issues)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(fieldSources);
            ArgumentNullException.ThrowIfNull(issues);

            Profile = profile;
            _fieldSources = new Dictionary<string, ConnectionFieldSource>(StringComparer.Ordinal);
            foreach (var pair in fieldSources)
            {
                _fieldSources[pair.Key] = pair.Value;
            }

            Issues = [.. issues];
        }

        /// <summary>
        /// Fully resolved profile. It never contains passphrases or private key contents.
        /// </summary>
        public ConnectionProfileModel Profile { get; }

        /// <summary>
        /// Provenance keyed by <see cref="ConnectionProfileFields"/>. Every profile field is present.
        /// </summary>
        public IReadOnlyDictionary<string, ConnectionFieldSource> FieldSources => _fieldSources;

        public IReadOnlyList<ConnectionResolutionIssue> Issues { get; }

        public IReadOnlyList<ConnectionResolutionIssue> Errors =>
        [
            .. Issues.Where(static issue => issue.IsError)
        ];

        public bool HasErrors => Issues.Any(static issue => issue.IsError);

        /// <summary>
        /// True when no error blocks a connect attempt. This does not prove the daemon is reachable.
        /// </summary>
        public bool CanConnect => !HasErrors;

        public ConnectionFieldSource SourceOf(string field)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(field);
            return _fieldSources.TryGetValue(field, out var source) ? source : ConnectionFieldSource.BuiltIn;
        }

        public bool IsInheritedFromSettings(string field)
        {
            return SourceOf(field) == ConnectionFieldSource.Settings;
        }

        public string DescribeSources()
        {
            return string.Join(
                " · ",
                _fieldSources
                    .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
                    .Select(static pair => pair.Key + "=" + pair.Value));
        }
    }

    /// <summary>
    /// Merges the node connection settings stored in <c>node.json</c> with an optional legacy
    /// <c>connections.json</c> profile and the global <see cref="AppSettings"/>.
    ///
    /// Merge order per field: non-empty node connection field, then the legacy profile, then the
    /// matching global default, then a built-in default. Client private key paths are therefore
    /// allowed to be inherited from Settings, but daemon trust material (PGP fingerprint and public
    /// key) and the node name are never read from globals: the fingerprint must be configured per
    /// node and is required before connecting.
    /// </summary>
    public static class NodeConnectionResolver
    {
        public static NodeConnectionResolution Resolve(
            NodeConfiguration node,
            ConnectionProfileModel? legacyProfile,
            AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(node);
            ArgumentNullException.ThrowIfNull(settings);

            var issues = new List<ConnectionResolutionIssue>();
            var sources = new Dictionary<string, ConnectionFieldSource>(StringComparer.Ordinal);
            var connection = node.Connection;

            // NodeName is authoritative per node. It is never taken from the legacy profile or settings.
            var nodeName = (node.Name ?? string.Empty).Trim();
            sources[ConnectionProfileFields.NodeName] = ConnectionFieldSource.NodeConfiguration;
            if (nodeName.Length == 0)
            {
                AddError(issues, ConnectionProfileFields.NodeName, "节点配置缺少名称，无法建立连接。");
            }

            var useSshTunnel = ResolveSwitch(
                connection is not null ? connection.UseSshTunnel : null,
                legacyProfile?.UseSshTunnel,
                false,
                ConnectionProfileFields.UseSshTunnel,
                sources);

            var authenticationMethod = ResolveAuthenticationMethod(
                connection?.AuthenticationMethod,
                legacyProfile?.AuthenticationMethod,
                settings.DefaultAuthenticationMethod,
                issues,
                sources);

            var baseUrl = ResolveBaseUrl(connection?.BaseUrl, legacyProfile?.BaseUrl, useSshTunnel, issues, sources);
            var sshHost = ResolveText(
                connection?.SshHost,
                legacyProfile?.SshHost,
                fallback: null,
                builtIn: string.Empty,
                field: ConnectionProfileFields.SshHost,
                sources: sources);
            var sshUser = ResolveText(
                connection?.SshUser,
                legacyProfile?.SshUser,
                fallback: null,
                builtIn: string.Empty,
                field: ConnectionProfileFields.SshUser,
                sources: sources);
            var sshPort = ResolvePort(
                connection?.SshPort,
                legacyProfile?.SshPort,
                ConnectionProfileModel.DefaultSshPort,
                "SSH 端口",
                ConnectionProfileFields.SshPort,
                issues,
                sources);
            var remotePort = ResolvePort(
                connection?.RemotePort,
                legacyProfile?.RemotePort,
                ConnectionProfileModel.DefaultRemotePort,
                "远程 daemon 端口",
                ConnectionProfileFields.RemotePort,
                issues,
                sources);

            var sshPrincipal = ResolveText(
                connection?.ClientSshPrincipal,
                legacyProfile?.SshPrincipal,
                settings.DefaultSshPrincipal,
                string.Empty,
                ConnectionProfileFields.SshPrincipal,
                sources);

            // Client key paths may be inherited from global defaults when the node does not set them.
            var adminSecretKeyPath = ExpandPath(ResolveText(
                connection?.ClientPgpSecretKeyPath,
                legacyProfile?.AdminSecretKeyPath,
                settings.DefaultPgpSecretKeyPath,
                string.Empty,
                ConnectionProfileFields.AdminSecretKeyPath,
                sources));
            var sshPrivateKeyPath = ExpandPath(ResolveText(
                connection?.ClientSshPrivateKeyPath,
                legacyProfile?.SshPrivateKeyPath,
                settings.DefaultSshPrivateKeyPath,
                string.Empty,
                ConnectionProfileFields.SshPrivateKeyPath,
                sources));

            // Daemon trust material is per node. There is deliberately no Settings fallback.
            var fingerprint = ResolveFingerprint(
                connection?.PinnedPgpFingerprint,
                legacyProfile?.PinnedPgpFingerprint,
                issues,
                sources);
            var pinnedPublicKey = !string.IsNullOrWhiteSpace(connection?.PinnedPgpPublicKeyArmored)
                ? connection!.PinnedPgpPublicKeyArmored.Trim()
                : !string.IsNullOrWhiteSpace(legacyProfile?.PinnedPgpPublicKeyArmored)
                    ? legacyProfile!.PinnedPgpPublicKeyArmored.Trim()
                    : string.Empty;
            sources[ConnectionProfileFields.PinnedPgpPublicKeyArmored] =
                !string.IsNullOrWhiteSpace(connection?.PinnedPgpPublicKeyArmored)
                    ? ConnectionFieldSource.NodeConfiguration
                    : !string.IsNullOrWhiteSpace(legacyProfile?.PinnedPgpPublicKeyArmored)
                        ? ConnectionFieldSource.LegacyProfile
                        : ConnectionFieldSource.BuiltIn;

            if (fingerprint.Length == 0)
            {
                AddError(
                    issues,
                    ConnectionProfileFields.PinnedPgpFingerprint,
                    "节点未配置固定 PGP 指纹。请在 node.json 的 connection.pinnedPgpFingerprint 中填写节点指纹；不会使用全局默认值。");
            }

            if (pinnedPublicKey.Length > 0)
            {
                ValidatePinnedPublicKey(pinnedPublicKey, fingerprint, issues);
            }

            ValidateSshTunnel(useSshTunnel, sshHost, sshUser, issues);
            ValidateIdentityPaths(
                authenticationMethod,
                adminSecretKeyPath,
                sshPrincipal,
                sshPrivateKeyPath,
                issues);

            var profile = new ConnectionProfileModel
            {
                NodeName = nodeName,
                BaseUrl = baseUrl,
                UseSshTunnel = useSshTunnel,
                SshHost = sshHost,
                SshUser = sshUser,
                SshPort = sshPort,
                RemotePort = remotePort,
                SshPrincipal = sshPrincipal,
                SshPrivateKeyPath = sshPrivateKeyPath,
                AuthenticationMethod = authenticationMethod,
                PinnedPgpFingerprint = fingerprint,
                PinnedPgpPublicKeyArmored = pinnedPublicKey,
                AdminSecretKeyPath = adminSecretKeyPath
            };

            return new NodeConnectionResolution(profile, sources, issues);
        }

        public static NodeConnectionResolution Resolve(NodeConfiguration node, AppSettings settings)
        {
            return Resolve(node, null, settings);
        }

        /// <summary>
        /// Imports a legacy per-node profile into node connection settings. Used by the node editor
        /// when migrating <c>connections.json</c> entries into <c>node.json</c>. The daemon PGP
        /// fingerprint/public key stay node scoped and are copied as-is.
        /// </summary>
        public static NodeConnectionSettings ImportLegacyProfile(ConnectionProfileModel legacy)
        {
            ArgumentNullException.ThrowIfNull(legacy);

            return new NodeConnectionSettings
            {
                BaseUrl = legacy.BaseUrl?.Trim() ?? string.Empty,
                UseSshTunnel = legacy.UseSshTunnel,
                SshHost = legacy.SshHost?.Trim() ?? string.Empty,
                SshUser = legacy.SshUser?.Trim() ?? string.Empty,
                SshPort = legacy.SshPort,
                RemotePort = legacy.RemotePort,
                AuthenticationMethod = legacy.AuthenticationMethod,
                PinnedPgpFingerprint = TryNormalizeFingerprint(legacy.PinnedPgpFingerprint, out var fingerprint)
                    ? fingerprint
                    : legacy.PinnedPgpFingerprint?.Trim() ?? string.Empty,
                PinnedPgpPublicKeyArmored = legacy.PinnedPgpPublicKeyArmored?.Trim() ?? string.Empty,
                ClientPgpSecretKeyPath = legacy.AdminSecretKeyPath?.Trim() ?? string.Empty,
                ClientSshPrincipal = legacy.SshPrincipal?.Trim() ?? string.Empty,
                ClientSshPrivateKeyPath = legacy.SshPrivateKeyPath?.Trim() ?? string.Empty
            };
        }

        public static bool TryImportLegacyProfile(
            ConnectionProfileModel? legacy,
            out NodeConnectionSettings? nodeConnectionSettings)
        {
            if (legacy is null)
            {
                nodeConnectionSettings = null;
                return false;
            }

            nodeConnectionSettings = ImportLegacyProfile(legacy);
            return true;
        }

        /// <summary>
        /// Expands a leading <c>~</c> and environment variables in <c>%VAR%</c>, <c>$VAR</c> and
        /// <c>${VAR}</c> form. Blank input stays blank; relative paths are returned unchanged.
        /// </summary>
        public static string ExpandPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            var expanded = path.Trim();
            if (expanded == "~" ||
                expanded.StartsWith("~/", StringComparison.Ordinal) ||
                expanded.StartsWith("~\\", StringComparison.Ordinal))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!string.IsNullOrWhiteSpace(home))
                {
                    expanded = expanded.Length == 1
                        ? home
                        : Path.Combine(home, expanded[2..]);
                }
            }

            expanded = ExpandEnvironmentVariables(expanded);
            expanded = expanded
                .Replace('\\', Path.DirectorySeparatorChar)
                .Replace('/', Path.DirectorySeparatorChar);
            return expanded.Trim();
        }

        /// <summary>
        /// Normalizes an OpenPGP fingerprint by removing whitespace, colons and an optional 0x
        /// prefix before delegating the hexadecimal validation to <see cref="FingerprintText"/>.
        /// </summary>
        public static bool TryNormalizeFingerprint(string? value, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var builder = new StringBuilder(value.Length);
            foreach (var character in value)
            {
                if (char.IsWhiteSpace(character) || character == ':')
                {
                    continue;
                }

                builder.Append(character);
            }

            return FingerprintText.TryNormalizeOpenPgpFingerprint(builder.ToString(), out normalized);
        }

        public static string NormalizeFingerprintOrEmpty(string? value)
        {
            return TryNormalizeFingerprint(value, out var normalized)
                ? normalized
                : value?.Trim() ?? string.Empty;
        }

        private static bool ResolveSwitch(
            bool? nodeValue,
            bool? legacyValue,
            bool builtIn,
            string field,
            Dictionary<string, ConnectionFieldSource> sources)
        {
            if (nodeValue.HasValue)
            {
                sources[field] = ConnectionFieldSource.NodeConfiguration;
                return nodeValue.Value;
            }

            if (legacyValue.HasValue)
            {
                sources[field] = ConnectionFieldSource.LegacyProfile;
                return legacyValue.Value;
            }

            sources[field] = ConnectionFieldSource.BuiltIn;
            return builtIn;
        }

        private static AuthenticationMethod ResolveAuthenticationMethod(
            AuthenticationMethod? nodeValue,
            AuthenticationMethod? legacyValue,
            AuthenticationMethod settingsValue,
            List<ConnectionResolutionIssue> issues,
            Dictionary<string, ConnectionFieldSource> sources)
        {
            var candidates = new (AuthenticationMethod? Value, ConnectionFieldSource Source)[]
            {
                (nodeValue, ConnectionFieldSource.NodeConfiguration),
                (legacyValue, ConnectionFieldSource.LegacyProfile)
            };

            foreach (var (value, source) in candidates)
            {
                if (!value.HasValue)
                {
                    continue;
                }

                if (Enum.IsDefined(value.Value))
                {
                    sources[ConnectionProfileFields.AuthenticationMethod] = source;
                    return value.Value;
                }

                AddError(
                    issues,
                    ConnectionProfileFields.AuthenticationMethod,
                    "认证方式无效（" + value.Value.ToString() + "），已忽略该来源。");
            }

            if (Enum.IsDefined(settingsValue))
            {
                sources[ConnectionProfileFields.AuthenticationMethod] = ConnectionFieldSource.Settings;
                return settingsValue;
            }

            AddError(issues, ConnectionProfileFields.AuthenticationMethod, "全局默认认证方式无效，已回退到 PGP。");
            sources[ConnectionProfileFields.AuthenticationMethod] = ConnectionFieldSource.BuiltIn;
            return AuthenticationMethod.OpenPgp;
        }

        private static string ResolveBaseUrl(
            string? nodeValue,
            string? legacyValue,
            bool useSshTunnel,
            List<ConnectionResolutionIssue> issues,
            Dictionary<string, ConnectionFieldSource> sources)
        {
            var candidates = new (string? Value, ConnectionFieldSource Source)[]
            {
                (nodeValue, ConnectionFieldSource.NodeConfiguration),
                (legacyValue, ConnectionFieldSource.LegacyProfile)
            };

            foreach (var (value, source) in candidates)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                var candidate = value.Trim();

                // The daemon address is unused while an SSH tunnel is active, so a stale value must
                // not block an otherwise valid connection.
                if (useSshTunnel || IsValidHttpUrl(candidate))
                {
                    sources[ConnectionProfileFields.BaseUrl] = source;
                    return candidate;
                }

                AddError(
                    issues,
                    ConnectionProfileFields.BaseUrl,
                    "节点地址无效：" + candidate + "。请输入类似 http://127.0.0.1:8787/ 的 http/https 绝对地址。");
            }

            sources[ConnectionProfileFields.BaseUrl] = ConnectionFieldSource.BuiltIn;
            return ConnectionProfileModel.DefaultBaseUrl;
        }

        private static string ResolveText(
            string? nodeValue,
            string? legacyValue,
            string? fallback,
            string builtIn,
            string field,
            Dictionary<string, ConnectionFieldSource> sources)
        {
            if (!string.IsNullOrWhiteSpace(nodeValue))
            {
                sources[field] = ConnectionFieldSource.NodeConfiguration;
                return nodeValue.Trim();
            }

            if (!string.IsNullOrWhiteSpace(legacyValue))
            {
                sources[field] = ConnectionFieldSource.LegacyProfile;
                return legacyValue.Trim();
            }

            if (!string.IsNullOrWhiteSpace(fallback))
            {
                sources[field] = ConnectionFieldSource.Settings;
                return fallback.Trim();
            }

            sources[field] = ConnectionFieldSource.BuiltIn;
            return builtIn;
        }

        private static int ResolvePort(
            int? nodeValue,
            int? legacyValue,
            int builtIn,
            string label,
            string field,
            List<ConnectionResolutionIssue> issues,
            Dictionary<string, ConnectionFieldSource> sources)
        {
            var candidates = new (int? Value, ConnectionFieldSource Source)[]
            {
                (nodeValue, ConnectionFieldSource.NodeConfiguration),
                (legacyValue, ConnectionFieldSource.LegacyProfile)
            };

            foreach (var (value, source) in candidates)
            {
                if (!value.HasValue || value.Value == 0)
                {
                    continue;
                }

                if (value.Value is > 0 and <= 65535)
                {
                    sources[field] = source;
                    return value.Value;
                }

                AddError(
                    issues,
                    field,
                    label + "必须在 1-65535 之间（当前值 " +
                    value.Value.ToString(CultureInfo.InvariantCulture) + "）。");
            }

            sources[field] = ConnectionFieldSource.BuiltIn;
            return builtIn;
        }

        private static string ResolveFingerprint(
            string? nodeValue,
            string? legacyValue,
            List<ConnectionResolutionIssue> issues,
            Dictionary<string, ConnectionFieldSource> sources)
        {
            if (!string.IsNullOrWhiteSpace(nodeValue))
            {
                sources[ConnectionProfileFields.PinnedPgpFingerprint] = ConnectionFieldSource.NodeConfiguration;
                return NormalizeFingerprintIssue(nodeValue, issues);
            }

            if (!string.IsNullOrWhiteSpace(legacyValue))
            {
                sources[ConnectionProfileFields.PinnedPgpFingerprint] = ConnectionFieldSource.LegacyProfile;
                return NormalizeFingerprintIssue(legacyValue, issues);
            }

            sources[ConnectionProfileFields.PinnedPgpFingerprint] = ConnectionFieldSource.BuiltIn;
            return string.Empty;
        }

        private static string NormalizeFingerprintIssue(
            string value,
            List<ConnectionResolutionIssue> issues)
        {
            if (TryNormalizeFingerprint(value, out var normalized))
            {
                return normalized;
            }

            AddError(
                issues,
                ConnectionProfileFields.PinnedPgpFingerprint,
                "固定 PGP 指纹必须是 40 或 64 位十六进制字符：" + value.Trim() + "。");
            return value.Trim();
        }

        private static void ValidatePinnedPublicKey(
            string armoredPublicKey,
            string fingerprint,
            List<ConnectionResolutionIssue> issues)
        {
            PgpPublicKeyMaterial key;
            try
            {
                key = PgpPublicKeyMaterial.Import(armoredPublicKey);
            }
            catch (Exception exception)
            {
                AddError(
                    issues,
                    ConnectionProfileFields.PinnedPgpPublicKeyArmored,
                    "节点 PGP 公钥无法解析：" + exception.Message);
                return;
            }

            if (fingerprint.Length > 0 &&
                TryNormalizeFingerprint(fingerprint, out var normalizedFingerprint) &&
                TryNormalizeFingerprint(key.Fingerprint, out var keyFingerprint) &&
                !string.Equals(normalizedFingerprint, keyFingerprint, StringComparison.Ordinal))
            {
                AddError(
                    issues,
                    ConnectionProfileFields.PinnedPgpFingerprint,
                    "节点 PGP 公钥指纹（" + keyFingerprint + "）与固定指纹（" + normalizedFingerprint + "）不一致。");
            }

            try
            {
                // Import() rejects malformed rings; Encrypt() also proves an encryption subkey is present.
                _ = key.Encrypt([]);
            }
            catch (InvalidOperationException)
            {
                AddError(
                    issues,
                    ConnectionProfileFields.PinnedPgpPublicKeyArmored,
                    "节点 PGP 公钥没有可用于加密会话密钥的子密钥。请使用节点导出的公钥（包含加密子密钥）。");
            }
            catch (Exception exception)
            {
                AddError(
                    issues,
                    ConnectionProfileFields.PinnedPgpPublicKeyArmored,
                    "节点 PGP 公钥不能用于加密：" + exception.Message);
            }
        }

        private static void ValidateSshTunnel(
            bool useSshTunnel,
            string sshHost,
            string sshUser,
            List<ConnectionResolutionIssue> issues)
        {
            if (!useSshTunnel)
            {
                return;
            }

            if (sshHost.Length == 0)
            {
                AddError(issues, ConnectionProfileFields.SshHost, "使用 SSH 隧道时必须填写 SSH 主机。");
            }

            if (sshUser.Length == 0)
            {
                AddError(issues, ConnectionProfileFields.SshUser, "使用 SSH 隧道时必须填写 SSH 用户名。");
            }
        }

        private static void ValidateIdentityPaths(
            AuthenticationMethod authenticationMethod,
            string adminSecretKeyPath,
            string sshPrincipal,
            string sshPrivateKeyPath,
            List<ConnectionResolutionIssue> issues)
        {
            if (authenticationMethod == AuthenticationMethod.OpenPgp)
            {
                if (adminSecretKeyPath.Length == 0)
                {
                    AddError(
                        issues,
                        ConnectionProfileFields.AdminSecretKeyPath,
                        "未配置客户端 PGP 私钥文件路径。请在 node.json 中填写，或在“设置 → 默认连接密钥”中配置默认路径。");
                }
                else if (!File.Exists(adminSecretKeyPath))
                {
                    AddError(
                        issues,
                        ConnectionProfileFields.AdminSecretKeyPath,
                        "客户端 PGP 私钥文件不存在：" + adminSecretKeyPath + "。");
                }

                return;
            }

            if (sshPrincipal.Length == 0)
            {
                AddError(
                    issues,
                    ConnectionProfileFields.SshPrincipal,
                    "SSH 认证需要填写 principal。请在 node.json 中填写，或在“设置 → 默认连接密钥”中配置默认 principal。");
            }

            if (sshPrivateKeyPath.Length == 0)
            {
                AddError(
                    issues,
                    ConnectionProfileFields.SshPrivateKeyPath,
                    "未配置客户端 SSH 私钥文件路径。请在 node.json 中填写，或在“设置 → 默认连接密钥”中配置默认路径。");
            }
            else if (!File.Exists(sshPrivateKeyPath))
            {
                AddError(
                    issues,
                    ConnectionProfileFields.SshPrivateKeyPath,
                    "客户端 SSH 私钥文件不存在：" + sshPrivateKeyPath + "。");
            }
        }

        private static void AddError(
            List<ConnectionResolutionIssue> issues,
            string field,
            string message)
        {
            issues.Add(new ConnectionResolutionIssue(field, ConnectionIssueSeverity.Error, message));
        }

        private static bool IsValidHttpUrl(string value)
        {
            return Uri.TryCreate(value, UriKind.Absolute, out var address) &&
                   (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps) &&
                   !string.IsNullOrWhiteSpace(address.Host);
        }

        private static string ExpandEnvironmentVariables(string value)
        {
            var builder = new StringBuilder(value.Length);
            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];

                if (character == '%')
                {
                    var end = value.IndexOf('%', index + 1);
                    if (end > index + 1)
                    {
                        var name = value[(index + 1)..end];
                        var replacement = Environment.GetEnvironmentVariable(name);
                        if (replacement is not null)
                        {
                            builder.Append(replacement);
                            index = end;
                            continue;
                        }
                    }

                    builder.Append(character);
                    continue;
                }

                if (character == '$' && index + 1 < value.Length)
                {
                    if (value[index + 1] == '{')
                    {
                        var end = value.IndexOf('}', index + 2);
                        if (end > index + 2)
                        {
                            var name = value[(index + 2)..end];
                            var replacement = Environment.GetEnvironmentVariable(name);
                            if (replacement is not null)
                            {
                                builder.Append(replacement);
                                index = end;
                                continue;
                            }
                        }
                    }
                    else if (char.IsLetter(value[index + 1]) || value[index + 1] == '_')
                    {
                        var end = index + 2;
                        while (end < value.Length && (char.IsLetterOrDigit(value[end]) || value[end] == '_'))
                        {
                            end++;
                        }

                        var name = value[(index + 1)..end];
                        var replacement = Environment.GetEnvironmentVariable(name);
                        if (replacement is not null)
                        {
                            builder.Append(replacement);
                            index = end - 1;
                            continue;
                        }
                    }

                    builder.Append(character);
                    continue;
                }

                builder.Append(character);
            }

            return builder.ToString();
        }
    }
}
