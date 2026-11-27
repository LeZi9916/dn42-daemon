# dn42-daemon

dn42 多节点 Bird 配置与网络资源管理守护进程。用一个集中的桌面客户端管理多台 Linux 节点的 Bird 配置块、隧道与接口，由节点上的守护进程（Native AOT）落地并自动重载 Bird。

> 管理 API 使用 SSH。桌面端内嵌 SSH.NET，Linux 节点使用 OpenSSH。支持 BIRD 配置预览与推送、接口和隧道管理、代次回滚、周期对账和哈希链审计。

---

## 快速开始

### 环境要求

| 用途 | 要求 |
| --- | --- |
| 构建 | .NET SDK **10.0.401**（见 `global.json`），Windows 10/11 或 Linux |
| 守护进程运行 | Linux（systemd），root（接口管理另需 `CAP_NET_ADMIN`） |
| 运行时依赖 | OpenSSH `sshd`、`bird`/`birdc`、`ip`（远端审计锚定启用时另需 `gpg`），可选 `wg`、`ifupdown`；原生后端另需 `networkctl`（systemd-networkd）、`netplan` 或 `nmcli`（NetworkManager） |
| 桌面客户端 | Windows / Linux 桌面，Avalonia 12.1.4 |

Linux Native AOT 必须在 **Linux** 上发布，Windows 无法交叉编译 Linux 目标（详见 `docs/architecture.md`）。

### 本地构建与运行

```bash
dotnet restore Dn42Daemon.sln
dotnet build Dn42Daemon.sln -c Release
```

节点的安装、专用 SSH 账号、主机密钥核验和角色配置见 [运维手册](docs/operations.md#25-ssh-访问配置)。守护进程在 Linux 上通过 Unix socket 提供 API。桌面客户端直接通过内嵌 SSH 库连接，首次连接前在本机配置该节点的 SSH 主机、端口、用户、凭据和已核验的主机指纹。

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

### Linux 集成验证

在 Linux 上使用真实 OpenSSH 连接检查管理员和只读账号的权限、SSH 公钥撤销、Unix socket 权限和操作断线恢复。WSL 的运行目录应位于 Linux 文件系统，避免把 Unix socket 放在 `/mnt/c`。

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
│ 客户端（Avalonia 桌面端，SSH.NET）             │
│   项目/块/Peer/变量编辑 · 网络资源（接口/隧道/密钥）        │
│   推送（plan/validate/apply/确认）· 运行状态（路由/命令）   │
│   审计与代次回滚 · 安全与诊断（信任/doctor/生效配置）       │
└───────────────┬────────────────────────────────────────────┘
                │ SSH（桌面端 SSH.NET，节点 OpenSSH）
                │ 固定命令转发 HTTP/1.1 至 Unix socket
┌───────────────▼────────────────────────────────────────────┐
│ 节点守护进程 dn42-daemon（Native AOT，Kestrel，自定义 Router）│
│  ├─ Contracts：DTO / Manifest / Bird 块模型 / 源生成 JSON    │
│  ├─ Core：块合并·生成·校验·重载，规划，接口/隧道，状态与审计 │
│  ├─ Security：可选的 GnuPG 审计签名与 WireGuard 密钥工具     │
│  └─ Daemon：Unix socket 授权、/v2 API、apply 与本地恢复      │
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
桌面端编辑项目 → POST /v2/plan → POST /v2/validate → POST /v2/apply
→ 写 blobs/generation → 接口/隧道 → 落盘 Bird 文件 → birdc configure
→ 若接口变更需确认：/v2/apply/confirm（或超时回滚）→ 记录 generation / audit
```

---

## 仓库结构

```
src/
  Dn42Daemon.Contracts      DTO、Manifest、Bird 块模型、JSON 源生成、校验
  Dn42Daemon.Core           Bird 块合并/生成、旧 refs 导入、项目库、状态库、进程执行
  Dn42Daemon.Security       可选的 GnuPG 审计签名与 WireGuard 密钥工具
  Dn42Daemon.Client         SSH.NET 通道与 HTTP/JSON 客户端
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
- **SSH 管理通道**：节点由系统 OpenSSH 接管 SSH 登录。守护进程只绑定管理 Unix socket，基于内核对端 UID 授予 Admin 或 ReadOnly。公钥和角色由节点运维管理。

- **Bird 配置由块生成**：全局块 + 节点块，每块是带 `order` 的顶层 Bird 片段；节点块可替换/禁用全局块；守护进程生成 **include-only** 的 `bird.conf`，块文件写入 `/etc/bird/blocks/global|nodes/<node>/`。
- **旧配置可迁移**：`refs/bird.conf` 的 include 展开为全局块，`static.conf` 的嵌套 include 变成节点 `protocol static` 块，`suspended_routes_custom.json` 变成资产。
- **网络改动可回滚**：物理接口变更使用 commit-confirm（默认 120s）；Bird 文件失败后需从 generation 快照手工恢复。

---

## 安全警告

- 守护进程以 **root** 运行并可修改 Bird 配置与网络接口，请只在受控节点上部署。
- 首次连接前应带外核对 SSH 主机密钥 SHA-256 指纹。按 [安全说明](docs/security.md) 配置专用账号和撤销流程。
- 私钥、WireGuard 预共享密钥及本地状态只在其授权范围内保存。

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
