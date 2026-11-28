using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Daemon.Versioning;
using System.Globalization;

namespace Dn42Daemon.Daemon.Admin;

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
    /// Optional live SSH policy used to report administrator coverage.
    /// </summary>
    private readonly SshAccessPolicy? _access;
    /// <summary>
    /// Conventional paths used for backend-specific checks.
    /// </summary>
    private readonly NetworkBackendPaths _backendPaths;

    /// <summary>
    /// Initializes the diagnostics service with daemon state and optional live SSH policy.
    /// </summary>
    /// <param name="configuration">Daemon configuration to check.</param>
    /// <param name="state">State store containing applied state.</param>
    /// <param name="access">Optional live policy used for SSH access checks.</param>
    /// <param name="backendPaths">Optional backend paths, primarily for tests.</param>
    /// <exception cref="ArgumentNullException">A required configuration or state argument is null.</exception>
    public DiagnosticsService(
        DaemonConfiguration configuration,
        StateStore state,
        SshAccessPolicy? access = null,
        NetworkBackendPaths? backendPaths = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(state);

        _configuration = configuration;
        _state = state;
        _access = access;
        var defaults = NetworkBackendPaths.Default;
        _backendPaths = backendPaths ?? new NetworkBackendPaths
        {
            IfupdownInterfacesDirectory = string.IsNullOrWhiteSpace(configuration.Network.InterfacesDirectory)
                ? defaults.IfupdownInterfacesDirectory
                : configuration.Network.InterfacesDirectory,
            IfupdownIfUpDirectory = string.IsNullOrWhiteSpace(configuration.Network.IfUpDirectory)
                ? defaults.IfupdownIfUpDirectory
                : configuration.Network.IfUpDirectory,
            IfupdownInterfacesFile = string.IsNullOrWhiteSpace(configuration.Network.InterfacesFile)
                ? defaults.IfupdownInterfacesFile
                : configuration.Network.InterfacesFile
        };
    }

    /// <summary>
    /// Runs all configuration, path, tool, state, SSH access, and audit-anchor checks.
    /// Checks report their own status instead of throwing when a dependency is missing.
    /// </summary>
    /// <param name="cancellationToken">Token checked before the checks are run.</param>
    /// <returns>Response containing all diagnostic checks, daemon version, and generation time.</returns>
    /// <exception cref="OperationCanceledException">The token is canceled before checks begin.</exception>
    public Task<DiagnosticsResponse> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var backendKind = NetworkBackendNames.TryParse(_configuration.Network.Backend, out var parsedBackend)
            ? parsedBackend
            : NetworkPersistenceBackendKind.RuntimeOnly;
        var checks = new List<DiagnosticCheck>
        {
            CheckStorageRoot(),
            CheckRuntimeDirectory(),
            CheckBirdRoot(),
            CheckBirdBinary("bird", _configuration.Bird.Binary, "安装 bird2 或修正 bird.binary。"),
            CheckBirdBinary("birdc", _configuration.Bird.Ctl, "安装 bird2 或修正 bird.ctl。"),
            CheckNetworkBackend(),
            CheckInterfacesDirectory(backendKind),
            CheckBackendDirectory(
                "network.systemdNetwork",
                "systemd-networkd 配置目录",
                _backendPaths.SystemdNetworkDirectory,
                backendKind == NetworkPersistenceBackendKind.SystemdNetworkd,
                "安装 systemd-networkd 或创建 /etc/systemd/network。"),
            CheckBackendDirectory(
                "network.netplan",
                "netplan 配置目录",
                _backendPaths.NetplanDirectory,
                backendKind == NetworkPersistenceBackendKind.Netplan,
                "安装 netplan.io 或创建 /etc/netplan。"),
            CheckBackendDirectory(
                "network.connections",
                "NetworkManager 连接目录",
                _backendPaths.NetworkManagerConnectionDirectory,
                backendKind == NetworkPersistenceBackendKind.NetworkManager,
                "安装 NetworkManager 或创建 system-connections 目录。"),
            CheckBackendFile(
                "network.hookUnit",
                "物理接口持久化 unit",
                _backendPaths.HookUnitPath,
                backendKind is NetworkPersistenceBackendKind.SystemdNetworkd
                    or NetworkPersistenceBackendKind.Netplan
                    or NetworkPersistenceBackendKind.NetworkManager,
                "安装 deploy/systemd/dn42-daemon-network-persist.service 或重新运行安装脚本。"),
            CheckBackendFile(
                "network.dispatcherScript",
                "NetworkManager dispatcher",
                _backendPaths.NetworkManagerDispatcherScriptPath,
                backendKind == NetworkPersistenceBackendKind.NetworkManager,
                "安装 deploy/networkmanager/90-dn42-daemon 或重新运行安装脚本。"),
            CheckInactiveBackendFiles(backendKind),
            CheckBackendTool(
                "tools.ifup",
                _configuration.Tools.IfUpBinary,
                backendKind == NetworkPersistenceBackendKind.Ifupdown,
                "安装 ifupdown（network.backend=ifupdown 时需要）。"),
            CheckBackendTool(
                "tools.networkctl",
                "networkctl",
                backendKind == NetworkPersistenceBackendKind.SystemdNetworkd,
                "安装 systemd-networkd（network.backend=systemd-networkd 时需要）。"),
            CheckBackendTool(
                "tools.netplan",
                "netplan",
                backendKind == NetworkPersistenceBackendKind.Netplan,
                "安装 netplan.io（network.backend=netplan 时需要）。"),
            CheckBackendTool(
                "tools.nmcli",
                "nmcli",
                backendKind == NetworkPersistenceBackendKind.NetworkManager,
                "安装 NetworkManager（network.backend=networkmanager 时需要）。"),
            CheckBackendTool(
                "tools.systemctl",
                "systemctl",
                backendKind is NetworkPersistenceBackendKind.SystemdNetworkd
                    or NetworkPersistenceBackendKind.Netplan
                    or NetworkPersistenceBackendKind.NetworkManager,
                "安装 systemd 工具（物理接口持久化 unit 需要）。"),
            CheckTool("tools.ip", _configuration.Tools.IpBinary, "安装 iproute2。"),
            CheckTool("tools.wg", _configuration.Tools.WgBinary, "安装 wireguard-tools（创建 WireGuard 隧道时需要）。"),
            CheckTool("tools.sh", _configuration.Tools.ShBinary, "安装 POSIX shell。"),
            CheckSshAccess(),
            CheckAppliedState(),
            CheckAuditAnchor()
        };

        if (_configuration.Bird.Enabled && !BirdConfigValidator.UsesSystemd)
        {
            checks.Add(CheckBirdBinary("bwrap", "/usr/bin/bwrap", "安装 Bubblewrap 并允许创建 Linux 命名空间。"));
            checks.Add(CheckBirdBinary("prlimit", "/usr/bin/prlimit", "安装 prlimit（Alpine: util-linux-misc）。"));
            checks.Add(CheckBirdBinary("ldd", "/usr/bin/ldd", "安装 ldd（Alpine: musl-utils）。"));
        }

        if (_configuration.AuditAnchor.Enabled)
        {
            checks.Add(CheckTool("tools.gpg", _configuration.Security.GpgBinary, "远端审计锚定需要 GnuPG。"));
        }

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
        if (!NetworkBackendNames.TryParse(backend, out var kind))
        {
            return Error(
                "network.backend",
                "网络持久化后端",
                $"未知后端：{backend}",
                "只能使用 " + NetworkBackendNames.FormatSupported() + "。");
        }

        return kind switch
        {
            NetworkPersistenceBackendKind.Ifupdown => Ok("network.backend", "网络持久化后端", "ifupdown（写入 interfaces.d）"),
            NetworkPersistenceBackendKind.SystemdNetworkd => Ok(
                "network.backend",
                "网络持久化后端",
                "systemd-networkd（写入 /etc/systemd/network）"),
            NetworkPersistenceBackendKind.Netplan => Ok(
                "network.backend",
                "网络持久化后端",
                "netplan（写入 /etc/netplan，networkd renderer）"),
            NetworkPersistenceBackendKind.NetworkManager => Ok(
                "network.backend",
                "网络持久化后端",
                "NetworkManager（写入 system-connections）"),
            NetworkPersistenceBackendKind.RuntimeOnly => Warning(
                "network.backend",
                "网络持久化后端",
                "runtime-only：重启后接口状态丢失。",
                "生产节点建议使用 ifupdown、systemd-networkd、netplan 或 networkmanager。"),
            _ => Error("network.backend", "网络持久化后端", $"未知后端：{backend}", "选择受支持的持久化后端。")
        };
    }

    /// <summary>
    /// Checks the ifupdown interfaces directory when that backend is active.
    /// </summary>
    /// <param name="backendKind">The selected backend.</param>
    /// <returns>Ok, Warning, or Error check describing the interfaces directory.</returns>
    private DiagnosticCheck CheckInterfacesDirectory(NetworkPersistenceBackendKind backendKind)
    {
        if (backendKind != NetworkPersistenceBackendKind.Ifupdown)
        {
            return Ok("network.interfacesDirectory", "ifupdown 目录", "当前后端不是 ifupdown，本次不检查。");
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
    /// Checks a backend-specific directory when its backend is active.
    /// </summary>
    /// <param name="id">Stable diagnostic identifier.</param>
    /// <param name="label">Human-readable label.</param>
    /// <param name="path">Directory path.</param>
    /// <param name="active">Whether the backend is active.</param>
    /// <param name="remedy">Remediation guidance.</param>
    /// <returns>Ok, Warning, or Error check describing the directory.</returns>
    private static DiagnosticCheck CheckBackendDirectory(
        string id,
        string label,
        string path,
        bool active,
        string remedy)
    {
        if (!active)
        {
            return Ok(id, label, "当前后端不使用该目录，本次不检查。");
        }

        if (!Directory.Exists(path))
        {
            return Error(id, label, $"目录不存在：{path}", remedy);
        }

        return Ok(id, label, path);
    }

    /// <summary>
    /// Checks a backend-specific helper file when its backend is active.
    /// </summary>
    /// <param name="id">Stable diagnostic identifier.</param>
    /// <param name="label">Human-readable label.</param>
    /// <param name="path">File path.</param>
    /// <param name="active">Whether the backend is active.</param>
    /// <param name="remedy">Remediation guidance.</param>
    /// <returns>Ok, Warning, or Error check describing the file.</returns>
    private static DiagnosticCheck CheckBackendFile(
        string id,
        string label,
        string path,
        bool active,
        string remedy)
    {
        if (!active)
        {
            return Ok(id, label, "当前后端不使用该文件，本次不检查。");
        }

        if (!File.Exists(path))
        {
            return Warning(id, label, $"文件不存在：{path}", remedy);
        }

        return Ok(id, label, path);
    }

    /// <summary>
    /// Checks a tool only when the selected backend needs it.
    /// </summary>
    /// <param name="id">Stable diagnostic identifier.</param>
    /// <param name="binary">Executable name or path.</param>
    /// <param name="active">Whether the tool is relevant to the selected backend.</param>
    /// <param name="remedy">Remediation guidance.</param>
    /// <returns>Ok, Warning, or Error check describing the tool.</returns>
    private static DiagnosticCheck CheckBackendTool(string id, string binary, bool active, string remedy)
    {
        if (!active)
        {
            return Ok(id, "工具 " + binary, "当前后端不需要该工具，本次不检查。");
        }

        return Probe(binary) is { } resolved
            ? Ok(id, "工具 " + binary, resolved)
            : Warning(id, "工具 " + binary, $"未在 PATH 中找到 {binary}。", remedy);
    }

    /// <summary>
    /// Reports managed files left behind by a network backend that is not selected.
    /// </summary>
    /// <param name="backendKind">The selected backend.</param>
    /// <returns>Ok or Warning check describing inactive backend files.</returns>
    private DiagnosticCheck CheckInactiveBackendFiles(NetworkPersistenceBackendKind backendKind)
    {
        IReadOnlyList<string> files;
        try
        {
            files = NetworkBackendCleanup.FindInactiveManagedFiles(
                NetworkBackendNames.ToName(backendKind),
                _backendPaths);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Warning(
                "network.inactiveFiles",
                "非活动后端文件",
                $"无法检查遗留文件：{exception.Message}",
                "检查 /etc 下网络后端目录的读取权限。");
        }

        if (files.Count == 0)
        {
            return Ok("network.inactiveFiles", "非活动后端文件", "没有发现其他后端遗留的托管文件。");
        }

        var sample = string.Join(", ", files.Take(3));
        return Warning(
            "network.inactiveFiles",
            "非活动后端文件",
            $"发现 {files.Count.ToString(CultureInfo.InvariantCulture)} 个其他后端遗留文件：{sample}",
            "推送一次当前项目或执行手动对账，新的后端会清理这些托管文件。");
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
    /// Checks whether the SSH principal policy grants application access to an administrator.
    /// </summary>
    /// <returns>Diagnostic status and counts from the effective access policy.</returns>
    private DiagnosticCheck CheckSshAccess()
    {
        var (principals, administrators) = _access?.GetCounts() ??
            (_configuration.SshAccess.Principals.Count,
             _configuration.SshAccess.Principals.Count(principal => principal.Role == "Admin"));
        var detail = $"账号 {principals.ToString(CultureInfo.InvariantCulture)} · 管理员 {administrators.ToString(CultureInfo.InvariantCulture)}";
        if (administrators == 0)
        {
            return Warning("security.sshAccess", "SSH 应用授权", detail, "配置至少一个 Admin 角色账号并重新加载 SSH 应用授权。");
        }

        return Ok("security.sshAccess", "SSH 应用授权", detail);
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
