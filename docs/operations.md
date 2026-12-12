# 运维手册

面向在 Linux 节点上部署、升级、排障 dn42-daemon 的运维人员。命令默认在节点上以 root 执行；涉及删除/覆盖的步骤都有明确的前置检查。

- 安装脚本：[deploy/install.sh](../deploy/install.sh)
- 卸载脚本：[deploy/uninstall.sh](../deploy/uninstall.sh)
- systemd unit：[deploy/systemd/dn42-daemon.service](../deploy/systemd/dn42-daemon.service)
- 冒烟测试：[scripts/smoke-test.sh](../scripts/smoke-test.sh)

> 管理 API 经系统 OpenSSH 接入。桌面端内嵌 SSH.NET，在节点上配置专用账号、SSH 公钥和应用角色。

---

## 1. 前置条件

| 项 | 要求 |
| --- | --- |
| 系统 | Linux + systemd（Debian/Ubuntu 优先）或 Linux + OpenRC（Alpine，见 §2.6） |
| 权限 | root（需要写 `/etc/bird`、管理接口/Bird 重载） |
| 依赖 | `sshd`、`bird`/`birdc`、`ip`（远端审计锚定可选 `gpg`）；按后端可选 `ifupdown`（`ifup`/`ifquery`）、`networkctl`、`netplan`、`nmcli`、`wg` |
| 目录 | `/etc/dn42-daemon`、`/var/lib/dn42-daemon`、`/etc/bird` |
| 端口 | 节点 SSH 服务端口 |

检查依赖：

```bash
command -v sshd bird birdc ip
bird --version
sshd -V 2>&1 | head -n 1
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

解包后得到 `dn42-daemon`、systemd 和 OpenRC 服务文件、`install.sh`、`uninstall.sh`、`SHA256SUMS`。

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
| `--backend <name>` | `ifupdown` | 接口后端：`ifupdown`/`systemd-networkd`/`netplan`/`networkmanager`/`runtime-only`；也可写 `--network-backend` |
| `--dry-run` | — | 只打印动作，不写文件 |

示例（SSH 隧道访问，不开端口）：

```bash
sudo ./install.sh --binary ./dn42-daemon --node-name ca1
```

脚本行为：

1. 检查 Linux/root/systemd 与依赖命令；
2. 创建配置目录、状态目录、`/usr/local/bin`；`/etc/bird` 缺失时创建（从不删除）；
3. 安装二进制到 `/usr/local/bin/dn42-daemon`（`0755`）；
4. 安装 unit 到 `/etc/systemd/system/dn42-daemon.service`，安装并启用物理持久化 unit `dn42-daemon-network-persist.service`；`--storage` 或 `--config` 非默认路径时写 drop-in；
5. 升级时移除旧的 BIRD 启动顺序 drop-in `/etc/systemd/system/bird.service.d/10-after-dn42-daemon.conf`；
6. NetworkManager 后端额外安装 `/etc/NetworkManager/dispatcher.d/90-dn42-daemon`；原生后端创建对应配置目录与 `/usr/local/lib/dn42-daemon`；
7. 配置不存在时执行 `dn42-daemon init --node-name ... --storage ...`；已存在则**不覆盖**（仅提示不一致）；
8. 接管模式下取消 `bird.service` 的独立开机自启，保留当前运行的 BIRD。然后重新加载 systemd 单元，启用并启动或重启 daemon；
9. 打印后续的 SSH 部署步骤；**不修改防火墙**。

> `--backend` 只在**新生成**配置时写入。已有配置不会被脚本改写，请手工编辑 `daemon.json` 后重启（见 2.4）。

### 2.3 首次启动检查

```bash
systemctl status dn42-daemon --no-pager
journalctl -u dn42-daemon -n 50 --no-pager
sudo /usr/local/bin/dn42-daemon version
sudo /usr/local/bin/dn42-daemon doctor --config /etc/dn42-daemon/daemon.json
sudo /usr/local/bin/dn42-daemon status --config /etc/dn42-daemon/daemon.json
```

期望：

- `version` 输出版本号（如 `0.2.0`）；
- `doctor` 输出 `network backend: <name>`、可能的依赖 warning，以及 `doctor: basic configuration checks passed.`；
- 完成 SSH 账号配置后，桌面端能读取节点信息。

### 2.4 修改配置

```bash
sudoedit /etc/dn42-daemon/daemon.json
sudo /usr/local/bin/dn42-daemon doctor --config /etc/dn42-daemon/daemon.json
sudo systemctl restart dn42-daemon
```

常见修改：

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
```

6. 如诊断仍有 `network.inactiveFiles`，推送一次当前项目或执行 `POST /v2/reconcile` 触发清理。
7. 重启节点验证配置生效；切换前建议在维护窗口执行，并保留 `ifupdown` 旧配置直至确认新后端正常。

> 切换后端不会删除 `/etc/systemd/network`、`/etc/netplan` 或 NetworkManager 连接目录中的**非托管**文件。`--purge` 卸载也不会自动删除网络片段，避免断网。

### 2.5 SSH 访问配置

在已有运维会话之外保留 root 本地恢复方式。由节点管理员创建独立的非 root 账号，将它加入 `dn42-ssh` 组，并将相应的 SSH 公钥放在 root 管理的授权文件中。账号需要能执行固定命令的 shell（例如 `/bin/sh`）和 root 管理的非可写 home。账号不得具有 sudo 权限。将授权公钥放在 `/etc/ssh/dn42-authorized-keys/<账号名>`，由 root 管理并允许对应登录账号读取。使用部署包的 OpenSSH 配置片段（安装后位于 `/usr/local/share/dn42-daemon/sshd_config.conf`），在 sshd 全局配置之后包含它，将强制命令和转发限制应用于专用账号组。使用安装包中的 `check-sshd-policy` 核对每个账号在实际监听地址、端口和客户端地址下的生效规则，再重载 SSH 服务。检查器调用 `sshd -t` 和 `sshd -T -C`，并拒绝能够改变进程行为的环境继承配置。

在 `daemon.json` 写入实际 UID 与账号名：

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

```bash
sudo /usr/local/share/dn42-daemon/check-sshd-policy dn42-alice client.example 192.0.2.33 192.0.2.10 22
sudo dn42-daemon access-reload --config /etc/dn42-daemon/daemon.json
```

经可信渠道核对节点实际使用的 SSH 主机密钥指纹。通过本机控制台可用 `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub -E sha256` 获取该公钥的指纹。若节点使用了不同的主机密钥，改用生效配置中的路径。桌面端编辑该节点的本地连接配置，填写 SSH 地址、账号、凭据和核验后的 SHA-256 指纹。

撤销或换钥时先移除旧账号 UID，执行 `access-reload` 关闭受影响的管理通道，再移除旧公钥并用节点的会话管理工具终止该账号的旧 SSH 登录。为新凭据分配新的专用 UID，通过策略检查后才启用其应用角色。

### BIRD 和网络启动接管

确保发行版的 BIRD 服务读取 `bird.root` 下的 `bird.configFile`，并使用 `bird.querySocketPath` 指定的控制 socket。没有已应用代次时，daemon 用节点现有的 BIRD 配置启动服务。

接管既有 WireGuard 隧道时，先导入并推送配置、确认代次已提交，再取消同名隧道在 `wg-quick` 或旧启动脚本中的自动启动。宿主机网络服务继续管理底层出网连接，daemon 从已应用代次恢复标为 `autoStart` 的接口和隧道。单项失败（例如端点 DNS 解析失败）会记录并跳过。已跳过的资源会在后续对账中重试。

`bird.manageService` 默认开启。手工部署时，systemd 节点需取消 `bird.service` 自启并移除旧版等待 API socket 的 drop-in，OpenRC 节点需将 `bird` 从原先的自动启动运行级别移除。使用旧安装包的节点应运行新版本安装脚本，以同步更新这些启动设置。

### 2.6 Alpine Linux（OpenRC）

为节点架构选用 `dn42-daemon-linux-musl-x64.tar.gz` 或 `dn42-daemon-linux-musl-arm64.tar.gz`。从源码构建时，在对应架构的 Alpine 环境安装仓库要求的 .NET SDK 和 `clang build-base zlib-dev musl-utils`，再用 `scripts/publish-aot.sh --runtime <rid>`。

```sh
apk add bash python3 openssh bird2 bird2-openrc iproute2 ifupdown-ng \
    bubblewrap util-linux-misc musl-utils
```

让 BIRD 服务读取 daemon 管理的 `/etc/bird/bird.conf`。新节点可将包自带的 `/etc/bird.conf` 复制到该路径，设置属主 `root:bird`、权限 `0640`。现有节点应先迁移配置和 include，再切换 BIRD 的启动路径。在 `/etc/conf.d/bird` 设置 `CONF_FILE=/etc/bird/bird.conf` 和 `SOCK_PATH=/run/bird.ctl`，由 daemon 在网络恢复后启动 BIRD。OpenRC 安装生成的 `bird.querySocketPath` 使用 `/run/bird.ctl`，查询和重载共用这个控制 socket。已有 daemon 配置需要核对该值。

默认网络后端为 `ifupdown`，在 Alpine 上使用 ifupdown-ng。确保 `/etc/network/interfaces` 包含 `source /etc/network/interfaces.d/*` 并启用了 ifupdown-ng 兼容 hooks。OpenRC 也支持 `--backend runtime-only`。

```sh
bash ./install.sh --binary ./dn42-daemon --node-name ca1
rc-service dn42-daemon status
rc-update show default
tail -n 50 /var/log/dn42-daemon/daemon.log
bash ./scripts/smoke-test.sh --check-bird
```

安装脚本会将 daemon 加入 OpenRC 的 `default` 运行级别。接管模式下会取消 `bird` 的独立自启，保留正在运行的 BIRD，然后启动或重启 daemon。修改配置后用 `rc-service dn42-daemon restart`。升级沿用安装命令，卸载用 `bash ./uninstall.sh`。SSH 授权仍按 §2.5 配置，重载 OpenSSH 使用 `rc-service sshd reload`。

在 OpenRC 上，BIRD 的候选配置验证使用 Bubblewrap。内核需要允许用户、挂载、PID 和网络命名空间，容器也需要允许创建这些命名空间。沙箱无法启动时，配置校验和下发会报错。

## 3. 日常操作

### 3.1 推送配置（守护进程 API 与桌面端均已接入）

守护进程侧的 `plan`/`validate`/`apply` 已可用；桌面端「节点集群 → 选择节点 → 连接 → 推送部署」已接入（MVP），节点清单行内和详情区都提供连接/断开按钮。仍可用 `Dn42Daemon.Client`（`DaemonClient`）编写自动化：

```
SSH 连接与 GET /v2/info → POST /v2/state（记录 baseGeneration）→ POST /v2/plan（审阅差异）
→ POST apply → 若进入待确认：在窗口内 POST apply/confirm，否则超时自动回滚
→ POST /v2/operations/get 或 POST /v2/history 查看结果
```

请求经授权 SSH 命令通道发送。直接检查健康状态时可在受信任客户端上发送 HTTP/1.1 请求：

```bash
printf 'GET /v2/health HTTP/1.1\r\nHost: dn42.local\r\nConnection: close\r\n\r\n' | ssh -T dn42-alice@node.example dn42-api-v2
```

计划/应用要点：

- manifest 的 `baseGeneration` 必须等于节点当前 generation，否则 409 `generation_conflict`；
- 块/资产内容必须随 `blobs` 提交；也可先用 `/v2/files` 按已有哈希拉取；
- apply 先做 `bird -p` 语法校验，再写接口/隧道/Bird 文件；
- 仅当 Bird 配置哈希变化时才执行 `birdc configure`；
- 若存在待确认的网络接口变更，apply 进入 `AwaitingConfirmation`，超时自动执行回滚命令。

### 3.1.1 桌面端网络资源页（接口 / 隧道 / 密钥）

页面分三段，**期望状态可离线编辑**，实况与对账需要连接：

1. **期望接口**：新增/编辑/移除 physical、dummy、anycast 接口，设置地址、MTU、up/down、autostart、adopt。保存只写入项目内存，点主窗口「保存项目」后落盘。
2. **期望隧道**：WireGuard/GRE/IPIP；WireGuard 编辑 peer（公钥、endpoint、allowed IPs、keepalive、PSK 引用），并可直接「生成密钥」——私钥写入本地密钥仓库，公钥显示出来供对端配置。
3. **密钥**：列出被隧道引用的 secret ID 及其状态（本地值与节点一致 / 待上传 / 仅节点有值 / 缺失）。选择条目后输入值即可写入本地仓库（值不回显）；缺失值的引用会让推送在生成清单阶段直接失败。
4. **实况 / 漂移与对账**：刷新后按 `ip`/`wg` 读数逐项对照（未创建、状态不一致、地址缺失、MTU 不一致、远端多余），并显示 `/v2/state` 的漂移明细与上次对账时间。Admin 可直接「立即对账」触发 `/v2/reconcile`。

### 3.1.2 桌面端审计与代次页

- **审计**：选择月份（`yyyyMM`）与条数，显示哈希链校验结果（`chainValid/chainLength/chainError`）、每条的时间/操作者/动作/结果/代次/变更数/哈希前缀。
- **代次**：列出保存的代次；选中后可「读取块内容」（先 `generations/get` 取描述符，再 `files` 拉取内容）或「以该代次重新应用」（Admin，等价于 `POST /v2/generations/rollback`，会生成新代次）。
- 运行状态页历史行的「查看代次」可直接跳到本页并选中对应代次。

### 3.1.3 桌面端安全与诊断页

- **SSH 访问**：显示已验证节点、当前账号角色、协议版本和主机指纹。
- **诊断与生效配置**：`/v2/diagnostics` 覆盖存储、Bird、网络后端、工具可用性、SSH 账号映射、已应用状态与审计锚定；`/v2/daemon/config` 显示路径/开关/限值（不含任何密钥材料）。

### 3.2 确认与回滚

通过客户端（或未来桌面端）调用：

- 确认：`POST /v2/apply/confirm`，`{"operationId":"<id>"}`
- 取消/回滚待确认变更：`POST /v2/apply/rollback`，`{"operationId":"<id>"}`

语义（当前实现）：

- 只针对 **commit-confirm 保护的网络接口变更**：确认后清除 pending；回滚/超时执行接口 inverse 命令；
- **不会**把 Bird 块恢复到历史 generation；`rollback` 的 `generation` 字段未使用；
- 若回滚命令失败，操作可能标记为 `RecoveryRequired`，暂停后续修改并需要本地处理（见第 5 节）。

历史 generation 的恢复仍是手工操作（见 5.2）。

### 3.3 查看状态

```bash
# 守护进程本地状态
sudo dn42-daemon status --config /etc/dn42-daemon/daemon.json

# Bird 实况（手工）
birdc show status
birdc show protocols
birdc show route count

# 生成的配置
head -n 20 /etc/bird/bird.conf
sha256sum /etc/bird/bird.conf
```

状态快照（`/v2/status`、`/v2/state`）与 BIRD Looking Glass 查询需要已授权的 SSH 连接，可使用 `DaemonClient` 或桌面端查看。

升级后，daemon 会自动从 `/run/bird/bird.ctl` 采集 BIRD 状态与邻居，IPv4 和 IPv6 路由由用户按需查询。BIRD 使用自定义 socket 时，在 `daemon.json` 设置 `bird.querySocketPath` 后重启 daemon。可用 `sudo birdc -r -s /path/to/bird.ctl show status` 验证指定 socket。采集失败、恢复与快照过期均会写入 daemon 日志。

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

卸载会停止并禁用 daemon，移除其 unit 与二进制，保留 `/etc/dn42-daemon`、`/var/lib/dn42-daemon`、`/etc/bird`。若要恢复 BIRD 的独立开机自启，systemd 使用 `systemctl enable bird.service`，OpenRC 使用 `rc-update add bird default`。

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

### 5.4 SSH 凭据丢失

经节点本地控制台撤销原 SSH 账号或公钥，放入新的公钥并按需重新授权。SSH 主机密钥更换后，桌面配置须经带外核验再更新指纹。远端审计签名密钥从其独立备份恢复。

### 5.5 待确认窗口卡住

- 守护进程启动时会读取 `state.json` 的 `Pending` 并恢复操作状态；超时逻辑由 `CommitConfirmManager` 的持久化记录决定。
- 人工处理：确认接口/Bird 是否为目标状态；若不确定，先确认 pending 是否已过期，再按 5.2 从上一 generation 恢复 Bird，并检查 `ip` 接口状态。
- 不要直接删除 `commit-confirm.json` 而不确认接口状态，否则超时回滚不会执行。

操作显示 `RecoveryRequired` 时，保留 `<storage>/apply-recovery.json`、`commit-confirm.json`（旧版）及代次文件，通过 root 本地控制台核对当前 BIRD、接口、隧道和密钥状态。新版恢复记录可以在现场问题修复后用 `dn42-daemon rollback --operation <id>` 重新尝试补偿。已持久决定提交的操作用 `confirm` 完成记录清理。升级到新版前应处理完旧版的待确认操作，旧记录缺少完整快照时需要人工核对恢复。

桌面断线后，使用原项目、节点、SSH 主机指纹和账号重新连接，在推送页的「待恢复操作」中查询原操作。确认和回滚只针对原节点。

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

另有 `<storage>/history.jsonl`（`0600`）保存面向客户端的 `HistoryEntry`，字段更少（operationId、actor、action、timestamp、result、generation、summary），由 `/v2/history` 返回。

字段（`AuditEntry`）：`timestamp`、`actor`、`authMethod`、`requestId`、`operationId`、`nodeName`、`action`、`baseGeneration`、`targetGeneration`、`changedFiles`、`changedResources`、`result`、`durationMilliseconds`、`errorCode`、`previousHash`、`hash`。

`result` 为小写字符串（如 `succeeded`、`awaiting_confirmation`、`rolled_back`）。`hash` 是包含 `previousHash` 的 SHA-256 链值；`POST /v2/audit` 返回 `chainValid`/`chainLength`/`chainError` 供运维校验。只有检测到手工修改单行时链会失效；root 仍可整体重写文件，可启用独立的远端签名锚定。

审计文件权限 `0600`；日志轮转由外部 logrotate/归档负责，守护进程按月分文件、只追加。

#### 远端锚定与签名发布

配置 `auditAnchor.enabled=true` 并提供 `endpoint` 后，守护进程按 `intervalSeconds`：

1. 读取本地审计链头（`entryCount`、`headHash`、最后一条 request/timestamp/month）；
2. 用节点 PGP 密钥对规范字节 `dn42-daemon-audit-anchor-v1\n...` 做 detached signature；
3. 将 `AuditAnchorDocument` 写入 `<storage>/audit/anchors/anchor-<unix>-<hash前缀>.json`（0600）；
4. 以 JSON POST 到 `endpoint`，成功后在本地文件旁写 `.sent` 标记；失败保留文件并在下一轮重试（最多 `maxPending` 个）。

接收端应固定节点 PGP 公钥/指纹，使用同一规范字节验证 `signature`，并持久化 `payload.headHash`/`entryCount` 作为外部锚点。可选 `bearerToken` 会以 `Authorization: Bearer` 发送；端点须使用 HTTPS，并通过系统信任库验证证书。

### 6.3 日志级别

`daemon.json` 的 `logging.level` 计划支持 `Trace`/`Debug`/`Information`/`Warning`/`Error`/`Critical`/`None`；**当前版本宿主尚未按该值过滤**，排障时仍以 `journalctl` 为准（实现中）。

---

## 7. 排障速查

| 现象 | 可能原因 | 处理 |
| --- | --- | --- |
| 403 `access_denied` | Unix 对端 UID 无应用访问权 | 核对专用账号组、UID 与 `sshAccess.principals` |
| 501 `not_implemented` | 端点尚未实现（版本旧） | 升级二进制；或仅使用已实现端点 |
| `birdc configure` 失败 | 块内容语法错误、include 路径不存在、Bird 版本不兼容 | 先用 `bird -p -c /etc/bird/bird.conf` 定位；再按 5.2 从快照恢复 |
| `validation_failed`（apply） | 块内容未通过 `bird -p` | 修正块后重新 plan/apply |
| 409 `generation_conflict` | `baseGeneration` 过期 | 重新拉取 state 后重算 manifest |
| 409 `pending_confirmation` | 已有待确认网络变更 | 先 confirm 或 rollback 该操作 |
| `bird_unavailable` | BIRD 查询失败，或快照尚未生成或已过期 | 检查 daemon 日志、BIRD 服务及 `bird.querySocketPath` |
| `bird_query_busy` | 已有实时 BIRD 查询进行中 | 等待当前查询结束后重试 |
| 生成文件被覆盖/丢失 | 旧 `update_conf_core.sh` 仍在跑 | 停用旧 cron/timer（见 [migration.md](migration.md)） |
| `systemd` 启动即退出 | 配置非法、Unix socket 目录或状态目录不可写 | 看 `journalctl`；核对 `doctor` |
| 文件权限报错 | `ProtectSystem=strict` 下写了未放开的路径 | 在 drop-in 中补 `ReadWritePaths`，或调整 `storage.root` |
| 内存/句柄增长 | 检查 SSH 连接和每账号请求限额 | 重启服务；上报复现步骤 |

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
  sshd -V 2>&1 | head -n 1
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
