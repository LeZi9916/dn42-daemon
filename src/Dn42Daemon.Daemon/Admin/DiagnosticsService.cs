using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Versioning;
using Dn42Daemon.Security.Trust;
using System.Globalization;

namespace Dn42Daemon.Daemon.Admin
{
    /// <summary>
    /// Server-side equivalent of the <c>doctor</c> CLI: configuration, path and tool checks that an
    /// operator can run from the desktop client without shell access. Only paths, toggles and versions
    /// are reported; secrets and key material are never included.
    /// </summary>
    public sealed class DiagnosticsService
    {
        /// <summary>
        /// Daemon configuration whose paths, binaries, and feature toggles are checked.
        /// </summary>
        private readonly DaemonConfiguration _configuration;
        /// <summary>
        /// State store used to check the applied generation state.
        /// </summary>
        private readonly StateStore _state;
        /// <summary>
        /// Optional trust store used to report trust entries and administrator coverage.
        /// </summary>
        private readonly TrustStore? _trust;

        /// <summary>
        /// Initializes the diagnostics service with daemon state and optional trust data.
        /// </summary>
        /// <param name="configuration">Daemon configuration to check.</param>
        /// <param name="state">State store containing applied state.</param>
        /// <param name="trust">Optional trust store used for trust checks.</param>
        /// <exception cref="ArgumentNullException">A required configuration or state argument is null.</exception>
        public DiagnosticsService(
            DaemonConfiguration configuration,
            StateStore state,
            TrustStore? trust = null)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(state);

            _configuration = configuration;
            _state = state;
            _trust = trust;
        }

        /// <summary>
        /// Runs all configuration, path, tool, state, trust, and audit-anchor checks.
        /// Checks report their own status instead of throwing when a dependency is missing.
        /// </summary>
        /// <param name="cancellationToken">Token checked before the checks are run.</param>
        /// <returns>Response containing all diagnostic checks, daemon version, and generation time.</returns>
        /// <exception cref="OperationCanceledException">The token is canceled before checks begin.</exception>
        public Task<DiagnosticsResponse> RunAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var checks = new List<DiagnosticCheck>
            {
                CheckStorageRoot(),
                CheckRuntimeDirectory(),
                CheckBirdRoot(),
                CheckBirdBinary("bird", _configuration.Bird.Binary, "安装 bird2 或修正 bird.binary。"),
                CheckBirdBinary("birdc", _configuration.Bird.Ctl, "安装 bird2 或修正 bird.ctl。"),
                CheckNetworkBackend(),
                CheckInterfacesDirectory(),
                CheckTool("tools.ip", _configuration.Tools.IpBinary, "安装 iproute2。"),
                CheckTool("tools.wg", _configuration.Tools.WgBinary, "安装 wireguard-tools（创建 WireGuard 隧道时需要）。"),
                CheckTool("tools.sh", _configuration.Tools.ShBinary, "安装 POSIX shell。"),
                CheckTool("tools.ifup", _configuration.Tools.IfUpBinary, "安装 ifupdown（network.backend=ifupdown 时需要）。"),
                CheckTool("tools.gpg", _configuration.Security.GpgBinary, "安装 GnuPG。"),
                CheckTool("tools.sshkeygen", _configuration.Security.SshKeygenBinary, "安装 OpenSSH client。"),
                CheckTrustStore(),
                CheckAppliedState(),
                CheckAuditAnchor()
            };

            return Task.FromResult(new DiagnosticsResponse
            {
                Checks = checks,
                DaemonVersion = DaemonVersionInfo.Version,
                GeneratedAt = DateTimeOffset.UtcNow
            });
        }

        /// <summary>
        /// Checks that the configured storage root directory exists.
        /// </summary>
        /// <returns>Ok or Error check describing the storage root.</returns>
        private DiagnosticCheck CheckStorageRoot()
        {
            var root = _configuration.Storage.Root;
            if (!Directory.Exists(root))
            {
                return Error("storage.root", "存储根目录", $"目录不存在：{root}", "创建目录并确保 daemon 有写权限。");
            }

            return Ok("storage.root", "存储根目录", root);
        }

        /// <summary>
        /// Checks that the configured runtime directory exists.
        /// </summary>
        /// <returns>Ok or Warning check describing the runtime directory.</returns>
        private DiagnosticCheck CheckRuntimeDirectory()
        {
            var path = _configuration.Storage.RuntimeDirectory;
            if (!Directory.Exists(path))
            {
                return Warning(
                    "storage.runtime",
                    "运行时目录",
                    $"目录不存在：{path}",
                    "daemon 启动时会创建；若持续缺失，检查 systemd 的 RuntimeDirectory 配置。");
            }

            return Ok("storage.runtime", "运行时目录", path);
        }

        /// <summary>
        /// Checks the Bird configuration root when Bird management is enabled.
        /// </summary>
        /// <returns>Ok, Warning, or Error check describing the Bird root.</returns>
        private DiagnosticCheck CheckBirdRoot()
        {
            if (!_configuration.Bird.Enabled)
            {
                return Warning("bird.root", "Bird 配置根", "bird.enabled=false，本次不检查。", "如需下发 Bird 配置，请设为 true。");
            }

            var root = _configuration.Bird.Root;
            if (!Directory.Exists(root))
            {
                return Error("bird.root", "Bird 配置根", $"目录不存在：{root}", "创建 /etc/bird 或修正 bird.root。");
            }

            return Ok("bird.root", "Bird 配置根", root);
        }

        /// <summary>
        /// Checks that a configured Bird executable can be resolved when Bird management is enabled.
        /// </summary>
        /// <param name="id">Diagnostic identifier suffix for the executable.</param>
        /// <param name="binary">Configured executable name or path.</param>
        /// <param name="remedy">Guidance shown when the executable cannot be found.</param>
        /// <returns>Ok, Warning, or Error check describing the executable.</returns>
        private DiagnosticCheck CheckBirdBinary(string id, string binary, string remedy)
        {
            if (!_configuration.Bird.Enabled)
            {
                return Warning("bird." + id, "Bird 可执行文件 " + id, "bird.enabled=false，本次不检查。", string.Empty);
            }

            return Probe(binary) is { } resolved
                ? Ok("bird." + id, "Bird 可执行文件 " + id, resolved)
                : Error("bird." + id, "Bird 可执行文件 " + id, $"找不到 {binary}。", remedy);
        }

        /// <summary>
        /// Checks that the configured network persistence backend is supported.
        /// </summary>
        /// <returns>Ok, Warning, or Error check describing the backend.</returns>
        private DiagnosticCheck CheckNetworkBackend()
        {
            var backend = _configuration.Network.Backend;
            return backend switch
            {
                "ifupdown" => Ok("network.backend", "网络持久化后端", "ifupdown（写入 interfaces.d）"),
                "runtime-only" => Warning(
                    "network.backend",
                    "网络持久化后端",
                    "runtime-only：重启后接口/隧道状态丢失。",
                    "生产节点建议使用 ifupdown。"),
                _ => Error("network.backend", "网络持久化后端", $"未知后端：{backend}", "只能使用 ifupdown 或 runtime-only。")
            };
        }

        /// <summary>
        /// Checks the ifupdown interfaces directory when that backend is active.
        /// </summary>
        /// <returns>Ok, Warning, or Error check describing the interfaces directory.</returns>
        private DiagnosticCheck CheckInterfacesDirectory()
        {
            if (!string.Equals(_configuration.Network.Backend, "ifupdown", StringComparison.Ordinal))
            {
                return Warning("network.interfacesDirectory", "ifupdown 目录", "当前后端不是 ifupdown，本次不检查。", string.Empty);
            }

            var path = _configuration.Network.InterfacesDirectory;
            if (!Directory.Exists(path))
            {
                return Error(
                    "network.interfacesDirectory",
                    "ifupdown 目录",
                    $"目录不存在：{path}",
                    "安装 ifupdown 并创建 /etc/network/interfaces.d。");
            }

            return Ok("network.interfacesDirectory", "ifupdown 目录", path);
        }

        /// <summary>
        /// Checks whether an external tool can be resolved on PATH.
        /// </summary>
        /// <param name="id">Stable diagnostic identifier for the tool.</param>
        /// <param name="binary">Executable name or path to resolve.</param>
        /// <param name="remedy">Guidance shown when the tool cannot be found.</param>
        /// <returns>Ok or Warning check describing the tool.</returns>
        private static DiagnosticCheck CheckTool(string id, string binary, string remedy)
        {
            return Probe(binary) is { } resolved
                ? Ok(id, "工具 " + binary, resolved)
                : Warning(id, "工具 " + binary, $"未在 PATH 中找到 {binary}。", remedy);
        }

        /// <summary>
        /// Checks that a trust store exists, has entries, and includes at least one administrator.
        /// </summary>
        /// <returns>Ok, Warning, or Error check describing trust coverage.</returns>
        private DiagnosticCheck CheckTrustStore()
        {
            if (_trust is null)
            {
                return Error(
                    "security.trust",
                    "信任库",
                    "未初始化节点身份或信任库未加载。",
                    "在节点上执行 dn42-daemon init（需要 gpg）并添加至少一个管理员信任条目。");
            }

            var entries = _trust.Entries;
            var admins = entries.Count(static entry => entry.Role == Contracts.Protocol.TrustRole.Admin);
            var detail = $"条目 {entries.Count.ToString(CultureInfo.InvariantCulture)} · 管理员 {admins.ToString(CultureInfo.InvariantCulture)} · 版本 {_trust.Version}";
            if (entries.Count == 0)
            {
                return Warning("security.trust", "信任库", detail, "没有任何信任条目，客户端无法建立会话。");
            }

            if (admins == 0)
            {
                return Warning("security.trust", "信任库", detail, "没有 Admin 条目，apply/confirm/rollback 都会返回 403。");
            }

            return Ok("security.trust", "信任库", detail);
        }

        /// <summary>
        /// Checks that an applied state snapshot exists and reports its generation and modification time.
        /// </summary>
        /// <returns>Ok or Warning check describing applied state.</returns>
        private DiagnosticCheck CheckAppliedState()
        {
            var state = _state.LoadState();
            if (state is null)
            {
                return Warning("state.applied", "已应用状态", "尚未 apply 过任何配置。", "先推送一次配置以建立 state.json 与 generation。");
            }

            // Read the timestamp on each run: the service is a singleton and the state file changes
            // whenever an apply succeeds.
            var statePath = Path.Combine(_configuration.Storage.Root, "state.json");
            var modified = File.Exists(statePath)
                ? new DateTimeOffset(File.GetLastWriteTimeUtc(statePath), TimeSpan.Zero).ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : "未知";
            return Ok(
                "state.applied",
                "已应用状态",
                $"代次 {state.CurrentGeneration.ToString(CultureInfo.InvariantCulture)} · 最近写入 {modified}");
        }

        /// <summary>
        /// Checks the audit anchor configuration and reports whether remote anchoring is enabled.
        /// </summary>
        /// <returns>Ok or Error check describing the audit anchor settings.</returns>
        private DiagnosticCheck CheckAuditAnchor()
        {
            var anchor = _configuration.AuditAnchor;
            if (!anchor.Enabled)
            {
                return Ok("audit.anchor", "审计远端锚定", "未启用。");
            }

            if (string.IsNullOrWhiteSpace(anchor.Endpoint))
            {
                return Error("audit.anchor", "审计远端锚定", "已启用但 endpoint 为空。", "填写 auditAnchor.endpoint 或关闭该功能。");
            }

            return Ok("audit.anchor", "审计远端锚定", $"每 {anchor.IntervalSeconds.ToString(CultureInfo.InvariantCulture)}s 发布到 {anchor.Endpoint}");
        }

        /// <summary>
        /// Resolves an executable the same way the daemon's process runner would: absolute paths are
        /// checked directly, bare names are searched along PATH (and PATHEXT on Windows).
        /// </summary>
        /// <param name="binary">Absolute path or bare executable name to resolve.</param>
        /// <returns>Resolved executable path, or null when no executable is found.</returns>
        internal static string? Probe(string binary)
        {
            if (string.IsNullOrWhiteSpace(binary))
            {
                return null;
            }

            var trimmed = binary.Trim();
            if (Path.IsPathRooted(trimmed))
            {
                return File.Exists(trimmed) ? trimmed : null;
            }

            var path = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            var extensions = OperatingSystem.IsWindows()
                ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE;.CMD;.BAT").Split(';', StringSplitOptions.RemoveEmptyEntries)
                : [string.Empty];
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (var extension in extensions)
                {
                    var candidate = Path.Combine(directory, trimmed + extension);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Creates a successful diagnostic check.
        /// </summary>
        /// <param name="id">Stable diagnostic identifier.</param>
        /// <param name="label">Human-readable check label.</param>
        /// <param name="detail">Detail text describing the observed value.</param>
        /// <returns>Diagnostic check with Ok status.</returns>
        private static DiagnosticCheck Ok(string id, string label, string detail)
        {
            return new DiagnosticCheck
            {
                Id = id,
                Label = label,
                Status = DiagnosticStatus.Ok,
                Detail = detail
            };
        }

        /// <summary>
        /// Creates a warning diagnostic check with remediation guidance.
        /// </summary>
        /// <param name="id">Stable diagnostic identifier.</param>
        /// <param name="label">Human-readable check label.</param>
        /// <param name="detail">Detail text describing the observed condition.</param>
        /// <param name="remedy">Guidance shown to the operator.</param>
        /// <returns>Diagnostic check with Warning status.</returns>
        private static DiagnosticCheck Warning(string id, string label, string detail, string remedy)
        {
            return new DiagnosticCheck
            {
                Id = id,
                Label = label,
                Status = DiagnosticStatus.Warning,
                Detail = detail,
                Remedy = remedy
            };
        }

        /// <summary>
        /// Creates an error diagnostic check with remediation guidance.
        /// </summary>
        /// <param name="id">Stable diagnostic identifier.</param>
        /// <param name="label">Human-readable check label.</param>
        /// <param name="detail">Detail text describing the observed error.</param>
        /// <param name="remedy">Guidance shown to the operator.</param>
        /// <returns>Diagnostic check with Error status.</returns>
        private static DiagnosticCheck Error(string id, string label, string detail, string remedy)
        {
            return new DiagnosticCheck
            {
                Id = id,
                Label = label,
                Status = DiagnosticStatus.Error,
                Detail = detail,
                Remedy = remedy
            };
        }
    }
}
