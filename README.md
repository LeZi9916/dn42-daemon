# dn42-daemon

dn42 多节点 Bird 配置与网络资源管理守护进程。用一个集中的桌面客户端管理多台 Linux 节点的 Bird 配置块、隧道与接口，由节点上的守护进程（Native AOT）落地并自动重载 Bird。

> 管理 API 使用 SSH。桌面端内嵌 SSH.NET，Linux 节点使用 OpenSSH。支持 BIRD 配置预览与推送、接口和隧道管理、代次回滚、周期对账和哈希链审计。

---

## 快速开始

### 环境要求

| 用途 | 要求 |
| --- | --- |
| 构建 | .NET SDK **11.0.100**（见 `global.json`），Windows 10/11 或 Linux |
| 守护进程运行 | Linux（systemd 或 Alpine OpenRC），root（接口管理另需 `CAP_NET_ADMIN`） |
| 运行时依赖 | OpenSSH `sshd`、`bird`/`birdc`、`ip`（远端审计锚定启用时另需 `gpg`），可选 `wg`、`ifupdown`；原生后端另需 `networkctl`（systemd-networkd）、`netplan` 或 `nmcli`（NetworkManager） |
| 桌面客户端 | Windows / Linux 桌面，Avalonia 12.1.4 |

Linux Native AOT 必须在 **Linux** 上发布，Windows 无法交叉编译 Linux 目标（详见 `docs/architecture.md`）。

### 本地构建与运行

```bash
dotnet restore Dn42Daemon.sln
dotnet build Dn42Daemon.sln -c Release
```

节点的安装、专用 SSH 账号、主机密钥核验和角色配置见 [运维手册](docs/operations.md#25-ssh-访问配置)。守护进程在 Linux 上通过 Unix socket 提供 API。桌面客户端直接通过内嵌 SSH 库连接，首次连接前，在「节点集群」选中节点，打开「编辑节点」的「SSH 连接」页签，保存 SSH 主机、端口、用户、凭据和已核验的主机指纹。使用加密私钥时，连接或测试会提示输入口令。

```powershell
dotnet run --project src/Dn42Daemon.Frontend -c Release
```

### 测试

CI 使用 `dotnet test`。在受限 Windows 沙箱中 VSTest 主机可能被拦截，此时直接运行测试可执行文件（xunit v3 每个测试项目本身是 `Exe`）：

```powershell
dotnet build Dn42Daemon.sln -c Release
.\tests\Dn42Daemon.Core.Tests\bin\Release\net11.0\Dn42Daemon.Core.Tests.exe
.\tests\Dn42Daemon.Security.Tests\bin\Release\net11.0\Dn42Daemon.Security.Tests.exe
.\tests\Dn42Daemon.Daemon.Tests\bin\Release\net11.0\Dn42Daemon.Daemon.Tests.exe
.\tests\Dn42Daemon.Frontend.Tests\bin\Release\net11.0\Dn42Daemon.Frontend.Tests.exe
```

```bash
# Linux
./tests/Dn42Daemon.Core.Tests/bin/Release/net11.0/Dn42Daemon.Core.Tests
```

### Linux 集成验证

在 Linux 上使用真实 OpenSSH 连接检查管理员和只读账号的权限、SSH 公钥撤销、Unix socket 权限和操作断线恢复。WSL 的运行目录应位于 Linux 文件系统，避免把 Unix socket 放在 `/mnt/c`。

### Linux 内存长测

在装有 BIRD 2 和 OpenSSH 的隔离 Linux VM 上，依次测试同一 RID 的两份 Native AOT 产物：

```bash
sudo python3 tests/daemon-memory-soak.py --baseline /tmp/baseline/dn42-daemon \
  --optimized /tmp/optimized/dn42-daemon --output /tmp/dn42-memory-results --gc-comparison
```

每份产物默认运行 8 小时，生成请求与内存采样 CSV、统计摘要和 PSS 时序图。`--gc-comparison` 追加两组较短的 GC 对照。

### 发布 AOT / 桌面端

```bash
# Linux AOT (must run on Linux; requires clang and zlib headers)
bash scripts/publish-aot.sh --runtime linux-x64

# 在 Alpine/musl 上发布（ARM64 使用 linux-musl-arm64）
bash scripts/publish-aot.sh --runtime linux-musl-x64

# Outputs: artifacts/aot/linux-x64/dn42-daemon and artifacts/dn42-daemon-<rid>.tar.gz
```

Alpine 节点的依赖、BIRD 配置路径和 OpenRC 服务用法见 [Alpine 部署](docs/operations.md#26-alpine-linuxopenrc)。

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
- 开发时可直接 `dotnet run --project src/Dn42Daemon.Frontend`；需要 .NET 11 Desktop Runtime（或用 self-contained 目录版）。
- 若仍无窗口，请查看 Windows 事件查看器 `.NET Runtime`/`Application Error`，或临时设置 `DOTNET_DbgEnableMiniDump=1` 收集转储。

---

## 守护进程功能与使用

守护进程负责把桌面端推送的期望状态落成 BIRD 配置、接口与隧道，并承担对账、代次快照、审计与只读查询。它只绑定 Unix socket，**没有 TCP 管理端口**，所有远程操作都经由节点 OpenSSH 的固定命令。

| 功能 | 入口 | 说明 |
| --- | --- | --- |
| 初始化与自检 | `init`、`doctor`、`version` | 生成 `daemon.json` 与存储布局；检查路径、后端与依赖 |
| SSH 访问控制 | `sshAccess.principals`、`access-reload` | 内核 UID → 账号 → `Admin`/`ReadOnly`，逐请求复核 |
| BIRD 配置下发 | `/v2/plan`、`/v2/validate`、`/v2/apply` | 块合并、依赖排序与 include 展开 → 生成单文件 `bird.conf` → `bird -p` → 落盘 → `birdc configure` |
| 接口与隧道 | `/v2/apply`、`/v2/network/state` | physical/dummy/anycast 接口，WireGuard/GRE/IPIP 隧道，commit-confirm |
| 周期对账 | 后台 `ReconcileService`、`/v2/reconcile` | 修复被手工改动或丢失的托管文件，补齐 autostart 资源 |
| 代次与回滚 | `/v2/generations/*`、`/v2/files` | 每次 apply 生成快照，可按代次重新应用 |
| 审计 | `/v2/audit`、后台审计锚定 | 哈希链审计日志，可选远端签名锚点 |
| BIRD Looking Glass | `/v2/bird/*` | 定时快照（状态/协议）+ 实时路由、接口、内存查询 |
| 运维诊断 | `/v2/diagnostics`、`/v2/daemon/config` | 与 `doctor` 等价的远端检查，只输出路径与开关 |
| 本地控制 | `/run/dn42-daemon/control.sock` | root 专用：`status`、`access-reload`、`confirm`、`rollback` |

### 命令行

```bash
# 生成配置与存储目录（配置已存在时不会覆盖，需 --force）
sudo dn42-daemon init --node-name ca1 \
  --config /etc/dn42-daemon/daemon.json \
  --storage /var/lib/dn42-daemon

# 自检：配置可解析、存储与 Bird 根存在、后端依赖可用
sudo dn42-daemon doctor --config /etc/dn42-daemon/daemon.json

# 前台运行（systemd 和 OpenRC 服务使用同一命令）
sudo dn42-daemon run --config /etc/dn42-daemon/daemon.json

# 本次启动覆盖网络后端（不修改 daemon.json）
sudo dn42-daemon run --config /etc/dn42-daemon/daemon.json --network-backend systemd-networkd

# 本地运维：读取已应用状态、确认/回滚待确认操作、热加载 SSH 授权
sudo dn42-daemon status --config /etc/dn42-daemon/daemon.json
sudo dn42-daemon confirm --operation 8f14e45fceea167a5a36dedd4bea2543
sudo dn42-daemon rollback --operation 8f14e45fceea167a5a36dedd4bea2543
sudo dn42-daemon access-reload --config /etc/dn42-daemon/daemon.json
```

| 命令 | 作用 | 选项 |
| --- | --- | --- |
| `run` | 启动 API、后台对账、Looking Glass 与审计锚定，直到 SIGINT/SIGTERM | `--config`、`--network-backend` |
| `init` | 创建 UTF-8 配置（`0600`）与 `generations/`、`blobs/`、`secrets/`；初始 SSH 账号列表为空 | `--node-name`（必填）、`--config`、`--storage`、`--force` |
| `doctor` | 检查配置、路径与所选后端依赖；只报告，不修改节点 | `--config`、`--network-backend` |
| `version` | 打印版本号 | — |
| `status` | 通过控制 socket 读取 `state.json`（无状态时输出 `No applied state.`） | `--config` |
| `confirm` / `rollback` | 确认或补偿一个待确认操作 | `--operation <id>`、`--config` |
| `access-reload` | 重新读取 `daemon.json` 的 `sshAccess.principals` 并替换生效策略 | `--config` |
| `ssh-stdio` | OpenSSH 强制命令内部使用的桥接，不接受手工调用 | — |
| `help` / `--help` / `-h` | 打印用法 | — |

`--config` 默认 `/etc/dn42-daemon/daemon.json`；所有命令都按该文件定位存储与运行时目录。退出码：`0` 成功、`1` 运行时失败、`2` 用法错误、`3` 未找到、`4` 命令未实现、`5` 冲突（例如 `init` 未加 `--force`）。

### SSH 访问与角色

- daemon 绑定 `/run/dn42-daemon-ssh/api.sock`（root 所有，组 `dn42-ssh`）。只有节点 OpenSSH 的强制命令 `dn42-api-v2` → `dn42-daemon ssh-stdio` 能接入；桥接会先确认对端 socket 属于 root，再转发 HTTP/1.1 字节流。
- `sshAccess.principals` 把登录 UID 映射为账号与角色：`Admin` 可写，`ReadOnly` 只能读。请求头或 JSON 字段无法指定账号或角色；队列中的写操作在进入执行前会用**当前**策略再核对一次。
- 只改账号映射时执行 `access-reload` 即可生效，无需重启。撤销账号、换钥与主机密钥核验的完整流程见 [运维手册 §2.5](docs/operations.md#25-ssh-访问配置)。
- 未登记的 UID 一律返回 `403 access_denied`；`ReadOnly` 账号调用写端点返回 `403 forbidden`。

```bash
# 用固定命令手工发送一个只读请求（需已授权的 SSH 账号）
printf 'GET /v2/health HTTP/1.1\r\nHost: dn42.local\r\nConnection: close\r\n\r\n' \
  | ssh -T dn42-alice@node.example dn42-api-v2
```

#### 添加受信任的 SSH 公钥与角色

信任链分三层：`sshd` 校验公钥 → `dn42-ssh` 组与策略片段把该账号限制为固定命令 → daemon 用内核 `SO_PEERCRED` 得到的 UID 查 `sshAccess.principals` 取得角色。**daemon 不读取公钥**，公钥与角色的关联点就是账号的 UID。

以新增一个 Admin 账号 `dn42-alice` 为例（root 执行）：

```bash
# 1) 专用非 root 账号：可执行固定命令的 shell，home 由 root 持有且账号不可写
sudo getent group dn42-ssh >/dev/null || sudo groupadd --system dn42-ssh
sudo useradd --system --create-home --home-dir /var/lib/dn42-ssh/dn42-alice \
  --shell /bin/sh --user-group dn42-alice
sudo chown root:root /var/lib/dn42-ssh/dn42-alice
sudo chmod 0755 /var/lib/dn42-ssh/dn42-alice
sudo usermod -aG dn42-ssh dn42-alice
# 不要设置密码，也不要加入 sudo/wheel

# 2) 只放公钥；目录与文件都由 root 持有
sudo install -d -m 0755 -o root -g root /etc/ssh/dn42-authorized-keys
printf '%s\n' 'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAA... alice@laptop' \
  | sudo tee -a /etc/ssh/dn42-authorized-keys/dn42-alice >/dev/null
sudo chown root:root /etc/ssh/dn42-authorized-keys/dn42-alice
sudo chmod 0644 /etc/ssh/dn42-authorized-keys/dn42-alice
ssh-keygen -lf /etc/ssh/dn42-authorized-keys/dn42-alice   # 与持有者核对指纹

# 3) 启用安装包提供的策略片段（必须在 sshd 全局设置之后）
echo 'Include /usr/local/share/dn42-daemon/sshd_config.conf' \
  | sudo tee -a /etc/ssh/sshd_config

# 4) 先核对生效策略，再重载 sshd
sudo sshd -t
sudo /usr/local/share/dn42-daemon/check-sshd-policy \
  dn42-alice client.example 192.0.2.33 192.0.2.10 22
sudo systemctl reload sshd
```

`check-sshd-policy` 会确认：账号非 root 且属于 `dn42-ssh`、`ForceCommand` 为 `/usr/local/bin/dn42-daemon ssh-stdio`、仅公钥认证、`AuthorizedKeysFile` 为 `/etc/ssh/dn42-authorized-keys/%u`、禁用转发/TTY/用户脚本，并拒绝会改变进程行为的环境继承（脚本用 `python3` 解析 `sshd -T` 输出）。若发行版把 `sshd_config.d/*.conf` 放在配置末尾，也可把片段复制到该目录；但不要两种方式同时启用。

```bash
# 5) 在 daemon 侧登记 UID 与角色
getent passwd dn42-alice          # 取真实 UID，例如 1101
sudoedit /etc/dn42-daemon/daemon.json
```

```json
{
  "schemaVersion": 2,
  "nodeName": "ca1",
  "sshAccess": {
    "principals": [
      { "uid": 1101, "account": "dn42-alice", "role": "Admin" },
      { "uid": 1102, "account": "dn42-monitor", "role": "ReadOnly" }
    ]
  }
}
```

`role` 区分大小写，只能是 `Admin` 或 `ReadOnly`；UID 不能为 0，且必须与账号真实 UID 一致（加载与重载时用 `getpwnam` 核对，不一致会拒绝）；UID 与账号名都不可重复，最多 256 条；账号名限小写字母、数字、`_`、`-`。

```bash
# 6) 热加载并验证角色
sudo dn42-daemon access-reload --config /etc/dn42-daemon/daemon.json
printf 'GET /v2/info HTTP/1.1\r\nHost: dn42.local\r\nConnection: close\r\n\r\n' \
  | ssh -T dn42-alice@node.example dn42-api-v2
```

返回的 `role` 应为 `Admin`。`access-reload` 替换的是**整份策略**：被删除或改角色的账号，其已建立的 API 连接会被立即断开，无需重启 daemon。

- 改角色：编辑 `sshAccess.principals` → `access-reload`。
- 撤销：先从 `sshAccess.principals` 删除 UID → `access-reload`（断开该账号的 API 连接）→ 删除 `/etc/ssh/dn42-authorized-keys/<账号>` → 终止该账号残留的 SSH 登录。
- 换钥：同一账号可直接替换授权文件里的公钥行；若新凭据需要独立撤销，则为它分配**新的专用 UID**，登记后再下线旧 UID 与旧公钥。

### 管理 API

| 路径（`/v2` 下） | 角色 | 用途 |
| --- | --- | --- |
| `GET /health`、`GET /info` | ReadOnly、Admin | 健康状态与节点身份（`nodeName`、版本、协议版本、`actor`、`role`） |
| `POST /state`、`POST /status` | ReadOnly、Admin | 已应用状态、BIRD 漂移项、上次对账时间与 pending |
| `POST /plan` | ReadOnly、Admin | 计算差异，不写盘 |
| `POST /validate` | Admin | `bird -p` 语法预检 |
| `POST /apply` | Admin | 执行变更并生成代次 |
| `POST /apply/confirm`、`POST /apply/rollback` | Admin | 确认或补偿待确认操作 |
| `POST /operations/get` | 本人操作、Admin 可查全部 | 按 `operationId` 查询结果（断线重连后使用） |
| `POST /reconcile` | Admin | 立即对账 |
| `POST /files` | ReadOnly、Admin | 按 SHA-256 取回块/资产内容 |
| `POST /generations/list`、`POST /generations/get` | ReadOnly、Admin | 代次目录与单个代次描述 |
| `POST /generations/rollback` | Admin | 以历史代次重新应用，产生新代次 |
| `POST /audit` | Admin | 审计条目与哈希链校验结果 |
| `POST /history` | ReadOnly、Admin | 分页操作历史 |
| `POST /bird/config` | ReadOnly、Admin | 当前代次的 `bird.conf` 及 SHA-256。内嵌节点本机输入时，文本位置显示说明 |
| `POST /network/state` | ReadOnly、Admin | 接口与隧道实况 |
| `POST /bird/status`、`/bird/protocols`、`/bird/routes`、`/bird/raw` | ReadOnly、Admin | BIRD Looking Glass |
| `POST /diagnostics` | Admin | 节点诊断检查 |
| `POST /daemon/config` | Admin | 生效配置视图（路径、开关、限值，不含密钥） |

约定：

- 除两个 GET 端点外均为 `POST` + JSON，空请求体传 `{}`；未知路径与已废弃的 `/v1` 返回 `404 not_found`，未实现的端点返回 `501 not_implemented`。
- `X-Dn42-Request-Id` 接受 32 位小写 GUID，合法时原样回显，否则由 daemon 生成；错误体为 `{ "code", "message", "requestId" }`。
- 限流：每账号 4 个并发 + 120 请求/分钟，全节点 32 个并发；超限返回 `429 rate_limited` 且带 `Retry-After: 60`。
- 请求体默认上限 8 MiB（`security.maxBodyBytes`），读取超时 30 秒；超限为 `413 body_too_large`，超时为 `408 body_timeout`。
- 响应统一 `Cache-Control: no-store` 与 `Connection: close`。

### 配置下发（plan / validate / apply）

```text
POST /v2/state                  → currentGeneration、drift、pending
POST /v2/plan      {manifest}   → 只读差异（ReadOnly 账号也可调用）
POST /v2/validate  {manifest}   → bird -p 预检（Admin）
POST /v2/apply     {manifest, operationId} → 落盘并生成代次
POST /v2/apply/confirm {operationId}       → 若上一步返回 AwaitingConfirmation
```

- `baseGeneration` 必须等于节点当前代次，否则返回 `409 generation_conflict`；重新拉取 `/v2/state` 后再重算 manifest。
- 块/资产内容随 `blobs`（`sha256 → base64`）提交；缺失返回 `400 missing_blob`，也可先用 `/v2/files` 按哈希取回已有内容。
- `secretValues` 只在 `/v2/apply` 被接受，`/plan`、`/validate` 携带会被 `422 invalid_manifest` 拒绝。隧道引用的 secret 若既未声明也未存储在节点，返回 `422 missing_secret`，此时接口尚未改动。
- 执行顺序：校验 → 写 secrets → 接口 → 隧道 → 写单文件 `bird.conf` 和运行时资产 → 在部署内容变化时 `birdc configure` → 写代次快照、`state.json`、`history.jsonl` 与审计条目。
- 内容与当前代次一致时 `changed=false`，不产生新代次；重复 apply 相同内容是幂等的。
- `operationId` 是写操作的幂等键（32 位小写 GUID）。同账号、相同内容重复提交返回已记录的结果；同 ID 不同内容返回 `409 operation_conflict`。连接中断后用 `/v2/operations/get` 查询原 ID，不要重发。持久回执预算耗尽时新写入返回 `503 operation_journal_full`，既有 ID 的查询与去重仍然可用。
- 涉及接口的变更会进入待确认窗口（见下节），此时返回 `AwaitingConfirmation`；窗口内确认，超时自动补偿。
- 中途失败按 before-image 逆序恢复接口、隧道、密钥与 BIRD 文件。补偿本身失败时操作进入 `RecoveryRequired`，daemon 暂停新的写入与自动对账，需 root 现场核对后用 `dn42-daemon rollback --operation <id>` 重试（见 [运维手册 §5.5](docs/operations.md#55-待确认窗口卡住)）。

### 接口与隧道

- 期望状态在桌面端编辑，随 manifest 的 `resources` 下发。物理接口只做增量操作（额外地址、MTU、up/down），不重写整个网络配置；Dummy/Anycast 等虚拟接口写所选后端的原生片段。
- 隧道支持 WireGuard（peer 的公钥、endpoint、allowed IPs、keepalive、PSK 引用）、GRE 与 IPIP。节点把私钥和 PSK 保存在 `<storage>/secrets/<id>`。预检清单只携带密钥描述符与 SHA-256，节点不会回显已有的值。
- commit-confirm：接口变更在 apply 后进入待确认窗口，长度为 `network.commitConfirmSeconds`（默认 120 秒，范围 1–3600），可用 manifest 的 `options.commitConfirmSeconds` 单次覆盖。窗口内用 `/v2/apply/confirm` 提交；`/v2/apply/rollback` 或超时执行逆序补偿。窗口未结束时新写入返回 `409 pending_confirmation`。
- 持久化后端由 `network.backend` 选择：`ifupdown`（默认）、`systemd-networkd`、`netplan`、`networkmanager`、`runtime-only`；`runtime-only` 只改运行态，开机后由 daemon 从已应用代次恢复 `autoStart` 资源。切换后端后，重启、一次对账或下一次 apply 会让新后端重写托管文件，诊断项 `network.inactiveFiles` 会列出其他后端遗留的托管文件。
- `/v2/network/state` 返回节点的设备接口、已声明但缺失的接口及已声明隧道的实况。桌面端带 `X-Dn42-Network-Details: 1` 请求扩展字段，同时发现未受管的 WireGuard、GRE 和 IPIP 隧道。BIRD 文件层面的差异出现在 `/v2/state` 的 `drift` 中。
- 桌面端「网络资源」刷新后，可通过「详情」查看单条实况，或将单条及选中的多条资源导入项目。期望资源支持多选后批量启用、停用和移除。导入及批量操作更新项目草稿，按原流程保存和推送。
- 「网络资源」的密钥引用可按本地值是否设置筛选。「管理 WireGuard 密钥」显示当前节点的密钥和项目中尚未分配的预共享密钥，可按名称或 ID 搜索当前节点的目标隧道。在窗口中生成或导入密钥后，勾选目标并点击「应用到所选隧道」，再到「推送部署」使用单节点或批量推送。密钥及分配即时保存于项目的 `.dn42-secrets/wireguard.json`。
- 导入未受管的 WireGuard 隧道时会生成密钥引用，推送前可在项目密钥库导入并分配私钥和所需的预共享密钥。导入时会启用接管。首次推送核对节点实况与项目中的链路参数和密钥，匹配后将现有链路登记到新代次。推送失败或待确认操作回滚时，原有隧道继续运行，项目推送产生的节点状态和密钥变更按原流程恢复。参数不匹配时，刷新实况并核对项目配置后即可重试。

### 周期对账（reconcile）

- 启动时先恢复未完成操作，再补齐已应用代次中启用 `autoStart` 的接口和隧道，修复 BIRD 托管文件，最后启动 BIRD 服务。daemon 重启时保留已正常运行的接口、隧道和 BIRD；修复过的 BIRD 文件通过 `birdc configure` 加载。
- 单项网络配置失败会记入日志并跳过。WireGuard 自动配置有 10 秒的单隧道期限，DNS 恢复后由下一轮对账重试。周期为 `network.reconcileSeconds`（默认 60 秒，下限 5 秒）。
- 有 pending 确认或 `RecoveryRequired` 时暂缓自动对账与 BIRD 启动。BIRD 服务启动失败也会记录日志并由后续对账重试，管理 API 仍可启动。
- Admin 可用 `POST /v2/reconcile`（必须带 `operationId`）立即触发，结果写入操作记录与审计。
- 修复记为 `info`，无变化记为 `debug`，循环失败记为 `warning`；均可通过 `journalctl` 查看。

### 代次与回滚

- 每次内容有变化的 apply 生成一个代次。`<storage>/blobs/` 保存前端推送的原始块和资产，`<storage>/generations/<n>/` 保存当时的单文件 BIRD 配置、运行时资产及已捕获的节点输入，`state.json` 记录当前代次及资源信息。`storage.root` 默认是 `/var/lib/dn42-daemon`。
- 保留数量由 `storage.keepGenerations`（默认 10，≥1）控制；提交新代次后自动清理更旧的代次。
- `POST /v2/generations/list`（可选 `limit`）列出代次摘要；`POST /v2/generations/get {generation}` 返回单个代次描述，再配合 `/v2/files` 取回内容——桌面端「审计与代次」页正是这三步。
- `POST /v2/generations/rollback {generation, operationId}` 会把该代次的 BIRD 与资源重新 apply 一次，产生**新**代次，而不是删除中间代次；它同样受 `bird -p` 校验与确认窗口约束。
- 只撤销一次未确认的接口变更用 `/v2/apply/rollback`；BIRD 文件损坏时也可按 [运维手册 §5.2](docs/operations.md#52-bird-配置损坏) 手工从代次目录恢复。

### 审计与远端锚定

- 审计文件为 `<storage>/audit/audit-YYYYMM.jsonl`（`0600`，按月、只追加），每条包含 `timestamp`、`actor`、`authMethod`、`requestId`、`operationId`、`nodeName`、`action`、`baseGeneration`、`targetGeneration`、`changedFiles`、`changedResources`、`result`、`durationMilliseconds`、`errorCode`、`previousHash`、`hash`。
- 每条记录的 `hash` 是把 `previousHash` 计入的 SHA-256 链值。`POST /v2/audit {month, limit}` 返回条目与 `chainValid`/`chainLength`/`chainError`；手工修改单行会让链失效（root 仍可整体重写文件）。
- 启用 `auditAnchor.enabled` 后，daemon 按 `intervalSeconds` 用节点 PGP 密钥对链头做 detached signature，写 `<storage>/audit/anchors/anchor-*.json`，并以 HTTPS POST 到 `endpoint`；成功后写 `.sent` 标记，失败则保留并按 `maxPending` 重试。
- `POST /v2/history` 返回字段更少的 `history.jsonl`（`0600`）：`operationId`、`actor`、`action`、`timestamp`、`result`、`generation`、`summary`，支持 `offset`（0–10000）与 `limit`（1–200），有下一页时返回 `nextOffset`。
- 只有 `Admin` 能读取 `/v2/audit`；日志与审计的检查命令见 [运维手册 §6](docs/operations.md#6-日志与审计)。

### BIRD Looking Glass

- 后台采集器每 `bird.queryRefreshSeconds`（默认 15 秒，范围 5–60）从 `bird.querySocketPath`（默认 `/run/bird/bird.ctl`）读取 `show status` 与 `show protocols all`，两份数据作为一个快照整体发布，不会返回刷新到一半的协议表。
- 快照端点：`/v2/bird/status`、`/v2/bird/protocols`（可选 `protocolName`、`includeAll`），以及 `/v2/bird/raw` 的 `Status`、`Protocols`、`ProtocolsAll`、`ProtocolDetail`。
- 实时端点：`/v2/bird/routes`（`table`、可选 CIDR `prefix`、`limit` 1–1000，默认 200），以及 `/v2/bird/raw` 的 `Routes`、`RouteFor`、`Interfaces`、`Memory`。实时查询超时 5 秒、响应上限 1 MiB（截断时 `truncated: true`）；同一时刻只允许一个实时查询，占用中返回 `429 bird_query_busy`。
- 采集失败时最近一次成功快照仍可读，扩展响应标记 `stale: true`；启动时没有快照，或最新快照超过 5 分钟，返回 `503 bird_unavailable`。
- 只有带 `X-Dn42-Bird-Details: 1` 时才返回扩展字段（`sampledAt`、`stale`、BGP 邻居地址/ASN/状态），省略时保持旧版 JSON 形状。
- BIRD socket 不是默认路径时，在 `daemon.json` 设置 `bird.querySocketPath`，并先用 `sudo birdc -r -s /path/to/bird.ctl show status` 验证。

### 诊断与配置视图

- `POST /v2/diagnostics` 是远端版 `doctor`：检查存储与运行时目录、BIRD 根与 `bird`/`birdc`、所选网络后端的目录/unit/dispatcher、`ip`/`wg`/`sh` 等工具、SSH 授权（是否至少一个 `Admin`）、已应用代次与审计锚定配置。每项返回 `ok`/`warning`/`error` 与 `remedy`，不含任何密钥或秘密值。
- `POST /v2/daemon/config` 返回生效配置中的路径、开关与限值；带 `X-Dn42-Bird-Details: 1` 时额外返回 `birdQuerySocketPath` 与 `birdQueryRefreshSeconds`。
- 两者都要求 `Admin`，用于没有 shell 的情况下核对节点。

### 状态目录、运行时文件与日志

```text
/var/lib/dn42-daemon/            # storage.root（0700）
├─ state.json                    # 当前代次、块/资产、资源、drift、pending
├─ generations/<n>/              # 每次 apply 的 BIRD 文件快照
├─ blobs/<sha256>                # 内容寻址的块/资产
├─ secrets/<id>                  # WireGuard 私钥与 PSK（0600）
├─ history.jsonl                 # /v2/history 的数据源
├─ audit/audit-YYYYMM.jsonl      # 哈希链审计
├─ audit/anchors/                # 待发送/已发送的签名锚点
├─ apply-operations/             # 按 operationId 保存的写入回执
├─ apply-recovery.json           # 未完成操作的补偿记录
└─ gnupg/                        # 启用审计锚定时的 GNUPGHOME

/run/dn42-daemon/control.sock    # root 本地控制
/run/dn42-daemon-ssh/api.sock    # 管理 API（组 dn42-ssh）
```

- daemon 输出单行 UTC 日志。systemd 节点用 `journalctl -u dn42-daemon -f` 查看，OpenRC 节点用 `tail -f /var/log/dn42-daemon/daemon.log` 查看。
- 启动、策略热加载、对账修复、BIRD 快照可用/失败/过期、审计锚定失败都会带上下文输出；`logging.level` 目前尚未生效，级别过滤以 `journalctl -p` 为准。

### 常见错误

| 状态 / code | 含义 | 处理 |
| --- | --- | --- |
| `403 access_denied` | 账号未登记或已撤销 | 核对 `sshAccess.principals` 与 UID，执行 `access-reload` |
| `403 forbidden` | 只读账号调用了写端点 | 换成 `Admin` 账号 |
| `409 generation_conflict` | `baseGeneration` 过期 | 重新 `POST /v2/state` 后重算 manifest |
| `409 pending_confirmation` / `409 recovery_required` | 尚有未决操作 | 先 confirm 或 rollback；必要时按 §5.5 现场核对 |
| `409 operation_conflict` | `operationId` 被用于不同内容 | 换新 ID，或先查询原操作 |
| `422 validation_failed` | `bird -p` 未通过 | 修正块内容后重新 plan/apply |
| `422 missing_secret` | 隧道引用的密钥既未上传也不在节点 | 在桌面端密钥页补齐后重试 |
| `429 rate_limited` | 超出每账号限额 | 按 `Retry-After` 等待后重试 |
| `503 bird_unavailable` | BIRD 不可达或快照过期 | 检查 BIRD 服务与 `bird.querySocketPath` |
| `503 operation_journal_full` | 持久回执预算已满 | 用原 ID 查询既有结果；确认旧回执不再需要后再人工清理 |

完整错误码与协议细节见 [docs/protocol.md](docs/protocol.md)。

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
  生成单文件配置          state.json, generations  接口与隧道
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
deploy/                     systemd 和 OpenRC 服务、安装/卸载脚本
scripts/                    AOT / 桌面端发布脚本、冒烟测试
docs/                       架构、协议、安全、配置、运维、迁移、ADR
```

---

## 关键设计决策

- **后端 Native AOT**：`Microsoft.NET.Sdk.Web` + `CreateSlimBuilder` + 自定义 Router + 源生成 JSON，无反射、无运行时 JIT；守护进程依赖图内**不含 BouncyCastle**。
- **SSH 管理通道**：节点由系统 OpenSSH 接管 SSH 登录。守护进程只绑定管理 Unix socket，基于内核对端 UID 授予 Admin 或 ReadOnly。公钥和角色由节点运维管理。

- **Bird 配置由块生成**：全局块 + 节点块，每块是带 `order` 的顶层 Bird 片段；节点块可替换/禁用全局块；守护进程按引用排序并展开 include，将生效的配置写到单个 `/etc/bird/bird.conf`；原始块保存在状态目录。升级后再次推送即可切换到单文件布局。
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
| [docs/protocol.md](docs/protocol.md) | SSH 传输与固定命令、HTTP 约定、端点与角色、BIRD Looking Glass、错误与恢复 |
| [docs/security.md](docs/security.md) | 威胁模型、密钥生命周期、指纹固定、HTTP 暴露面、加固清单 |
| [docs/configuration.md](docs/configuration.md) | `daemon.json`、项目布局、`node.json`、`blocks.json`、Manifest |
| [docs/operations.md](docs/operations.md) | 安装/升级/卸载、首启、信任、推送/确认/回滚、恢复、排障 |
| [docs/migration.md](docs/migration.md) | `refs/` 与 wget updater 的迁移对照、验证与回滚 |
| [docs/limitations.md](docs/limitations.md) | 当前限制与待办（实现中/后续） |
| [docs/adr/](docs/adr/) | 架构决策记录 001–006（006：多网络持久化后端） |

部署材料：[systemd unit](deploy/systemd/dn42-daemon.service)、[OpenRC 服务](deploy/openrc/dn42-daemon)、[安装脚本](deploy/install.sh)、[卸载脚本](deploy/uninstall.sh)。

---

## 许可

仓库尚未附带许可证文件；在补充许可证前请勿对外分发二进制。
