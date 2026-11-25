# dn42-daemon

dn42 多节点 Bird 配置与网络资源管理守护进程。用一个集中的桌面客户端管理多台 Linux 节点的 Bird 配置块、隧道与接口，由节点上的守护进程（Native AOT）落地并自动重载 Bird。

> 状态：**0.2.0 MVP（桌面端能力补齐）**。已实现：Bird 块合并/生成/落盘、`bird -p` 校验与重载失败恢复、`refs/` 导入、项目/状态/历史/审计、节点身份生成与 `identity`/`trust` CLI、会话握手 + AES-GCM 信封 + 信任库、X25519 前向保密、`plan/validate/apply`、接口/ifupdown/commit-confirm、**systemd-networkd / netplan / NetworkManager 接口持久化后端（启动参数 `--network-backend` 选择）**、WireGuard/GRE/IPIP 隧道、周期对账与自动修复、`/v1/bird/*` 查询、`/v1/files`、`/v1/bird/config`、`/v1/network/state`、`/v1/generations/rollback`、`/v1/audit`（哈希链）、`/v1/reconcile`、`/v1/generations/list|get`、`/v1/diagnostics`、`/v1/daemon/config`、`/v1/trust/list|add|remove`、审计远端签名锚定、跨进程限流、认证失败锁定、多节点批量推送，以及桌面端 Bird 编辑器（行号、语法高亮、关键字补全、本地语法检查、变量占位符）、Peer 管理（侧边栏信息、独立窗口编辑与生成的 protocol 预览）、节点集群（节点 endpoint、列设置与自定义列）、节点变量（身份变量就地编辑）、**网络资源页（接口/隧道/密钥编辑 + 实况对照 + 手动对账）**、**审计与代次页（哈希链校验、代次内容、按代次回滚）**、**安全与诊断页（身份/指纹、信任管理、doctor 检查、生效配置）**、运行状态页（路由/只读命令/生成配置对照/漂移/操作详情）与连接/推送 UI。节点名称创建后只读；节点身份在「节点变量」页以身份变量维护，编辑节点只维护名称与连接参数；未实现：`logging.level` 过滤、`maxTotalBytes` 强制清理、`ManifestOptions.force`；AOT 发布需在 Linux/CI 构建。

---

## 快速开始

### 环境要求

| 用途 | 要求 |
| --- | --- |
| 构建 | .NET SDK **10.0.401**（见 `global.json`），Windows 10/11 或 Linux |
| 守护进程运行 | Linux（systemd），root（接口管理另需 `CAP_NET_ADMIN`） |
| 运行时依赖 | `gpg`、`ssh-keygen`、`bird`/`birdc`、`ip`，可选 `wg`、`ifupdown`；原生后端另需 `networkctl`（systemd-networkd）、`netplan` 或 `nmcli`（NetworkManager） |
| 桌面客户端 | Windows / Linux 桌面，Avalonia 12.1.4 |

Linux Native AOT 必须在 **Linux** 上发布，Windows 无法交叉编译 Linux 目标（详见 `docs/architecture.md`）。已在 WSL Ubuntu 24.04 上验证 `linux-x64` AOT 发布、启动和 `/v1/health`、`/v1/identity`。

### 本地构建与运行

```bash
# Restore and build
dotnet restore Dn42Daemon.sln
dotnet build Dn42Daemon.sln -c Release

# Create config (default /etc/dn42-daemon/daemon.json; use --config for a writable path)
dotnet run --project src/Dn42Daemon.Daemon -c Release -- \
  init --node-name ca1 --config ./tmp/daemon.json --storage ./tmp/state

# Environment check
dotnet run --project src/Dn42Daemon.Daemon -c Release -- \
  doctor --config ./tmp/daemon.json

# Start the HTTP daemon
dotnet run --project src/Dn42Daemon.Daemon -c Release -- \
  run --config ./tmp/daemon.json

# Optionally override the interface persistence backend at startup
dotnet run --project src/Dn42Daemon.Daemon -c Release -- \
  run --config ./tmp/daemon.json --network-backend systemd-networkd

# Verify from another terminal
curl -fsS http://127.0.0.1:8787/v1/health
```

> 在没有 Bird 的开发机上，`doctor` 会因为 `/etc/bird` 不存在而失败。把 `daemon.json` 的 `bird.root` 指向一个本地目录，或临时设置 `bird.enabled: false`。`init` 会尝试生成节点 PGP 身份（需要 `gpg`）。

身份与信任：

```bash
dn42-daemon identity --config ./tmp/daemon.json
dn42-daemon trust add --type pgp --name dev --role admin --file dev.pub.asc \
  --config ./tmp/daemon.json
```

桌面客户端：

```powershell
dotnet run --project src/Dn42Daemon.Frontend -c Release
```

### 测试

CI 使用 `dotnet test`。在受限 Windows 沙箱中 VSTest 主机可能被拦截，此时直接运行测试可执行文件（xunit v3 每个测试项目本身是 `Exe`）：

```powershell
dotnet build Dn42Daemon.sln -c Release
.\tests\Dn42Daemon.Core.Tests\bin\Release\net10.0\Dn42Daemon.Core.Tests.exe
.\tests\Dn42Daemon.Security.Tests\bin\Release\net10.0\Dn42Daemon.Security.Tests.exe
.\tests\Dn42Daemon.Daemon.Tests\bin\Release\net10.0\Dn42Daemon.Daemon.Tests.exe
.\tests\Dn42Daemon.Frontend.Tests\bin\Release\net10.0\Dn42Daemon.Frontend.Tests.exe
```

```bash
# Linux
./tests/Dn42Daemon.Core.Tests/bin/Release/net10.0/Dn42Daemon.Core.Tests
```

### WSL 集成验证

在 WSL Ubuntu 24.04（root）中安装 `bird2`、`wireguard-tools`、`ifupdown` 后，使用 `linux-x64` AOT 守护进程与 `Dn42Daemon.Client` 做过以下真实运行验证：

- 节点 `init`、管理员 PGP `trust add`、加密会话握手；
- Bird 全局块 + 节点块生成、`bird -p` 校验、`birdc configure` 重载（BIRD 2.14）；
- dummy 接口创建、地址/MTU/up、`/v1/network/state`；
- 物理 `eth0` 的 commit-confirm 超时回滚，并恢复上一份 state（接口与状态均回滚）；
- GRE、WireGuard 隧道的创建、读取、`apply` 删除；
- `ifupdown` 写入 `interfaces.d`，删除资源后文件清理；
- `/v1/files`、`/v1/bird/config`、`/v1/audit` 与漂移检测。

注：WSL 的 `/mnt/c` 是 DrvFs，不能 bind Unix domain socket，也不能可靠执行原子替换；运行时应把 `storage.runtimeDirectory` 和 `bird.root` 放在 `/run`、`/tmp` 等 ext4 路径。真实 Linux 上使用 `/run/dn42-daemon` 与 `/etc/bird` 即可。

### 发布 AOT / 桌面端

```bash
# Linux AOT (must run on Linux; requires clang and zlib headers)
bash scripts/publish-aot.sh --runtime linux-x64

# Outputs: artifacts/aot/linux-x64/dn42-daemon and artifacts/dn42-daemon-<rid>.tar.gz
```

```powershell
# Windows PowerShell 5.1+；默认执行策略可能拦截 .ps1，显式 Bypass 一次即可
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish-aot.ps1

# Avalonia 桌面端：self-contained 目录发布（不是单文件包）
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish-frontend.ps1 -Runtime win-x64 -NoPackage

# 产物：artifacts/frontend/win-x64/Dn42Daemon.Frontend.exe
# 运行时要保留同目录的 DLL/资源文件，不要只复制 exe。
```

### 桌面端启动故障排查

- **请运行目录发布版**：`artifacts/frontend/win-x64/Dn42Daemon.Frontend.exe`（或 `scripts/publish-frontend.ps1` 生成的对应目录）；也可以分发 `artifacts/dn42-daemon-frontend-win-x64.zip`，解压后运行。不要把 `PublishSingleFile=true` 的单文件包作为默认分发方式。
- 如果双击单文件包后立即退出，并提示 `Failure processing application bundle` / `Failed to create directory ... for extracting bundled files. Error code: 5`，这是单文件宿主解压到 `%TEMP%\.net` 失败，不是 Avalonia UI 崩溃。改用目录发布版；或把 `TEMP`/`TMP` 指向可写目录，并设置 `DOTNET_BUNDLE_EXTRACT_BASE_DIR` 后重试。
- 目录发布版启动后主窗口标题应为 `dn42-daemon 控制台`，进程保持运行。
- 开发时可直接 `dotnet run --project src/Dn42Daemon.Frontend`；需要 .NET 10 Desktop Runtime（或用 self-contained 目录版）。
- 若仍无窗口，请查看 Windows 事件查看器 `.NET Runtime`/`Application Error`，或临时设置 `DOTNET_DbgEnableMiniDump=1` 收集转储。

---

## 架构概览

```
┌────────────────────────────────────────────────────────────┐
│ 客户端（Avalonia 桌面端，BouncyCastle OpenPGP）             │
│   项目/块/Peer/变量编辑 · 网络资源（接口/隧道/密钥）        │
│   推送（plan/validate/apply/确认）· 运行状态（路由/命令）   │
│   审计与代次回滚 · 安全与诊断（信任/doctor/生效配置）       │
└───────────────┬────────────────────────────────────────────┘
                │ HTTP /v1（X-Dn42-Client: desktop）
                │ 会话握手 + AES-256-GCM 信封
                │ 可选：ssh -L 隧道 / 直连 + allowedCidrs
┌───────────────▼────────────────────────────────────────────┐
│ 节点守护进程 dn42-daemon（Native AOT，Kestrel，自定义 Router）│
│  ├─ Contracts：DTO / Manifest / Bird 块模型 / 源生成 JSON    │
│  ├─ Core：块合并·生成·校验·重载，规划，接口/隧道，状态与审计 │
│  ├─ Security：gpg/ssh-keygen、信任库、会话、AES-GCM 信封     │
│  └─ Daemon：CLI、配置、IP 访问控制、/v1 API、apply 编排、    │
│             管理端点（reconcile/diagnostics/config/trust）   │
└───────┬────────────────────┬──────────────────────┬──────────┘
        │                    │                      │
  /etc/bird            /var/lib/dn42-daemon     ip / wg
  生成 include-only     state.json, generations  接口与隧道
  bird.conf + blocks/   blobs/, secrets/, audit/
  + assets/             （已实现）
        │
        ├─ ifupdown: /etc/network/interfaces.d
        ├─ systemd-networkd: /etc/systemd/network
        ├─ netplan: /etc/netplan
        └─ NetworkManager: /etc/NetworkManager/system-connections
```

数据流（守护进程 API 与桌面端推送已接入，见 [docs/architecture.md](docs/architecture.md#5-应用流水线已实现)）：

```
桌面端编辑项目 → POST /v1/plan → POST /v1/validate → POST /v1/apply
→ 写 blobs/generation → 接口/隧道 → 落盘 Bird 文件 → birdc configure
→ 若接口变更需确认：/v1/apply/confirm（或超时回滚）→ 记录 generation / audit
```

---

## 仓库结构

```
src/
  Dn42Daemon.Contracts      DTO、Manifest、Bird 块模型、JSON 源生成、校验
  Dn42Daemon.Core           Bird 块合并/生成、旧 refs 导入、项目库、状态库、进程执行
  Dn42Daemon.Security       gpg / ssh-keygen 包装、会话密钥派生、AES-GCM 信封
  Dn42Daemon.Security.Pgp   桌面端 OpenPGP（BouncyCastle），守护进程不引用
  Dn42Daemon.Client         HTTP 客户端 / 握手 / 加密信封 / SSH 隧道（已实现，桌面端已接入）
  Dn42Daemon.Daemon         Native AOT 控制台守护进程 + Kestrel HTTP API + CLI
  Dn42Daemon.Frontend       Avalonia 桌面应用
tests/                      xunit v3 测试项目（Core / Security / Daemon / Frontend）
refs/                       旧版 Bird 配置基线，用于导入迁移（不再由服务端拉取）
deploy/                     systemd unit、安装/卸载脚本
scripts/                    AOT / 桌面端发布脚本、冒烟测试
docs/                       架构、协议、安全、配置、运维、迁移、ADR
```

---

## 关键设计决策

- **后端 Native AOT**：`Microsoft.NET.Sdk.Web` + `CreateSlimBuilder` + 自定义 Router + 源生成 JSON，无反射、无运行时 JIT；守护进程依赖图内**不含 BouncyCastle**。
- **密码学交给系统工具**：守护进程用专用 `GNUPGHOME` 的 `gpg` 做 OpenPGP，用 `ssh-keygen -Y` 做 SSH 签名验证；桌面端用 BouncyCastle。
- **会话不依赖 TLS**：默认只监听 `http://127.0.0.1:8787`，通过 SSH 隧道或显式 `allowedCidrs` 暴露；`/v1` 请求带 `X-Dn42-Client: desktop`，握手后请求体用 AES-256-GCM 信封加密并校验严格计数器。
- **Bird 配置由块生成**：全局块 + 节点块，每块是带 `order` 的顶层 Bird 片段；节点块可替换/禁用全局块；守护进程生成 **include-only** 的 `bird.conf`，块文件写入 `/etc/bird/blocks/global|nodes/<node>/`。
- **旧配置可迁移**：`refs/bird.conf` 的 include 展开为全局块，`static.conf` 的嵌套 include 变成节点 `protocol static` 块，`suspended_routes_custom.json` 变成资产。
- **网络改动可回滚**：物理接口变更使用 commit-confirm（默认 120s）；Bird 文件失败后需从 generation 快照手工恢复。

---

## 安全警告

- 守护进程以 **root** 运行并可修改 Bird 配置与网络接口，请只在受控节点上部署。
- HTTP API **不是 TLS**。默认仅监听回环地址；如需远程访问，优先 `ssh -L` 隧道，其次显式 `allowedCidrs` + 防火墙，切勿直接暴露到公网。
- 私钥、WireGuard 预共享密钥、会话密钥均在节点本地或内存中处理；`/var/lib/dn42-daemon/secrets` 权限为 `0700/0600`。不要把它们提交到 Git。
- 首次信任必须**带外核对**节点 PGP 指纹（`/v1/identity`），否则无法防御中间人。
- 当前会话协议**不提供前向保密**，密钥泄露可解密历史抓包。详见 `docs/security.md`。

---

## 从旧方案迁移

旧方案是每台节点上的 `update_conf_core.sh` 用 `wget` 从 `https://delivery.leziblog.dn42/bird/...` 拉取配置后用 `mv` 覆盖 `/etc/bird`，再 `birdc c`。新方案把同一份 `refs/` 基线导入为项目块，由守护进程按 generation 生成并保留快照。

迁移步骤、验证清单与回滚方式见 **[docs/migration.md](docs/migration.md)**。迁移期间请先停用旧 updater（cron/systemd timer），避免两套写入互相覆盖。

---

## 文档索引

| 文档 | 内容 |
| --- | --- |
| [docs/architecture.md](docs/architecture.md) | 组件、数据流、应用流水线、Bird 生成、AOT 约束、状态布局 |
| [docs/bird-blocks.md](docs/bird-blocks.md) | 块模型、合并算法、节点替换/禁用、生成的 `bird.conf`、迁移规则 |
| [docs/protocol.md](docs/protocol.md) | 握手规范字符串、密钥派生、AES-GCM 信封、端点、错误码、信任引导 |
| [docs/security.md](docs/security.md) | 威胁模型、密钥生命周期、指纹固定、HTTP 暴露面、加固清单 |
| [docs/configuration.md](docs/configuration.md) | `daemon.json`、项目布局、`node.json`、`blocks.json`、Manifest |
| [docs/operations.md](docs/operations.md) | 安装/升级/卸载、首启、信任、推送/确认/回滚、恢复、排障 |
| [docs/migration.md](docs/migration.md) | `refs/` 与 wget updater 的迁移对照、验证与回滚 |
| [docs/limitations.md](docs/limitations.md) | 当前限制与待办（实现中/后续） |
| [docs/adr/](docs/adr/) | 架构决策记录 001–006（006：多网络持久化后端） |

部署材料：[deploy/systemd/dn42-daemon.service](deploy/systemd/dn42-daemon.service)、[deploy/install.sh](deploy/install.sh)、[deploy/uninstall.sh](deploy/uninstall.sh)。

---

## 许可

仓库尚未附带许可证文件；在补充许可证前请勿对外分发二进制。
