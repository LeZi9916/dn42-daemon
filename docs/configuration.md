# 配置参考

本文列出节点守护进程配置（`daemon.json`）、桌面端项目布局、节点配置（`node.json`）、Bird 块集合（`blocks.json`）与推送清单（`ApplyManifest`）的字段与示例。

> JSON 一律是 camelCase，且**未知字段会被拒绝**（源生成 `UnmappedMemberHandling.Disallow`）。拼错字段名不会被静默忽略，反序列化会直接失败——这是刻意的，避免配置「看起来生效了」。

---

## 1. `daemon.json`

默认路径 `/etc/dn42-daemon/daemon.json`，可用 `--config` 覆盖（CLI 与 systemd unit 均使用该参数）。

### 1.1 完整示例（等同默认值）

```json
{
  "schemaVersion": 2,
  "nodeName": "ca1",
  "sshAccess": { "principals": [] },
  "storage": {
    "root": "/var/lib/dn42-daemon",
    "runtimeDirectory": "/run/dn42-daemon",
    "keepGenerations": 10,
    "maxTotalBytes": 536870912
  },
  "bird": {
    "enabled": true,
    "manageService": true,
    "binary": "/usr/sbin/bird",
    "ctl": "/usr/sbin/birdc",
    "querySocketPath": "/run/bird/bird.ctl",
    "queryRefreshSeconds": 15,
    "root": "/etc/bird",
    "configFile": "bird.conf",
    "allowedNodeIncludes": [],
    "configReadGroup": "bird",
    "blocksDirectory": "blocks",
    "assetsDirectory": "assets",
    "reloadTimeoutSeconds": 30,
    "validationTimeoutSeconds": 15
  },
  "network": {
    "backend": "ifupdown",
    "commitConfirmSeconds": 120,
    "reconcileSeconds": 60,
    "interfacesFile": "/etc/network/interfaces",
    "interfacesDirectory": "/etc/network/interfaces.d",
    "ifUpDirectory": "/etc/network/if-up.d"
  },
  "security": {



    "maxBodyBytes": 8388608,

    "gpgHome": "gnupg",
    "gpgBinary": "gpg"
  },
  "auditAnchor": {
    "enabled": false,
    "endpoint": "https://anchor.example.dn42/v1/audit-anchor",
    "bearerToken": null,
    "intervalSeconds": 300,
    "timeoutSeconds": 15,
    "maxPending": 100
  },
  "tools": {
    "ipBinary": "ip",
    "wgBinary": "wg",
    "shBinary": "sh",
    "ifUpBinary": "ifup",
    "ifQueryBinary": "ifquery"
  },
  "logging": {
    "level": "Information"
  }
}
```

### 1.2 字段说明

| 字段 | 默认 | 说明 |
| --- | --- | --- |
| `schemaVersion` | `2` | 守护进程配置版本 |
| `nodeName` | 必填 | 节点名，`^[a-z0-9][a-z0-9-]{0,31}$`；影响 Bird 块目录与节点探测 |
| `sshAccess.principals` | `[]` | 本地 SSH 账号映射，每项填写 `uid`、`account`、`role`。角色为 `Admin` 或 `ReadOnly` |
| `storage.root` | `/var/lib/dn42-daemon` | 状态根目录 |
| `storage.runtimeDirectory` | `/run/dn42-daemon` | 运行时目录：`control.sock`、隧道临时文件；systemd `RuntimeDirectory` 对应 |
| `storage.keepGenerations` | `10` | 保留的 generation 数（≥1） |
| `storage.maxTotalBytes` | `536870912` | 状态目录容量上限（字段保留，清理策略实现中） |
| `bird.enabled` | `true` | `false` 时跳过 BIRD 校验、文件写入、重载及服务启动，接口和隧道仍执行 |
| `bird.manageService` | `true` | 启动时先恢复托管网络资源，再通过 systemd 的 `bird.service` 或 OpenRC 的 `bird` 启动 BIRD。由外部管理 BIRD 服务的节点可设为 `false`，配置下发和重载仍可用 |
| `bird.binary` | `/usr/sbin/bird` | `bird -p` 预检查用的二进制 |
| `bird.ctl` | `/usr/sbin/birdc` | 执行 `birdc configure` 的二进制 |
| `bird.querySocketPath` | `/run/bird/bird.ctl` | BIRD 控制 socket 的绝对路径。Looking Glass 与接管模式下的 `birdc configure` 共用该路径 |
| `bird.queryRefreshSeconds` | `15` | BIRD 状态和协议快照的刷新间隔，允许 5–60 秒 |
| `bird.root` | `/etc/bird` | Bird 配置根；生成文件都限制在此目录内 |
| `bird.configFile` | `bird.conf` | 生成的单文件 BIRD 配置文件名（简单文件名，不含 `/`） |
| `bird.allowedNodeIncludes` | `[]` | 允许由节点单独维护的外部文件绝对路径列表，逐个登记，不能使用通配符 |
| `bird.configReadGroup` | `bird` | BIRD 服务读取生成配置所需的本地组 |
| `bird.blocksDirectory` / `assetsDirectory` | `blocks` / `assets` | 相对 `bird.root` 的目录名（当前生成器固定使用这两个值） |
| `bird.reloadTimeoutSeconds` | `30` | `birdc configure` 超时 |
| `bird.validationTimeoutSeconds` | `15` | `bird -p` 语法预检查超时 |
| `network.backend` | `ifupdown` | 接口持久化后端：`ifupdown`、`systemd-networkd`、`netplan`、`networkmanager`、`runtime-only`。原生后端写虚拟接口的原生片段；物理接口的附加地址/MTU/up-down 由共享启动 hook 持久化。 |
| `network.commitConfirmSeconds` | `120` | 物理接口变更的确认窗口（1–3600 秒） |
| `network.reconcileSeconds` | `60` | 周期对账间隔（后台 `ReconcileService`；启动时还会执行一次 autostart 恢复） |
| `network.interfacesFile` / `interfacesDirectory` / `ifUpDirectory` | Debian 默认 | 接口文件与钩子目录（仅 ifupdown 后端使用；原生后端使用固定约定路径） |
| `security.maxBodyBytes` | `8388608` | 请求体上限（≥1024） |
| `security.gpgHome` | `gnupg` | 相对 `storage.root` 的专用 GNUPGHOME |
| `security.gpgBinary` | `gpg` | 可通过绝对路径固定版本 |
| `auditAnchor.enabled` | `false` | 是否周期发布签名审计锚点 |
| `auditAnchor.endpoint` | 空 | 远端接收 HTTPS URL（启用时必填，由系统信任库校验证书） |
| `auditAnchor.bearerToken` | `null` | 可选 `Authorization: Bearer`；设置时 `daemon.json` 必须仅 root 可读 |
| `auditAnchor.intervalSeconds` | `300` | 发布周期，5–86400 秒 |
| `auditAnchor.timeoutSeconds` | `15` | POST 超时，1–120 秒 |
| `auditAnchor.maxPending` | `100` | 每次最多重试多少个未确认锚点 |
| `tools.*` | `ip`/`wg`/`sh`/`ifup`/`ifquery` | 外部工具路径 |
| `logging.level` | `Information` | 计划级别：`Trace`/`Debug`/`Information`/`Warning`/`Error`/`Critical`/`None`；当前宿主尚未按该值过滤（实现中） |

> `security.gpgHome` 是相对于 `storage.root` 的审计签名目录，仅在启用远端审计锚定时使用。

### 1.2.1 网络持久化后端

`network.backend` 大小写不敏感，非法值会让配置加载失败（不再静默回落到 runtime-only）。命令行 `--network-backend` 覆盖该值，优先级最高。

| 后端 | 虚拟接口（Dummy/Anycast） | 物理接口 | 依赖 |
| --- | --- | --- | --- |
| `ifupdown`（默认） | `/etc/network/interfaces.d/dn42-<name>` | `/etc/network/if-up.d/dn42-extras` | `ifup`/`ifquery` |
| `systemd-networkd` | `/etc/systemd/network/10-dn42-<name>.{netdev,network}` | 共享 `/usr/local/lib/dn42-daemon/network-persist.sh` | systemd ≥ 248、`networkctl` |
| `netplan` | `/etc/netplan/90-dn42-<name>.yaml`（networkd renderer） | 同上 | netplan ≥ 0.107、`netplan` |
| `networkmanager` | `/etc/NetworkManager/system-connections/dn42-<name>.nmconnection` | 同上 + NM dispatcher | `nmcli` |
| `runtime-only` | 不写 | 不写 | 无 |

> 物理接口不写原生配置：systemd-networkd 只应用第一个匹配的 `.network`，netplan 无法安全合并使用 `match:` 的已有定义，NetworkManager 的 profile 会替换而不是追加。共享 hook 只做增量 `ip addr replace`/MTU/up-down，删除地址仍由 reconcile 负责。
>
> 虚拟接口 `desiredState=Down` 时：systemd-networkd 写 `ActivationPolicy=down`；netplan 写 `activation-mode: manual`（netplan 的 `off` 会渲染为 `always-down`，会与后续改为 Up 的 live 操作冲突）；NetworkManager 由共享 hook 置 down。
>
> 原生后端的路径是固定约定值，不新增 `daemon.json` 路径字段。`systemd-networkd` 与 `netplan`/`networkmanager` 的物理持久化需要安装并启用 `dn42-daemon-network-persist.service`；NetworkManager 还会安装 `/etc/NetworkManager/dispatcher.d/90-dn42-daemon`。

### 1.3 校验规则

`DaemonConfigLoader.Validate` 会拒绝：

- `schemaVersion != 2`；
- `nodeName` 不匹配节点名规则；
- 旧 TCP 监听或应用会话配置，非法角色，重复 UID 或账号；
- `keepGenerations < 1`；
- `maxBodyBytes < 1024`；
- `bird.configFile` 不是简单相对文件名；
- `network.backend` 不是 `ifupdown|systemd-networkd|netplan|networkmanager|runtime-only` 之一；
- `commitConfirmSeconds` 不在 `1..3600`；
- `auditAnchor.enabled=true` 但 `endpoint` 为空、并非 HTTPS 或包含用户信息；
- `auditAnchor.intervalSeconds` 不在 `5..86400`、`timeoutSeconds` 不在 `1..120` 或 `maxPending` 不在 `1..10000`。

### 1.4 生成与检查

```bash
# Create config and state directories (use --force if they already exist)
dn42-daemon init --node-name ca1 \
  --config /etc/dn42-daemon/daemon.json \
  --storage /var/lib/dn42-daemon

# Basic checks (config parses; storage and Bird root exist)
dn42-daemon doctor --config /etc/dn42-daemon/daemon.json

# Startup override (does not modify daemon.json)
dn42-daemon run --config /etc/dn42-daemon/daemon.json --network-backend systemd-networkd
```

`init` 创建存储布局与 UTF-8 配置，初始 SSH 账号列表为空。按 [SSH 访问配置](operations.md#25-ssh-访问配置) 登记账号和角色。仅变更 SSH 账号映射时运行：

```bash
sudo dn42-daemon access-reload --config /etc/dn42-daemon/daemon.json
```

### 1.5 配置来源优先级

1. 命令行 `--network-backend <name>`（仅 `run` / `doctor`；覆盖 `network.backend`）；
2. 命令行 `--config <path>`；
3. 默认 `/etc/dn42-daemon/daemon.json`。

没有环境变量覆盖，也没有自动重载：修改配置后需重启服务（`systemctl restart dn42-daemon`）。切换后端后建议执行一次 apply/手动对账，新后端会重写持久化文件并清理其他后端遗留的托管文件；诊断页的 `network.inactiveFiles` 会提示尚未清理的文件。

---

## 2. 项目目录布局

桌面端管理一个「项目」，默认位于 `%APPDATA%/Dn42Daemon/projects/dn42`（Windows）或 `~/.config/Dn42Daemon/projects/dn42`（Linux 桌面习惯，随 Avalonia 设置）。可用设置项 `ProjectRoot` 指向任意目录。

```
<project>/
├─ dn42-project.json                  # 项目元数据
├─ .dn42-secrets/wireguard.json       # WireGuard 密钥及节点分配，含私有值
├─ shared/
│   └─ bird/
│       ├─ blocks.json                # 全局块 + 资产清单
│       ├─ blocks/
│       │   ├─ global.dn42net.conf
│       │   ├─ global.functions.conf
│       │   └─ ...
│       └─ assets/
│           └─ legacy.suspended_routes_custom
├─ nodes/
│   ├─ ca1/
│   │   ├─ node.json                  # 身份、接口、隧道
│   │   └─ bird/
│   │       ├─ blocks.json            # 节点块 + disabledGlobalBlockIds
│   │       └─ blocks/
│   │           ├─ node.id.conf
│   │           └─ node.static.announced_route_v4.conf
│   └─ ...
└─ legacy/                            # 仅导入旧 refs 时生成
    └─ ca1/
        └─ update_conf_core.sh        # 留档，不执行
```

### 2.1 `dn42-project.json`

```json
{
  "schemaVersion": 1,
  "name": "dn42",
  "nodes": ["ca1", "cn1", "cn2", "de1", "de2", "hk1", "internal", "jp1", "jp2", "uk1", "us1", "us2"],
  "sharedBirdDirectory": "shared/bird",
  "nodesDirectory": "nodes"
}
```

| 字段 | 说明 |
| --- | --- |
| `schemaVersion` | 必须为 `1` |
| `name` | 项目名（显示用） |
| `nodes` | 节点名列表，非空且不重复 |
| `sharedBirdDirectory` | 记录用；当前加载器固定使用 `shared/bird`（实现中，暂不支持自定义） |
| `nodesDirectory` | 记录用；当前固定 `nodes` |

节点缺少 `nodes/<node>/node.json` 或 `bird/blocks.json` 时加载失败。修改 `nodes` 后需同时创建对应目录。

### 2.2 路径规则

- 块 ID：`^[a-z0-9][a-z0-9._-]{0,63}$`；
- 节点名：`^[a-z0-9][a-z0-9-]{0,31}$`；
- 资产路径：相对路径且以 `assets/` 开头，禁止 `..`、`\`、`//`、尾随点/空格、Windows 保留名；
- 块正文文件名固定为 `<id>.conf`。

### 2.3 项目 WireGuard 密钥库（桌面端）

「网络资源 → 管理 WireGuard 密钥」将 WireGuard 私钥、预共享密钥及其分配保存在项目内的 `.dn42-secrets/wireguard.json`。在当前节点生成或导入的私钥仅可分配给该节点的多条隧道。预共享密钥支持跨节点选择隧道。共用同一引用的隧道在同一行显示并一起分配。分配即时写入密钥库，节点配置由后续推送生效。

- `node.json` 保存 `wireGuard.privateKeyRef` 和 `peers[].presharedKeyRef`。每个节点可用自己的引用 ID，多个引用可以共用项目中的同一密钥值。
- 推送先查项目分配，再查旧的本机密钥库，最后沿用节点已有的描述符。各处都缺少值时，清单生成会报 `missing_secret`。
- 节点已有同一 SHA-256 时跳过上传。只有 apply 请求会携带缺少或变化的密钥值。
- 旧的本机密钥库仍可读取，已有值可按需手动导入项目。旧路径为 `%APPDATA%/Dn42Daemon/secrets/projects/<projectScope>/<hostFingerprintScope>/<nodeName>/<secretId>`。
- 项目密钥文件包含 Base64 编码的私有值。Unix 下目录模式为 `0700`，文件模式为 `0600`。请将 `.dn42-secrets/` 排除在版本控制之外。

---

## 3. `node.json`

每个节点一份，描述 Bird 身份与期望的网络资源。

```json
{
  "schemaVersion": 2,
  "name": "ca1",
  "identity": {
    "source": "File",
    "ownIpv4": "172.22.137.104",
    "ownIpv6": "fdb6:fc6a:e66c:7200::8422",
    "internalAsn": 4233770007,
    "inet": {
      "member": true,
      "ownIpv4": "172.22.137.104",
      "ownIpv6": "2a14:7583:f268::ae5c"
    },
    "nodeId": 7,
    "region": 42,
    "country": 1124,
    "minBandwidth": 23,
    "routeOriginLargeCommunity": "(4242423377, 1, NODE_ID)",
    "routeRegionLargeCommunity": "(4242423377, 644, 145)",
    "nodeOwnIpLargeCommunity": "(4242423377, 2, 1)",
    "extraDefines": {},
    "routerId": "OWNIP"
  },
  "variables": {
    "PEER_AS": "4242420002",
    "NODE_LABEL": "edge"
  },
  "interfaces": [
    {
      "id": "dummy0",
      "name": "dummy0",
      "kind": "Dummy",
      "desiredState": "Up",
      "autoStart": true,
      "mtu": 1420,
      "addresses": [
        { "cidr": "172.22.137.104/32", "owned": true, "scope": "global", "label": "ca1" }
      ],
      "adoptExisting": true
    }
  ],
  "tunnels": [
    {
      "id": "wg-cn1",
      "name": "wg-cn1",
      "kind": "WireGuard",
      "desiredState": "Up",
      "autoStart": true,
      "mtu": 1420,
      "addresses": ["fe80::1/64"],
      "underlayInterface": "eth0",
      "wireGuard": {
        "listenPort": 51820,
        "privateKeyRef": "wg-ca1.key",
        "peers": [
          {
            "publicKey": "base64-public-key",
            "presharedKeyRef": null,
            "endpoint": "cn1.example:51820",
            "allowedIps": ["fe80::2/128"],
            "persistentKeepalive": 25
          }
        ]
      },
      "gre": null,
      "ipIp": null,
      "adoptExisting": false
    }
  ]
}
```

### 3.1 身份字段

| 字段 | 说明 |
| --- | --- |
| `source` | `File`（从 `id.conf` 解析导入）或 `Form`（手工填写） |
| `ownIpv4`/`ownIpv6` | 节点自身地址（对应旧 `OWNIP`/`OWNIPv6`） |
| `internalAsn` | 内部 ASN（旧 `INTAS`，如 `4233770007`） |
| `inet.member` | 是否同时接入公网 inet 资源（旧 `IS_INET_MEMBER`） |
| `inet.ownIpv4`/`ownIpv6` | inet 侧地址（旧 `INET_OWNIP*`） |
| `nodeId`/`region`/`country`/`minBandwidth` | 对应 `NODE_ID`/`NODE_REGION`/`NODE_COUNTRY`/`NODE_MIN_BANDWIDTH` |
| `routeOriginLargeCommunity` 等 | 保留旧 `define` 表达式原文，便于逐字对照 |
| `extraDefines` | 额外 `define` 名值对 |
| `routerId` | `router id` 表达式，默认 `OWNIP` |

导入时会解析 `id.conf` 中的 `define` 与 `router id`；无法解析的值给出警告并沿用默认值。

`schemaVersion` 2 新增 `variables` 与 `connection`。读取器仍接受 schema 1；保存时统一写为 2。

### 3.2 节点变量与连接

`variables` 是节点级变量，可在 Peer 字段和 Bird Blocks 中以 `{{NAME}}` 引用。身份类内置变量（如 `OWNIP`、`OWNIPv6`、`INTAS`、`NODE_ID`、`ROUTER_ID`、`NODE_NAME`、`IS_INET_MEMBER`、`ROUTE_ORIGIN_LARGE_COMM`）不再通过独立的身份表单维护：桌面端「节点变量」页把它们作为**身份变量**直接编辑，保存后写回 `identity` 并刷新节点 `node.id` 定义块。`NODE_NAME` 由节点名派生，只读。自定义变量会同步写入节点 `node.id` 的 `define`。

`variables` 中名称须匹配 `^[A-Za-z_][A-Za-z0-9_]{0,63}$`。值不能包含换行、引号、反斜杠、分号、`#` 或花括号。

SSH 目标、主机指纹、用户名和凭据引用在桌面端按项目及节点保存在本机。旧项目的 `connection` 字段仅供迁移时核对。重新保存项目时会清除旧认证方式、PGP 指纹、公钥和私钥路径。

### 3.3 接口（`InterfaceDesired`）

| 字段 | 说明 |
| --- | --- |
| `id` / `name` | 资源 ID（块 ID 规则）与 Linux 接口名（`^[A-Za-z0-9_.-]{1,15}$`） |
| `kind` | `Physical` / `Dummy` / `Anycast` |
| `desiredState` | `Up` / `Down` / `Absent` |
| `autoStart` | 是否写入 `auto`（默认 `true`） |
| `mtu` | 可选 MTU |
| `addresses[]` | `cidr`、`owned`（是否为节点自有地址）、`scope`、`label` |
| `adoptExisting` | 是否接管已存在但未纳管的接口（默认 `false`） |

> 物理接口管理仅支持「额外地址 / MTU / up-down」等增量操作，**不重写**整个网络配置（ifupdown 不重写 `/etc/network/interfaces`；原生后端不为物理接口写原生片段）；变更走 commit-confirm（默认 120s）；持久化由 `network.backend` 选择。

### 3.4 隧道（`TunnelDesired`）

| 字段 | 说明 |
| --- | --- |
| `kind` | `WireGuard` / `Gre` / `IpIp` |
| `wireGuard` | `listenPort`、`privateKeyRef`、`peers[]`（`publicKey`、`presharedKeyRef`、`endpoint`、`allowedIps`、`persistentKeepalive`） |
| `gre` | `local`、`remote`、`ttl?`、`key?` |
| `ipIp` | `local`、`remote`、`ttl?` |
| `underlayInterface` | 承载接口（用于策略路由/绑定） |
| `adoptExisting` | 接管已有设备 |

`*Ref` 字段引用 `<storage>/secrets/<id>`；新值通过 manifest 的 `secretValues` 提交，不回显旧值。

---

## 4. `blocks.json`

语法与合并规则见 [bird-blocks.md](bird-blocks.md)。此处只列 schema。

共享 `shared/bird/blocks.json`：

```json
{
  "schemaVersion": 1,
  "blocks": [
    { "id": "global.dn42net", "title": "conf.d/dn42net.conf", "kind": "Defines", "order": 20, "enabled": true },
    { "id": "global.functions", "title": "conf.d/functions.conf", "kind": "Functions", "order": 60, "enabled": true },
    { "id": "global.peer_mode", "title": "conf.d/peer_mode.conf", "kind": "Defines", "order": 40, "enabled": true },
    { "id": "global.static_template", "title": "static template", "kind": "Template", "order": 180, "enabled": false }
  ],
  "assets": [
    { "id": "legacy.suspended_routes_custom", "path": "assets/suspended_routes_custom.json" }
  ],
  "disabledGlobalBlockIds": []
}
```

节点 `nodes/<node>/bird/blocks.json`：

```json
{
  "schemaVersion": 1,
  "blocks": [
    { "id": "node.id", "title": "ca1 identity", "kind": "Defines", "order": 10, "enabled": true },
    { "id": "node.static.announced_route_v4.conf", "title": "ca1 announced_route_v4.conf", "kind": "Protocol", "order": 180, "enabled": true },
    { "id": "node.kernel", "title": "ca1 kernel", "kind": "Protocol", "order": 130, "enabled": true, "replacesGlobalBlockId": "global.kernel" }
  ],
  "disabledGlobalBlockIds": ["global.pipe"]
}
```

> `enabled: false` 的全局块在共享清单中保留但永不生成；若只想对某节点禁用，用该节点的 `disabledGlobalBlockIds`。

---

## 5. `ApplyManifest`

桌面端/客户端推送给守护进程的完整清单（`/v2/plan`、`/v2/validate`、`/v2/apply` 的请求体）。**已实现**；请求经 SSH 命令通道传输，服务端按对端 UID 授权。预检仅传密钥描述符。

```json
{
  "schemaVersion": 1,
  "nodeName": "ca1",
  "baseGeneration": 42,
  "requestId": "8f14e45fceea167a5a36dedd4bea2543",
  "bird": {
    "blocks": [
      {
        "id": "node.id",
        "scope": "Node",
        "kind": "Defines",
        "order": 10,
        "enabled": true,
        "sha256": "9f2c... 64 lowercase hex characters ...",
        "size": 412
      }
    ],
    "disabledGlobalBlockIds": ["global.pipe"],
    "assets": [
      {
        "id": "legacy.suspended_routes_custom",
        "path": "assets/suspended_routes_custom.json",
        "sha256": "3ab1...",
        "size": 1024
      }
    ]
  },
  "resources": {
    "interfaces": [],
    "tunnels": [
      {
        "id": "wg-cn1",
        "name": "wg-cn1",
        "kind": "WireGuard",
        "desiredState": "Up",
        "autoStart": true,
        "mtu": 1420,
        "addresses": ["fe80::1/64"],
        "wireGuard": {
          "listenPort": 51820,
          "privateKeyRef": "wg-ca1.key",
          "peers": [
            { "publicKey": "base64", "endpoint": "cn1.example:51820", "allowedIps": ["fe80::2/128"], "persistentKeepalive": 25 }
          ]
        }
      }
    ],
    "secrets": [
      { "id": "wg-ca1.key", "label": "WireGuard private key ca1", "sha256": "77aa..." }
    ]
  },
  "blobs": {
    "9f2c...": "<base64 of the block content>",
    "3ab1...": "<base64 of the asset>"
  },
  "secretValues": {
    "wg-ca1.key": "<new secret value; only present on add/rotate>"
  },
  "options": {
    "force": false,
    "allowDangerous": false,
    "commitConfirmSeconds": 120
  }
}
```

| 字段 | 说明 |
| --- | --- |
| `baseGeneration` | 客户端看到的最新 generation；必须**等于**服务端当前值，否则 409 `generation_conflict` |
| `requestId` | 客户端生成的请求标识，写入审计；不要求与 HTTP `X-Dn42-Request-Id` 一致（后者是响应头） |
| `bird.blocks` | 该节点视角下的**全部**块描述符（全局 + 节点），含 `scope` |
| `bird.assets` | 资产描述符（路径必须以 `assets/` 开头） |
| `blobs` | `sha256 → 内容` 的映射；块大小与哈希会被逐项校验。新增/变化内容随 manifest 提交；已有内容可通过 `/v2/files` 按哈希拉取 |
| `secretValues` | 新增/轮换的 secret 明文；已有 secret 只需在 `resources.secrets` 中给出描述符。桌面端按隧道引用自动生成描述符，并只上传哈希不一致的值 |
| `resources.secrets` | `{ id, label, sha256 }`；期望隧道引用的每个 `*Ref` 都必须在此声明或已存在于节点 |
| `options.force` | 预留；daemon 尚未读取（桌面端不暴露） |
| `options.allowDangerous` | 仅抑制“存在破坏性操作但未设置 AllowDangerous”的 plan 告警，不跳过任何校验 |
| `options.commitConfirmSeconds` | 覆盖 `network.commitConfirmSeconds`，仅对本次接口变更生效 |

### 5.1 校验与执行顺序

`/v2/plan`：

1. `schemaVersion == 1`、`nodeName` 与本地节点一致；
2. `baseGeneration` 与 `state.json` 的 `CurrentGeneration` 相等；
3. 块 ID/作用域/哈希/大小、合并规则（见 [bird-blocks.md](bird-blocks.md#22-校验失败即中止)）；
4. 资源差异计算（不写盘），包括 secret 引用检查（引用但既未声明也未存储 → 告警）。

`/v2/apply` 额外执行：

5. blob 内容 SHA-256/大小校验（缺失时 400 `missing_blob`）；
6. secret 引用预检（隧道引用的 secret 必须已声明并随本次上传、或已存在；否则 422 `missing_secret`，此时接口尚未改动）；
7. `bird -p` 语法校验（`bird.enabled=true` 时）；
8. 写 secrets → 应用接口（记录 inverse 命令）→ 应用/删除隧道 → 写 Bird 文件 → 变化时 `birdc configure`；
9. 写 generation 快照、`state.json`、`history.jsonl`、审计；随后删除不再被任何期望隧道引用、且新清单未声明的 secret；
10. 若网络接口发生需要确认的变更，进入 `AwaitingConfirmation`（默认 120s）。

### 5.2 幂等与冲突

- 相同 `baseGeneration` + 相同内容重复 apply 是**无变化**（`changed=false`），不产生新 generation。
- `baseGeneration` 过期返回 409 `generation_conflict`，客户端应重新拉取 `state` 后重算。
- 同一 `requestId` 的重试应返回同一操作（实现中）。

---

## 6. 相关文档

- 块语义与示例：[bird-blocks.md](bird-blocks.md)
- 协议与 manifest 传输：[protocol.md](protocol.md)
- 安装后如何生成/修改配置：[operations.md](operations.md)
- 旧 `refs/` 到上述结构的映射：[migration.md](migration.md)
