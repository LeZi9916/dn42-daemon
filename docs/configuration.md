# 配置参考

本文列出节点守护进程配置（`daemon.json`）、桌面端项目布局、节点配置（`node.json`）、Bird 块集合（`blocks.json`）与推送清单（`ApplyManifest`）的字段与示例。

> JSON 一律是 camelCase，且**未知字段会被拒绝**（源生成 `UnmappedMemberHandling.Disallow`）。拼错字段名不会被静默忽略，反序列化会直接失败——这是刻意的，避免配置「看起来生效了」。

---

## 1. `daemon.json`

默认路径 `/etc/dn42-daemon/daemon.json`，可用 `--config` 覆盖（CLI 与 systemd unit 均使用该参数）。

### 1.1 完整示例（等同默认值）

```json
{
  "schemaVersion": 1,
  "nodeName": "ca1",
  "listen": ["http://127.0.0.1:8787"],
  "allowedCidrs": ["127.0.0.1/32", "::1/128"],
  "storage": {
    "root": "/var/lib/dn42-daemon",
    "runtimeDirectory": "/run/dn42-daemon",
    "keepGenerations": 10,
    "maxTotalBytes": 536870912
  },
  "bird": {
    "enabled": true,
    "binary": "/usr/sbin/bird",
    "ctl": "/usr/sbin/birdc",
    "root": "/etc/bird",
    "configFile": "bird.conf",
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
    "sessionIdleMinutes": 15,
    "sessionMaxHours": 8,
    "clockSkewSeconds": 60,
    "maxBodyBytes": 8388608,
    "trustedRoot": "trusted",
    "gpgHome": "gnupg",
    "gpgBinary": "gpg",
    "sshKeygenBinary": "ssh-keygen"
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
| `schemaVersion` | `1` | 必须为 `1` |
| `nodeName` | 必填 | 节点名，`^[a-z0-9][a-z0-9-]{0,31}$`；影响 Bird 块目录与握手 |
| `listen` | `["http://127.0.0.1:8787"]` | 绝对 `http://` URL 列表；不支持 `https://` |
| `allowedCidrs` | 回环两项 | 允许的来源 CIDR；非回环监听时**必须非空** |
| `storage.root` | `/var/lib/dn42-daemon` | 状态根目录 |
| `storage.runtimeDirectory` | `/run/dn42-daemon` | 运行时目录：`control.sock`、隧道临时文件；systemd `RuntimeDirectory` 对应 |
| `storage.keepGenerations` | `10` | 保留的 generation 数（≥1） |
| `storage.maxTotalBytes` | `536870912` | 状态目录容量上限（字段保留，清理策略实现中） |
| `bird.enabled` | `true` | `false` 时跳过 `bird -p` 校验与 Bird 文件写入/重载（接口/隧道仍执行） |
| `bird.binary` | `/usr/sbin/bird` | `bird -p` 预检查用的二进制 |
| `bird.ctl` | `/usr/sbin/birdc` | `birdc configure` / Bird 查询用 |
| `bird.root` | `/etc/bird` | Bird 配置根；生成文件都限制在此目录内 |
| `bird.configFile` | `bird.conf` | 生成的 include-only 配置文件名（简单文件名，不含 `/`） |
| `bird.blocksDirectory` / `assetsDirectory` | `blocks` / `assets` | 相对 `bird.root` 的目录名（当前生成器固定使用这两个值） |
| `bird.reloadTimeoutSeconds` | `30` | `birdc configure` 超时 |
| `bird.validationTimeoutSeconds` | `15` | `bird -p` 语法预检查超时 |
| `network.backend` | `ifupdown` | 接口持久化后端：`ifupdown`、`systemd-networkd`、`netplan`、`networkmanager`、`runtime-only`。原生后端写虚拟接口的原生片段；物理接口的附加地址/MTU/up-down 由共享启动 hook 持久化。 |
| `network.commitConfirmSeconds` | `120` | 物理接口变更的确认窗口（0–3600） |
| `network.reconcileSeconds` | `60` | 周期对账间隔（后台 `ReconcileService`；启动时还会执行一次 autostart 恢复） |
| `network.interfacesFile` / `interfacesDirectory` / `ifUpDirectory` | Debian 默认 | 接口文件与钩子目录（仅 ifupdown 后端使用；原生后端使用固定约定路径） |
| `security.sessionIdleMinutes` | `15` | 会话空闲超时 |
| `security.sessionMaxHours` | `8` | 会话最长寿命 |
| `security.clockSkewSeconds` | `60` | 握手时间容忍 |
| `security.maxBodyBytes` | `8388608` | 请求体上限（≥1024） |
| `security.trustedRoot` | `trusted` | 相对 `storage.root` 的信任库目录（`trust.json` + `ssh/`） |
| `security.gpgHome` | `gnupg` | 相对 `storage.root` 的专用 GNUPGHOME |
| `security.gpgBinary` / `sshKeygenBinary` | `gpg` / `ssh-keygen` | 可通过绝对路径固定版本 |
| `auditAnchor.enabled` | `false` | 是否周期发布签名审计锚点 |
| `auditAnchor.endpoint` | 空 | 远端接收 URL（启用时必填，http/https） |
| `auditAnchor.bearerToken` | `null` | 可选 `Authorization: Bearer`；注意保护 `daemon.json` |
| `auditAnchor.intervalSeconds` | `300` | 发布周期，5–86400 秒 |
| `auditAnchor.timeoutSeconds` | `15` | POST 超时，1–120 秒 |
| `auditAnchor.maxPending` | `100` | 每次最多重试多少个未确认锚点 |
| `tools.*` | `ip`/`wg`/`sh`/`ifup`/`ifquery` | 外部工具路径 |
| `logging.level` | `Information` | 计划级别：`Trace`/`Debug`/`Information`/`Warning`/`Error`/`Critical`/`None`；当前宿主尚未按该值过滤（实现中） |

> `security.gpgHome` 与 `security.trustedRoot` 均按「相对 `storage.root`」解析（已实现；CLI 与守护进程一致）。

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

- `schemaVersion != 1`；
- `nodeName` 不匹配节点名规则；
- `listen` 为空、非绝对 URL、非 `http://`；
- 存在非回环监听但 `allowedCidrs` 为空；
- `allowedCidrs` 中有非法 CIDR；
- `keepGenerations < 1`；
- `maxBodyBytes < 1024`；
- `sessionIdleMinutes < 1`、`sessionMaxHours < 1`、`clockSkewSeconds < 0`；
- `bird.configFile` 不是简单相对文件名；
- `network.backend` 不是 `ifupdown|systemd-networkd|netplan|networkmanager|runtime-only` 之一；
- `commitConfirmSeconds` 不在 `0..3600`；
- `auditAnchor.enabled=true` 但 `endpoint` 为空/非 http(s)；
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

`init` 创建：`<storage>/{identity,trusted,generations,blobs,secrets,gnupg}`并写出 `daemon.json`（UTF-8 无 BOM）；同时尝试生成节点 PGP 身份（RSA-4096 签名主密钥 + 加密子密钥）并写入 `identity/node.pub.asc`、`identity/node.fingerprint`。`gpg` 不可用时只打印警告。它**不会**创建 `/etc/bird`。

```bash
# 查看节点身份（--export 只输出公钥）
dn42-daemon identity --config /etc/dn42-daemon/daemon.json

# 信任管理（identity 分别为 pgp:<FPR> / ssh:<principal>）
dn42-daemon trust add --type pgp --name laptop --role admin --file client.pub.asc \
  --config /etc/dn42-daemon/daemon.json
dn42-daemon trust list --config /etc/dn42-daemon/daemon.json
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

### 2.3 本地密钥仓库（桌面端）

WireGuard 私钥与预共享密钥的值**不写入项目**，存放在桌面端的本地密钥仓库：

```
%APPDATA%/Dn42Daemon/secrets/<nodeName>/<secretId>     # 每项一个文件；Unix 0700 目录 / 0600 文件
```

- `node.json` 只保存引用（`wireGuard.privateKeyRef`、`peers[].presharedKeyRef`），与 daemon 的 `SecretDescriptor` 一一对应；`secretId` 必须满足块 ID 规则。
- 推送时客户端从仓库读取值并计算 SHA-256；与节点已有描述符相同则不上传，不同或缺失才写入 `secretValues`。
- 节点上不存在、本地也没有值的引用会让生成清单直接失败（`missing_secret`），而不是在改完接口后才发现。
- 仓库值不会回传也不会显示：界面只显示“已设置/缺失 + sha256 前 8 位”。删除节点或移除隧道后可手工清理对应文件。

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
  "connection": {
    "baseUrl": "http://127.0.0.1:8787/",
    "useSshTunnel": true,
    "sshHost": "vps.example.com",
    "sshUser": "dn42",
    "sshPort": 22,
    "remotePort": 8787,
    "authenticationMethod": "Ssh",
    "pinnedPgpFingerprint": "0123456789ABCDEF0123456789ABCDEF01234567",
    "pinnedPgpPublicKeyArmored": "",
    "clientPgpSecretKeyPath": "",
    "clientSshPrincipal": "admin@example",
    "clientSshPrivateKeyPath": "/home/user/.ssh/id_ed25519"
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

| 字段 | 说明 |
| --- | --- |
| `variables` | 自定义变量名值对；名称匹配 `^[A-Za-z_][A-Za-z0-9_]{0,63}$`，值不能包含换行、引号、反斜杠、分号、`#` 或花括号 |
| `connection.baseUrl` | daemon 的 HTTP 根地址 |
| `connection.useSshTunnel` / `sshHost` / `sshUser` / `sshPort` / `remotePort` | 可选的 SSH 隧道参数；SSH 主机密钥使用系统 `known_hosts`。端口与主机/用户名只在启用隧道时校验 |
| `connection.authenticationMethod` | `OpenPgp` 或 `Ssh` |
| `connection.pinnedPgpFingerprint` | 节点固定的 daemon PGP 指纹；不会从全局设置继承。桌面端允许留空保存，连接解析时会提示缺失 |
| `connection.pinnedPgpPublicKeyArmored` | 可选的 daemon PGP 公钥，必须与指纹一致 |
| `connection.clientPgpSecretKeyPath` / `clientSshPrivateKeyPath` | 客户端私钥**路径引用**；留空时继承桌面端设置，不保存私钥内容或口令 |
| `connection.clientSshPrincipal` | SSH 认证 principal；留空时继承桌面端设置 |

桌面端「编辑节点」只维护节点名与 `connection`，连接参数随节点一起保存（没有“是否保存连接参数”的开关）；「连接方式」可选「HTTP 直连」或「SSH 隧道」：HTTP 直连显示节点地址，SSH 隧道显示 SSH 主机、SSH 用户名、SSH 端口与远程 daemon 端口（未选中的字段保留已填写的值，但不参与校验）；客户端身份字段随「认证方式」切换：选「PGP 密钥」时显示固定 PGP 公钥与节点 PGP 私钥路径，选「SSH 密钥」时显示 SSH principal 与节点 SSH 私钥路径（切换后隐藏的字段仍保留已填写的值，但不参与保存校验）；固定 PGP 指纹属于 daemon 身份，两种认证方式下都显示，并在每次连接时校验。编辑尚未配置节点连接的节点时，会从旧的 `connections.json` 预填并在保存后迁移到 `node.json`。

「节点集群」的节点清单可显示节点 endpoint（直连地址或 `user@host:port → 127.0.0.1:remotePort`），并支持列设置与自定义列：自定义列有独立列名，模板可引用节点变量（例如 `{{OWNIP}}`），按节点渲染。列布局保存在桌面端 `settings.json` 的 `NodeListColumns` 中。

「Peer 管理」右侧只读展示所选 Peer 的会话、路由字段与生成的 `protocol bgp` 片段（按当前节点变量渲染）；编辑与 protocol 预览在独立窗口中完成，保存前不会改写配置块。保存项目时，从项目移除的节点目录也会被删除。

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

桌面端/客户端推送给守护进程的完整清单（`/v1/plan`、`/v1/validate`、`/v1/apply` 的请求体）。**已实现**；受保护端点需要会话与加密信封，不能直接用 `curl` 提交。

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
| `blobs` | `sha256 → 内容` 的映射；块大小与哈希会被逐项校验。新增/变化内容随 manifest 提交；已有内容可通过 `/v1/files` 按哈希拉取 |
| `secretValues` | 新增/轮换的 secret 明文；已有 secret 只需在 `resources.secrets` 中给出描述符。桌面端按隧道引用自动生成描述符，并只上传哈希不一致的值 |
| `resources.secrets` | `{ id, label, sha256 }`；期望隧道引用的每个 `*Ref` 都必须在此声明或已存在于节点 |
| `options.force` | 预留；daemon 尚未读取（桌面端不暴露） |
| `options.allowDangerous` | 仅抑制“存在破坏性操作但未设置 AllowDangerous”的 plan 告警，不跳过任何校验 |
| `options.commitConfirmSeconds` | 覆盖 `network.commitConfirmSeconds`，仅对本次接口变更生效 |

### 5.1 校验与执行顺序

`/v1/plan`：

1. `schemaVersion == 1`、`nodeName` 与本地节点一致；
2. `baseGeneration` 与 `state.json` 的 `CurrentGeneration` 相等；
3. 块 ID/作用域/哈希/大小、合并规则（见 [bird-blocks.md](bird-blocks.md#22-校验失败即中止)）；
4. 资源差异计算（不写盘），包括 secret 引用检查（引用但既未声明也未存储 → 告警）。

`/v1/apply` 额外执行：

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
