# 运维手册

面向在 Linux 节点上部署、升级、排障 dn42-daemon 的运维人员。命令默认在节点上以 root 执行；涉及删除/覆盖的步骤都有明确的前置检查。

- 安装脚本：[deploy/install.sh](../deploy/install.sh)
- 卸载脚本：[deploy/uninstall.sh](../deploy/uninstall.sh)
- systemd unit：[deploy/systemd/dn42-daemon.service](../deploy/systemd/dn42-daemon.service)
- 冒烟测试：[scripts/smoke-test.sh](../scripts/smoke-test.sh)

> 功能状态：`init`（含节点身份生成）、`doctor`、`identity`、`trust`、`version`、`run` 与主要 `/v1` 端点（session/state/files/plan/validate/apply/confirm/rollback/reconcile/history/audit/bird/generations list|get|rollback/network/diagnostics/daemon config/trust）已实现；桌面端连接/推送/运行状态/网络资源/审计与代次/安全与诊断 UI、周期对账、哈希链审计、跨进程限流、失败锁定和多节点批量推送已接入。

---

## 1. 前置条件

| 项 | 要求 |
| --- | --- |
| 系统 | Linux + systemd（Debian/Ubuntu 优先；支持 ifupdown、systemd-networkd、netplan 或 NetworkManager 后端） |
| 权限 | root（需要写 `/etc/bird`、管理接口/Bird 重载） |
| 依赖 | `gpg`、`ssh-keygen`、`bird`/`birdc`、`ip`；按后端可选 `ifupdown`（`ifup`/`ifquery`）、`networkctl`、`netplan`、`nmcli`、`wg` |
| 目录 | `/etc/dn42-daemon`、`/var/lib/dn42-daemon`、`/etc/bird` |
| 端口 | 默认 `127.0.0.1:8787`（仅回环） |

检查依赖：

```bash
command -v gpg ssh-keygen bird birdc ip
bird --version
gpg --version | head -n 1
systemctl --version | head -n 1
```

---

## 2. 安装

### 2.1 获取二进制

在 Linux（或 CI）上构建：

```bash
bash scripts/publish-aot.sh --runtime linux-x64
# Outputs: artifacts/dn42-daemon-linux-x64.tar.gz
```

解包后得到 `dn42-daemon`、`systemd/dn42-daemon.service`、`install.sh`、`uninstall.sh`、`SHA256SUMS`。

### 2.2 运行安装脚本

```bash
sudo ./install.sh \
  --binary ./dn42-daemon \
  --node-name ca1
```

> 从 Windows 检出的仓库不会携带可执行位；如遇 `Permission denied`，先 `chmod +x install.sh uninstall.sh`，或用 `sudo bash ./install.sh ...`。

常用参数：

| 参数 | 默认 | 说明 |
| --- | --- | --- |
| `--binary <path>` | 必填 | AOT 二进制路径 |
| `--node-name <name>` | 必填 | 节点名（`^[a-z0-9][a-z0-9-]{0,31}$`） |
| `--config <path>` | `/etc/dn42-daemon/daemon.json` | 配置路径 |
| `--storage <dir>` | `/var/lib/dn42-daemon` | 状态目录 |
| `--listen <url>` | `http://127.0.0.1:8787` | 监听地址（仅 `http://`） |
| `--allowed-cidr <cidr>` | 回环 | 可重复；直连时必填 |
| `--backend <name>` | `ifupdown` | 接口后端：`ifupdown`/`systemd-networkd`/`netplan`/`networkmanager`/`runtime-only`；也可写 `--network-backend` |
| `--dry-run` | — | 只打印动作，不写文件 |

示例（SSH 隧道访问，不开端口）：

```bash
sudo ./install.sh --binary ./dn42-daemon --node-name ca1
```

示例（内网直连 + 来源限制）：

```bash
sudo ./install.sh --binary ./dn42-daemon --node-name ca1 \
  --listen http://10.42.0.10:8787 \
  --allowed-cidr 10.42.0.0/24 --allowed-cidr fd42::/64
```

脚本行为：

1. 检查 Linux/root/systemd 与依赖命令；
2. 创建配置目录、状态目录、`/usr/local/bin`；`/etc/bird` 缺失时创建（从不删除）；
3. 安装二进制到 `/usr/local/bin/dn42-daemon`（`0755`）；
4. 安装 unit 到 `/etc/systemd/system/dn42-daemon.service`，安装并启用物理持久化 unit `dn42-daemon-network-persist.service`；`--storage` 或 `--config` 非默认路径时写 drop-in；
5. NetworkManager 后端额外安装 `/etc/NetworkManager/dispatcher.d/90-dn42-daemon`；原生后端创建对应配置目录与 `/usr/local/lib/dn42-daemon`；
6. 配置不存在时执行 `dn42-daemon init --node-name ... --storage ...`；已存在则**不覆盖**（仅提示不一致）；
7. `systemctl daemon-reload`、`enable`，然后启动或重启；
8. 打印指纹与后续信任步骤；**不修改防火墙**。

> `--listen`/`--allowed-cidr`/`--backend` 只在**新生成**配置时写入。已有配置不会被脚本改写，请手工编辑 `daemon.json` 后重启（见 2.4）。

### 2.3 首次启动检查

```bash
systemctl status dn42-daemon --no-pager
journalctl -u dn42-daemon -n 50 --no-pager
sudo /usr/local/bin/dn42-daemon version
sudo /usr/local/bin/dn42-daemon doctor --config /etc/dn42-daemon/daemon.json
curl -fsS http://127.0.0.1:8787/v1/health
```

期望：

- `version` 输出版本号（如 `0.2.0`）；
- `doctor` 输出 `network backend: <name>`、可能的依赖 warning，以及 `doctor: basic configuration checks passed.`；
- `health` 返回 `{"status":"ok","version":"0.2.0"}`。

### 2.4 修改配置

```bash
sudoedit /etc/dn42-daemon/daemon.json
sudo /usr/local/bin/dn42-daemon doctor --config /etc/dn42-daemon/daemon.json
sudo systemctl restart dn42-daemon
```

常见修改：

- 直连监听：`listen` 改为 `http://<内网地址>:8787`，并设置 `allowedCidrs`；
- 改 Bird 根：`bird.root`（确保目录存在且属主正确）；
- 保留更少 generation：`storage.keepGenerations`（≥1）；
- 切换接口后端：`network.backend`，或用启动参数 `--network-backend` 覆盖。

### 2.4.1 切换网络后端

1. 确认目标后端依赖可用：
   - `systemd-networkd`：`networkctl --version`，systemd ≥ 248；
   - `netplan`：`netplan info`，netplan ≥ 0.107 且使用 networkd renderer；
   - `networkmanager`：`nmcli --version`。
   同时确认不会有两套网络管理方式争用同一接口（例如同时启用 ifupdown 与 NetworkManager）；daemon 只会清理自己托管头的文件。
2. 停止服务：`systemctl stop dn42-daemon`。
3. 修改 `daemon.json` 的 `network.backend`，或在 drop-in 的 `ExecStart=` 中追加 `--network-backend <name>`。
4. 启动服务：`systemctl start dn42-daemon`。启动时会用新后端重写当前 state 的持久化文件；没有 pending 确认时，会删除其他后端遗留的托管文件。
5. 检查：

```bash
sudo dn42-daemon doctor --config /etc/dn42-daemon/daemon.json
curl -fsS -H 'X-Dn42-Client: desktop' http://127.0.0.1:8787/v1/diagnostics
```

6. 如诊断仍有 `network.inactiveFiles`，推送一次当前项目或执行 `POST /v1/reconcile` 触发清理。
7. 重启节点验证配置生效；切换前建议在维护窗口执行，并保留 `ifupdown` 旧配置直至确认新后端正常。

> 切换后端不会删除 `/etc/systemd/network`、`/etc/netplan` 或 NetworkManager 连接目录中的**非托管**文件。`--purge` 卸载也不会自动删除网络片段，避免断网。

### 2.5 节点身份与信任（已实现）

`init` 会在专用 GNUPGHOME 中自动生成节点密钥（RSA-4096 签名主密钥 + RSA-4096 加密子密钥，5 年，空口令），并写出：

- `<storage>/identity/node.pub.asc`
- `<storage>/identity/node.fingerprint`

检查：

```bash
sudo dn42-daemon identity --config /etc/dn42-daemon/daemon.json
curl -fsS -H 'X-Dn42-Client: desktop' http://127.0.0.1:8787/v1/identity
```

若 `init` 时系统没有 `gpg`，会打印警告且不生成身份；安装 `gpg` 后重新执行 `init --force`（只覆盖配置，不会删除状态）即可复用/生成密钥。

登记客户端信任（身份前缀必须与协议一致）：

```bash
# OpenPGP 客户端：identity = pgp:<fingerprint>
sudo dn42-daemon trust add --type pgp --name laptop --role admin \
  --file client.pub.asc --config /etc/dn42-daemon/daemon.json

# SSH 客户端：identity = ssh:<principal>
sudo dn42-daemon trust add --type ssh --name alice --role readonly \
  --principal alice --file ~/.ssh/id_ed25519.pub \
  --config /etc/dn42-daemon/daemon.json

# 查看 / 移除
sudo dn42-daemon trust list --config /etc/dn42-daemon/daemon.json
sudo dn42-daemon trust remove --type pgp --identity pgp:<FINGERPRINT> \
  --config /etc/dn42-daemon/daemon.json
```

- PGP 公钥会自动导入 `<storage>/gnupg`。
- SSH 公钥保存在 `<storage>/trusted/ssh/`，指纹自动计算。
- 信任库版本变化会使现有会话失效，需要重新握手。
- `Admin` 端点：`apply`/`confirm`/`rollback`/`generations/rollback`/`reconcile`/`audit`/`diagnostics`/`daemon/config`/`trust/*`；`ReadOnly` 仍可调用 `plan`/`validate`/`state`/`history`/`bird/*` 等查询端点。

---

## 3. 日常操作

### 3.1 推送配置（守护进程 API 与桌面端均已接入）

守护进程侧的 `plan`/`validate`/`apply` 已可用；桌面端「节点集群 → 选择节点 → 连接 → 推送部署」已接入（MVP），节点清单行内和详情区都提供连接/断开按钮。仍可用 `Dn42Daemon.Client`（`DaemonClient`）编写自动化：

```
连接（握手）→ GET state（记录 baseGeneration）→ POST plan（审阅差异）
→ POST apply → 若进入待确认：在窗口内 POST apply/confirm，否则超时自动回滚
→ GET operations/get 或 GET history 查看结果
```

受保护端点必须使用加密信封，**不能**直接用 `curl` 调用：

```bash
# 只有这些明文端点可以用 curl
curl -fsS http://127.0.0.1:8787/v1/health
curl -fsS -H 'X-Dn42-Client: desktop' http://127.0.0.1:8787/v1/identity
```

计划/应用要点：

- manifest 的 `baseGeneration` 必须等于节点当前 generation，否则 409 `generation_conflict`；
- 块/资产内容必须随 `blobs` 提交；也可先用 `/v1/files` 按已有哈希拉取；
- apply 先做 `bird -p` 语法校验，再写接口/隧道/Bird 文件；
- 仅当 Bird 配置哈希变化时才执行 `birdc configure`；
- 若存在待确认的网络接口变更，apply 进入 `AwaitingConfirmation`，超时自动执行回滚命令。

### 3.1.1 桌面端网络资源页（接口 / 隧道 / 密钥）

页面分三段，**期望状态可离线编辑**，实况与对账需要连接：

1. **期望接口**：新增/编辑/移除 physical、dummy、anycast 接口，设置地址、MTU、up/down、autostart、adopt。保存只写入项目内存，点主窗口「保存项目」后落盘。
2. **期望隧道**：WireGuard/GRE/IPIP；WireGuard 编辑 peer（公钥、endpoint、allowed IPs、keepalive、PSK 引用），并可直接「生成密钥」——私钥写入本地密钥仓库，公钥显示出来供对端配置。
3. **密钥**：列出被隧道引用的 secret ID 及其状态（本地值与节点一致 / 待上传 / 仅节点有值 / 缺失）。选择条目后输入值即可写入本地仓库（值不回显）；缺失值的引用会让推送在生成清单阶段直接失败。
4. **实况 / 漂移与对账**：刷新后按 `ip`/`wg` 读数逐项对照（未创建、状态不一致、地址缺失、MTU 不一致、远端多余），并显示 `/v1/state` 的漂移明细与上次对账时间。Admin 可直接「立即对账」触发 `/v1/reconcile`。

### 3.1.2 桌面端审计与代次页

- **审计**：选择月份（`yyyyMM`）与条数，显示哈希链校验结果（`chainValid/chainLength/chainError`）、每条的时间/操作者/动作/结果/代次/变更数/哈希前缀。
- **代次**：列出保存的代次；选中后可「读取块内容」（先 `generations/get` 取描述符，再 `files` 拉取内容）或「以该代次重新应用」（Admin，等价于 `POST /v1/generations/rollback`，会生成新代次）。
- 运行状态页历史行的「查看代次」可直接跳到本页并选中对应代次。

### 3.1.3 桌面端安全与诊断页

- **会话身份**：`/v1/identity` 的节点名、daemon/API/协议版本、认证方式，以及「固定指纹 vs 握手指纹」是否一致；协议版本不一致时显示升级提示。
- **信任条目**：`/v1/trust/list` 展示 method/role/name/identity/fingerprint/添加时间；「添加」支持 PGP armor 公钥（节点 gpg 导入取指纹）或 SSH authorized key + principal；「删除」需要二次确认。
- **注意**：信任变更会提升信任库版本，**其他已建立的会话会在下一次请求时失效**（`trust_changed`），当前会话保持可用。
- **诊断与生效配置**：`/v1/diagnostics` 覆盖存储、Bird、网络后端、工具可用性、信任库、已应用状态与审计锚定；`/v1/daemon/config` 显示路径/开关/限值（不含任何密钥材料）。

### 3.2 确认与回滚

通过客户端（或未来桌面端）调用：

- 确认：`POST /v1/apply/confirm`，`{"operationId":"<id>"}`
- 取消/回滚待确认变更：`POST /v1/apply/rollback`，`{"operationId":"<id>"}`

语义（当前实现）：

- 只针对 **commit-confirm 保护的网络接口变更**：确认后清除 pending；回滚/超时执行接口 inverse 命令；
- **不会**把 Bird 块恢复到历史 generation；`rollback` 的 `generation` 字段未使用；
- 若回滚命令失败，操作可能标记为 `RollbackFailed`，需要人工处理（见第 5 节）。

历史 generation 的恢复仍是手工操作（见 5.2）。

### 3.3 查看状态

```bash
# 守护进程存活
curl -fsS http://127.0.0.1:8787/v1/health
curl -fsS -H 'X-Dn42-Client: desktop' http://127.0.0.1:8787/v1/identity

# Bird 实况（手工）
birdc show status
birdc show protocols
birdc show route count

# 生成的配置
head -n 20 /etc/bird/bird.conf
sha256sum /etc/bird/bird.conf
```

状态快照（`/v1/status`、`/v1/state`）与 Bird 查询端点需要会话；可使用 `DaemonClient` 或桌面端查看。

---

## 4. 升级与卸载

### 4.1 升级

```bash
# 1) Back up
sudo tar -C /var/lib/dn42-daemon -czf /root/dn42-state-$(date +%F).tgz .
sudo cp /usr/local/bin/dn42-daemon /usr/local/bin/dn42-daemon.bak

# 2) Stop the service
sudo systemctl stop dn42-daemon

# 3) Replace the binary (keep config and state)
sudo install -m 0755 ./dn42-daemon /usr/local/bin/dn42-daemon

# 4) Check and start
sudo /usr/local/bin/dn42-daemon doctor --config /etc/dn42-daemon/daemon.json
sudo systemctl start dn42-daemon
systemctl status dn42-daemon --no-pager
```

注意：

- AOT 二进制与 glibc 版本相关；跨发行版升级（如 Debian 11 → 12）应重新构建。
- 若 `daemon.json` 含新版本不认识的字段，会因严格反序列化而**启动失败**；按日志删除/修正字段。
- 升级后 `systemctl cat dn42-daemon` 确认 unit 未被旧版本覆盖。

回退：停服务 → 用 `dn42-daemon.bak` 覆盖 → 启动；若状态 schema 已升级，优先整体恢复备份的 `state/`。

### 4.2 卸载（保留数据）

```bash
sudo ./uninstall.sh
```

行为：停止并禁用服务、移除 unit 与二进制；**保留** `/etc/dn42-daemon`、`/var/lib/dn42-daemon`、`/etc/bird`。

### 4.3 彻底清理

```bash
# Remove config and state (not /etc/bird); requires a typed confirmation
sudo ./uninstall.sh --purge

# Remove only files generated by dn42-daemon (blocks/, assets/, bird.conf)
# Requires typed node name; legacy conf.d/, templates/, peers/ are kept
sudo ./uninstall.sh --purge-bird --node-name ca1
```

> `/etc/bird` 从不会被无条件删除。清理旧文件前先确认 `bird.conf` 不再 include 它们，并准备好回滚方案。

---

## 5. 故障恢复

### 5.1 守护进程无法启动

```bash
journalctl -u dn42-daemon -n 100 --no-pager
sudo /usr/local/bin/dn42-daemon doctor --config /etc/dn42-daemon/daemon.json
```

| 症状 | 处理 |
| --- | --- |
| `daemon.json was not found` | 检查路径与 `--config`；unit 中 `ExecStart` 参数 |
| `Unsupported daemon config schema version` | 配置来自新版本，回退或升级二进制 |
| `Non-loopback listen URLs require at least one allowed CIDR` | 补 `allowedCidrs` 或改回回环 |
| `Address already in use` | 端口被占用：`ss -ltnp | grep 8787` |
| `Storage root does not exist`（doctor） | `install -d -m 0700 /var/lib/dn42-daemon` |
| systemd `status=226/NAMESPACE` | 检查 `ReadWritePaths` 指向的目录是否存在；unit 用 `-` 前缀可容忍缺失 |

### 5.2 Bird 配置损坏

```bash
# 1) Syntax pre-check
bird -p -c /etc/bird/bird.conf

# 2) Inspect generated output and hashes
head -n 40 /etc/bird/bird.conf
sha256sum /etc/bird/bird.conf

# 3) Restore manually from the latest successful generation
ls -1 /var/lib/dn42-daemon/generations | tail
sudo cp -a /var/lib/dn42-daemon/generations/000041/bird/. /etc/bird/
sudo systemctl restart bird
sudo birdc configure
```

若 `birdc configure` 仍失败，回退到旧 `refs/` 基线（见 [migration.md](migration.md#6-回滚)）。

### 5.3 状态丢失或损坏

- `state.json` 损坏：守护进程加载状态会失败（无漂移对账兜底）。恢复顺序：
  1. 用备份覆盖 `state.json` 与 `generations/`；
  2. 无备份时，从桌面端重新推送（`plan` 会显示全量变更）；
  3. 最后手段：`rm` 掉 `state.json` 让守护进程按空状态启动（会失去历史与回滚点，慎用）。
- `blobs/` 缺失：`plan` 会报 `Missing blob`；桌面端重新推送内容即可（内容寻址，不冲突）。

### 5.4 身份/信任丢失

- `gnupg/` 丢失：从离线备份恢复；无备份则 `init --force` 重新生成身份（会生成新密钥），并让所有客户端重新核对指纹。
- 客户端密钥丢失：`dn42-daemon trust remove ...` 移除旧条目，再用新公钥 `trust add`（PGP/SSH 均可）。

### 5.5 待确认窗口卡住

- 守护进程启动时会读取 `state.json` 的 `Pending` 并恢复操作状态；超时逻辑由 `CommitConfirmManager` 的持久化记录决定。
- 人工处理：确认接口/Bird 是否为目标状态；若不确定，先确认 pending 是否已过期，再按 5.2 从上一 generation 恢复 Bird，并检查 `ip` 接口状态。
- 不要直接删除 `commit-confirm.json` 而不确认接口状态，否则超时回滚不会执行。

### 5.6 磁盘与保留策略

```bash
du -sh /var/lib/dn42-daemon/*
ls -1 /var/lib/dn42-daemon/generations | wc -l
```

- generation 保留由 `storage.keepGenerations` 控制；手工删除旧 generation 会破坏回滚，请通过 API/配置调整。
- `blobs/` 由 generation 引用决定是否可回收；不要手工清理，除非已备份全部 generation。

---

## 6. 日志与审计

### 6.1 服务日志

```bash
journalctl -u dn42-daemon -f
journalctl -u dn42-daemon --since "1 hour ago" -p warning
```

日志为单行控制台格式，UTC 时间戳：

```
2026-11-23T15:04:05.123Z info: Dn42Daemon.Daemon.Hosting.DaemonHost[1] dn42-daemon 0.2.0 starting for node ca1 with 1 listener(s)
```

> 具体前缀由 `AddSimpleConsole(SingleLine = true)` 决定，可能随 .NET 版本略有差异；`logging.level` 过滤目前尚未接入（实现中）。
systemd 侧：

```bash
systemctl show dn42-daemon -p LogsDirectory -p StateDirectory -p RuntimeDirectory
journalctl -u dn42-daemon -o json-pretty | jq -r 'select(.MESSAGE|test("error")) | .MESSAGE'
```

### 6.2 审计日志

位置：`/var/lib/dn42-daemon/audit/audit-YYYYMM.jsonl`（每行一个 `AuditEntry`）。

```bash
# Latest 20 entries
tail -n 20 /var/lib/dn42-daemon/audit/audit-$(date -u +%Y%m).jsonl | jq .

# Correlate by operation ID
jq -c 'select(.operationId=="<id>")' /var/lib/dn42-daemon/audit/audit-*.jsonl

# Failed operations
jq -c 'select(.result!="succeeded")' /var/lib/dn42-daemon/audit/audit-202611.jsonl

# Operations by a specific actor
jq -c 'select(.actor|test("laptop"))' /var/lib/dn42-daemon/audit/audit-202611.jsonl
```

另有 `<storage>/history.jsonl`（`0600`）保存面向客户端的 `HistoryEntry`，字段更少（operationId、actor、action、timestamp、result、generation、summary），由 `/v1/history` 返回。

字段（`AuditEntry`）：`timestamp`、`actor`、`authMethod`、`requestId`、`operationId`、`nodeName`、`action`、`baseGeneration`、`targetGeneration`、`changedFiles`、`changedResources`、`result`、`durationMilliseconds`、`errorCode`、`previousHash`、`hash`。

`result` 为小写字符串（如 `succeeded`、`awaiting_confirmation`、`rolled_back`）。`hash` 是包含 `previousHash` 的 SHA-256 链值；`POST /v1/audit` 返回 `chainValid`/`chainLength`/`chainError` 供运维校验。只有检测到手工修改单行时链会失效；root 仍可整体重写文件，远端锚定尚未实现。

审计文件权限 `0600`；日志轮转由外部 logrotate/归档负责，守护进程按月分文件、只追加。

#### 远端锚定与签名发布

配置 `auditAnchor.enabled=true` 并提供 `endpoint` 后，守护进程按 `intervalSeconds`：

1. 读取本地审计链头（`entryCount`、`headHash`、最后一条 request/timestamp/month）；
2. 用节点 PGP 密钥对规范字节 `dn42-daemon-audit-anchor-v1\n...` 做 detached signature；
3. 将 `AuditAnchorDocument` 写入 `<storage>/audit/anchors/anchor-<unix>-<hash前缀>.json`（0600）；
4. 以 JSON POST 到 `endpoint`，成功后在本地文件旁写 `.sent` 标记；失败保留文件并在下一轮重试（最多 `maxPending` 个）。

接收端应固定节点 PGP 公钥/指纹，使用同一规范字节验证 `signature`，并持久化 `payload.headHash`/`entryCount` 作为外部锚点。可选 `bearerToken` 会以 `Authorization: Bearer` 发送；建议端点使用 HTTPS。

### 6.3 日志级别

`daemon.json` 的 `logging.level` 计划支持 `Trace`/`Debug`/`Information`/`Warning`/`Error`/`Critical`/`None`；**当前版本宿主尚未按该值过滤**，排障时仍以 `journalctl` 为准（实现中）。

---

## 7. 排障速查

| 现象 | 可能原因 | 处理 |
| --- | --- | --- |
| `curl` 403 `ip_not_allowed` | 来源不是回环，且不在 `allowedCidrs`；或经代理后源地址变化 | 走 SSH 隧道，或把真实来源网段加入 `allowedCidrs` |
| 400 `client_header_required` | 缺少 `X-Dn42-Client: desktop` | 补头；确认不是浏览器访问 |
| 501 `not_implemented` | 端点尚未实现（版本旧） | 升级二进制；或仅使用已实现端点 |
| `/v1/identity` 指纹为空 | 节点身份未生成（init 时无 gpg） | 安装 gpg 后 `init --force`，或查看 init 日志 |
| 握手失败 `untrusted_identity` | `clientIdentity` 未使用 `pgp:<FPR>`/`ssh:<principal>` 前缀，或未登记 | 用 `trust list` 核对身份原文 |
| 握手失败 `signature_invalid` | 客户端指纹不符、keyring 未导入、时钟偏差 > 60s | 检查信任条目与 `timedatectl` |
| 401 `session_required` / `counter_rejected` | 缺少 `X-Dn42-Session`；计数器跳号/重放 | 重新握手；客户端计数器必须从 0 严格 +1 |
| `ssh-keygen` 验签失败 | 命名空间不是 `dn42-daemon`、principal 不匹配、签名对象不一致 | 用 `ssh-keygen -Y sign -n dn42-daemon` 重签；核对规范字节 |
| `gpg` 无密钥/解密失败 | `GNUPGHOME` 错误、keyring 缺私钥、被 `ProtectHome` 挡住 | 确认 `--homedir` 与目录权限；不要用 `~/.gnupg` |
| `birdc configure` 失败 | 块内容语法错误、include 路径不存在、Bird 版本不兼容 | 先用 `bird -p -c /etc/bird/bird.conf` 定位；再按 5.2 从快照恢复 |
| `validation_failed`（apply） | 块内容未通过 `bird -p` | 修正块后重新 plan/apply |
| 409 `generation_conflict` | `baseGeneration` 过期 | 重新拉取 state 后重算 manifest |
| 409 `pending_confirmation` | 已有待确认网络变更 | 先 confirm 或 rollback 该操作 |
| `bird_unavailable` | `birdc` 不可用/超时 | 检查 `birdc show status`、unit 与路径配置 |
| 生成文件被覆盖/丢失 | 旧 `update_conf_core.sh` 仍在跑 | 停用旧 cron/timer（见 [migration.md](migration.md)） |
| `systemd` 启动即退出 | 配置非法、端口占用、状态目录不可写 | 看 `journalctl`；核对 `doctor` |
| 文件权限报错 | `ProtectSystem=strict` 下写了未放开的路径 | 在 drop-in 中补 `ReadWritePaths`，或调整 `storage.root` |
| 内存/句柄增长 | 会话上限 256；若异常增长 | 重启服务；上报复现步骤 |

### 7.1 收集诊断信息

```bash
{
  date -u
  uname -a
  /usr/local/bin/dn42-daemon version
  systemctl status dn42-daemon --no-pager
  journalctl -u dn42-daemon -n 200 --no-pager
  ls -la /etc/dn42-daemon /var/lib/dn42-daemon
  ls -la /etc/bird /etc/bird/blocks /etc/bird/assets
  bird --version
  gpg --version | head -n 1
} > /tmp/dn42-diag.txt 2>&1
```

提交问题时附上 `/tmp/dn42-diag.txt`（**先检查是否含密钥/地址等敏感信息**）、操作 ID 与预期行为。

---

## 8. 退出码

| 码 | 含义 |
| --- | --- |
| 0 | 成功 |
| 1 | 失败（IO/配置/权限） |
| 2 | 用法错误（缺少 `--node-name` 等） |
| 3 | 未找到 |
| 4 | 命令未实现 |
| 5 | 冲突（如配置已存在且未加 `--force`） |

---

## 9. 相关文档

- 配置字段：[configuration.md](configuration.md)
- 块与 Bird 生成：[bird-blocks.md](bird-blocks.md)
- 协议与错误码：[protocol.md](protocol.md)
- 安全与加固：[security.md](security.md)
- 迁移：[migration.md](migration.md)
