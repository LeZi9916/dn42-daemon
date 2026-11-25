# 安全

dn42-daemon 在节点上以 **root** 运行，能改写 Bird 配置（进而影响路由通告）与网络接口。本文给出威胁模型、密钥生命周期、指纹固定、HTTP 暴露面、机密处理、已知限制与加固清单。

> 当前实现状态：gpg / ssh-keygen 包装、节点密钥生成、会话密钥派生、X25519 前向保密、AES-GCM 信封、会话服务、信任库、路径校验、权限设置、哈希链审计、跨进程限流与认证失败锁定**已实现**；客户端固定值安全存储仍为后续项。

---

## 1. 威胁模型

### 1.1 资产

| 资产 | 位置 | 被破坏的后果 |
| --- | --- | --- |
| Bird 配置完整性 | `/etc/bird`、`/var/lib/dn42-daemon/generations` | 错误路由通告、黑洞、路由泄露、被用作流量劫持跳板 |
| 节点 OpenPGP 私钥 | `<storage>/gnupg` | 攻击者可冒充节点、解密历史会话密钥 |
| 客户端 OpenPGP / SSH 私钥 | 客户端机器 | 攻击者可对节点 apply 任意配置 |
| WireGuard 私钥 / PSK | `<storage>/secrets` | 隧道被冒用、流量被解密 |
| 会话密钥 | 进程内存 | 当前会话的请求/响应被解密 |
| 状态与审计 | `state.json`、`audit/` | 掩盖操作痕迹、误导回滚 |
| 项目内容 | 客户端项目目录 | 配置被篡改后推送 |

### 1.2 对手

| 对手 | 能力 | 主要缓解 |
| --- | --- | --- |
| 网络窃听者 | 可读可改明文 HTTP（未建隧道时） | 会话密钥加密请求体；签名防篡改；指纹固定防中间人 |
| 中间人 | 可替换 `/v1/identity` 公钥 | 带外核对指纹；不默认 TOFU |
| 未授权本机/内网用户 | 可访问 `8787` 端口 | 默认只监听回环；`allowedCidrs`；防火墙；会话认证 |
| 被入侵的客户端 | 持有合法密钥 | 角色分离（ReadOnly/Admin）、审计、confirm 窗口、最小信任条目 |
| 恶意配置内容 | 通过块容注入 Bird 配置 | 仅 Admin 可 apply；`birdc configure` 失败回滚；块内容不经过 shell |
| 路径穿越/文件名注入 | 构造块 ID、资产路径 | `PathRules` + `BirdConfigPaths.ToAbsolutePath` 校验，落在 `bird.root` 内 |
| 命令注入 | 构造 `gpg`/`ip`/`wg` 参数 | 子进程参数数组传递，从不经过 shell（`ProcessRunner`、`ExternalProcessRunner`） |
| 供应链 | 依赖包/构建产物被替换 | 集中版本管理、锁定 SDK、CI 构建、AOT 产物校验和 |
| 物理/主机 root 攻击者 | 已 root | **不在防护范围**：root 可改二进制、读 keyring、改 unit |

### 1.3 信任边界

```
[客户端机器] --(明文 HTTP / SSH 隧道)--> [节点：dn42-daemon(root)] --> [bird] / [内核网络]
      |                                        |
   用户密钥、项目                          gpg keyring、state、secrets
```

- 客户端与节点之间**没有 TLS**，安全边界由「握手 + 信封 + 指纹固定」提供。
- 节点内部：守护进程是唯一应写 `/etc/bird/blocks|assets` 与 `bird.conf` 的组件；其他组件（旧脚本、手工编辑）会破坏「生成文件」的假设。
- `refs/` 是**不可信输入**：导入时只做文本解析与转义，不执行其中的 `update_conf_core.sh`（仅复制留档）。

---

## 2. 密钥生命周期

### 2.1 节点 OpenPGP 身份

- 存放：`<storage.root>/gnupg`（`0700`，`SecureFile.CreateOwnerOnlyDirectory` 保证），**只**通过 `gpg --homedir` 使用；不触碰用户 `~/.gnupg`。
- 生成：`dn42-daemon init` 自动调用 `GpgKeyManager.EnsureNodeKeyAsync`：
  - RSA-4096 主密钥（`sign`）+ RSA-4096 加密子密钥（`encr`），有效期 5 年；
  - `--batch --no-tty --pinentry-mode loopback --passphrase ""`（**空口令**，见下方风险）；
  - 写出 `<storage>/identity/node.pub.asc` 与 `node.fingerprint`；
  - 已存在私钥时复用，不重复生成。
- 查看/导出：`dn42-daemon identity [--export]`。

- 备份：离线加密备份整个 `gnupg` 目录（含私钥）；备份介质不得联网。
- 口令与风险：自动生成使用**空口令**，安全性完全依赖 `0700` 权限、节点 root 隔离与磁盘加密。若要求口令保护，可自行用 `gpg --quick-generate-key ... rsa4096 sign 5y` + `--quick-add-key ... rsa4096 encr 5y` 生成并用 `gpg-agent` 预置口令；守护进程以 `--batch --no-tty` 运行，无法交互输入。
- 必须同时具备签名主密钥与加密子密钥：只有签名能力的密钥**无法**解密 `SessionKeyPayload`。
- 轮换：新密钥 → 更新 `node.pub.asc`/`node.fingerprint` → 通知所有客户端重新带外核对 → 旧客户端固定值拒绝连接（预期行为）→ 旧密钥 `--revoke` 后保留一段时间。
- 吊销：删除/吊销 keyring 中的密钥，替换 `identity/` 文件，重启守护进程；客户端需人工重新信任。

### 2.2 客户端 OpenPGP 密钥（Admin/ReadOnly）

- 客户端自行生成并保管私钥；用 CLI 导入公钥并登记信任条目：

  ```bash
  dn42-daemon trust add --type pgp --name laptop --role admin --file client.pub.asc
  ```

- `TrustEntry.Identity` 形如 `pgp:<40 位指纹>`，公钥同时导入节点专用 keyring；不使用 UID/邮箱匹配。
- 撤销：`dn42-daemon trust remove --type pgp --identity pgp:<FPR>`；信任库版本变化会使现有会话失效。可再从 keyring 删除公钥。
- 角色：只读用户给 `ReadOnly`；只有需要 apply 的人给 `Admin`。`Admin` 端点包括 `apply`、`apply/confirm`、`apply/rollback`、`generations/rollback`、`reconcile`、`audit`、`diagnostics`、`daemon/config`、`trust/*`；`plan`/`validate`/`state`/`history`/`bird/*`/`network/state`/`generations/list|get` 允许只读会话（见 [limitations.md](limitations.md)）。

### 2.3 客户端 SSH 密钥

- 算法：`ed25519`（`ssh-keygen -t ed25519 -a 100`）。
- 登记：

  ```bash
  dn42-daemon trust add --type ssh --name alice --role readonly \
    --principal alice --file ~/.ssh/id_ed25519.pub
  ```

- `TrustEntry.Identity` 为 `ssh:<principal>`；公钥保存在 `<storage>/trusted/ssh/`，指纹自动计算并固定。
- 签名：`ssh-keygen -Y sign -n dn42-daemon -f ~/.ssh/id_ed25519 <handshake>`；节点用 `ssh-keygen -Y verify` 验证，`allowed_signers` 内容在内存中构造。
- 不使用 `authorized_keys`：避免把守护进程认证与 SSH 登录权限耦合。
- 轮换：先添加新条目 → 客户端切换 → 再移除旧条目。

### 2.4 会话与密钥派生

- 客户端生成 32 字节随机 `sessionKey`，用节点 PGP 公钥加密后放入 `encryptedSessionKey`（OpenPGP 与 SSH 认证都一样）。
- 服务端解后仅在内存中派生 `k_c2s`/`k_s2c`（HKDF-SHA256，salt = transcriptHash）；**不落盘**，会话结束/过期时清零。
- 严格计数器：请求/响应计数器都从 0 开始、逐次 +1，跳号/回退/重放被拒绝；会话 ID 与签名哈希进入 10 分钟重放缓存。
- 会话上限 256；到期（空闲 15 分钟 / 最长 8 小时）或信任库变化即失效；`/v1/session/logout` 主动撤销；进程重启即失。

### 2.5 网络机密（WireGuard 私钥、PSK）

- 存放于 `<storage>/secrets/<id>`，目录 `0700`、文件 `0600`（`StateStore` 显式 `File.SetUnixFileMode`；systemd `UMask=0077` 兜底）。
- manifest 只传 `secretValues`（本次新增/更新的值）或 `*Ref`（引用已有 secret ID），**不回传**已有值。
- 只读接口（`/v1/state`、`/v1/history`）不得包含 secret 明文；只暴露 `SecretDescriptor`（ID、标签、哈希）。
- 生成 WireGuard 密钥推荐：

  ```bash
  umask 077
  wg genkey > /var/lib/dn42-daemon/secrets/wg-ca1.key
  wg pubkey < /var/lib/dn42-daemon/secrets/wg-ca1.key
  ```

- **桌面端密钥仓库**：客户端把值存放在 `%APPDATA%/Dn42Daemon/secrets/<node>/<secretId>`（Unix `0700/0600`），只在推送时读入内存；不写入项目、设置文件或日志。界面只显示“已设置/缺失 + sha256 前 8 位”。这防的是项目仓库/git/日志泄漏，不防同一 OS 账户的本地读取。
- apply 结束时会删除“上一代声明过、新清单未声明、且没有任何期望隧道引用”的 secret，避免轮换后的旧值长期残留。

---

## 3. 指纹固定（pinning）

| 对象 | 固定值 | 存放位置 | 校验时机 |
| --- | --- | --- | --- |
| 节点 PGP 主密钥 | 40 位十六进制（大写，无空格） | 客户端设置（每节点一条） | 每次连接 `/v1/identity`、握手 `serverIdentity`（`pgp:<FPR>`）与响应签名 |
| 客户端 PGP 密钥 | 40 位十六进制，身份 `pgp:<FPR>` | 信任库 `trust.json` 的 `fingerprint` | 每次握手验签 |
| 客户端 SSH 公钥 | `SHA256:...`，身份 `ssh:<principal>` | 信任库 `trust.json` + `trusted/ssh/` | 每次 SSHSIG 验签（`expectedFingerprint`） |
| 节点 Bird 配置 | `birdConfHash` | 状态/审计 | apply 前后比较，判断是否实际变化 |

规则：

- **首次连接必须带外核对**，客户端 UI 展示完整指纹分组（如 `0123 4567 89AB CDEF ...`）并要求确认。
- 指纹不匹配 → 硬失败，不允许「忽略一次」按钮。
- 客户端固定值应存放在受操作系统保护的存储中（Windows DPAPI / Linux Secret Service；**实现中**，当前版本可能明文存储于设置文件，见 [limitations.md](limitations.md)）。
- `/v1/identity` 在会话前可用，因此**指纹是唯一可信锚点**，其完整性必须由带外通道保证。
- 客户端身份必须带前缀（`pgp:`/`ssh:`），否则服务端按 `untrusted_identity` 拒绝。

### 3.1 信任管理（trust list/add/remove）

- 端点：`POST /v1/trust/list|add|remove`，全部要求 `Admin` 会话、加密信封；节点未初始化身份/信任库时返回 503 `trust_store_unavailable`。
- 新增 PGP 条目时，daemon 用专用 `GNUPGHOME` 的 `gpg` 导入公钥并以 `--with-colons` 解析指纹，身份统一写为 `pgp:<FPR>`；SSH 条目由 `TrustStore` 校验 authorized-key 行并计算 `SHA256:` 指纹。
- 删除条目等价于吊销：该身份之后无法握手。
- **会话语义**：任何成功的信任变更都会提升 `TrustStore.Version`，所有会话在下一次请求时返回 `trust_changed` 并失效；只有**执行本次变更的会话**会被 `ISessionService.RefreshTrustVersion` 重新对齐到新版本，从而能正常收到响应。其它客户端必须重新连接。
- 由于这会中断并行管理（多客户端同时操作），建议：先完成设备/密钥轮换计划，再执行信任变更，并通知在线管理员重新连接。

---

## 4. HTTP 暴露面

### 4.1 默认：仅回环 + SSH 隧道（推荐）

```json
{
  "listen": ["http://127.0.0.1:8787"],
  "allowedCidrs": ["127.0.0.1/32", "::1/128"]
}
```

远程客户端：

```bash
ssh -N -L 8787:127.0.0.1:8787 admin@node.example
# Client connects to http://127.0.0.1:8787; traffic is encrypted by SSH
```

优点：不需要开放端口、不需要防火墙规则、天然获得 SSH 的主机认证与加密。缺点：需要 SSH 可达。

### 4.2 直连 + 来源限制

```json
{
  "listen": ["http://10.42.0.10:8787"],
  "allowedCidrs": ["10.42.0.0/24", "fd42::/64"]
}
```

- 配置校验：非回环监听**必须**至少有一个 `allowedCidrs`，否则启动失败。
- `IpAccessControl` **始终允许回环**，即使未在 `allowedCidrs` 中列出。
- 仍需防火墙兜底（脚本不会自动改防火墙）：

  ```bash
  # nftables 示例（仅展示，不自动执行）
  nft add rule inet filter input tcp dport 8787 ip saddr != 10.42.0.0/24 drop
  # ufw 示例
  ufw allow from 10.42.0.0/24 to any port 8787 proto tcp
  ```

- 不要把 8787 暴露到公网。明文 HTTP + 无速率限制意味着可被扫描、重放尝试与拒绝服务。

### 4.3 未经支持的形态

- 反向代理终止 TLS：可以工作（Kestrel 收到的是明文 HTTP），但**没有**官方配置样例与 `ForwardedHeaders` 处理；需自行保证代理不改写路径/AAD 中的 `path`。
- UNIX socket：不支持。
- HTTP/2、WebSocket：未使用。

---

## 5. 机密与日志

### 5.1 不应出现在日志/响应中的内容

- PGP 私钥、SSH 私钥、sessionKey、`k_c2s`/`k_s2c`、WireGuard 私钥/PSK；
- `gpg` 的明文输出（`GpgService` 只在内存中传递，失败时返回枚举原因而不是 stderr 原文）；
- 完整的 manifest 请求体（可能含 `secretValues`）。

日志中可出现：`requestId`、`operationId`、节点名、actor（信任条目名/指纹后 8 位）、块 ID、generation、`birdConfHash`、错误码。

### 5.2 审计

- 位置：`<storage>/audit/audit-YYYYMM.jsonl`，`0600`，只追加。
- 字段（`AuditEntry`）：时间、actor、authMethod、requestId、operationId、node、action、base/target generation、changedFiles/Resources、result、duration、errorCode。
- 另有 `<storage>/history.jsonl` 记录面向客户端的操作历史（`/v1/history`）。
- 审计行带 `previousHash`/`hash` 的 SHA-256 链，`/v1/audit` 返回链校验结果；启用 `auditAnchor` 后，守护进程会周期生成 PGP 签名的链头 checkpoint 并发布到远端。root 仍可在发布前整体重写本地文件。

### 5.3 权限基线

| 路径 | 权限 | 说明 |
| --- | --- | --- |
| `/etc/dn42-daemon/daemon.json` | `0600`（建议） | 含工具路径与信任设置，不含私钥 |
| `<storage>` | `0700` | `StateStore` 显式设置 |
| `<storage>/secrets` | `0700` / 文件 `0600` | 网络机密 |
| `<storage>/gnupg` | `0700` | 专用 keyring |
| `<storage>/trusted/trust.json` | `0600`（建议） | 信任条目 |
| `<storage>/trusted/ssh/*` | `0600`（建议） | SSH 公钥（按指纹命名/引用） |
| `<storage>/state.json` | `0600` | 状态快照 |
| `<storage>/history.jsonl` | `0600` | 操作历史（只追加） |
| `<storage>/commit-confirm.json` | `0600`（建议） | 待确认网络变更 |
| `<storage>/audit/*.jsonl` | `0600` | 审计 |
| `/run/dn42-daemon/` | `0750` | runtime（`control.sock`、隧道临时文件） |
| `/etc/bird/bird.conf`、块/资产 | `0444` | 生成文件，只读 |
| `/etc/systemd/network/10-dn42-*.{network,netdev}` | `0644` | systemd-networkd 托管片段 |
| `/etc/netplan/90-dn42-*.yaml` | `0600` | netplan 托管片段，避免过于开放的权限告警 |
| `/etc/NetworkManager/system-connections` | `0700` | NM keyfile 目录（daemon 创建时收紧权限） |
| `/etc/NetworkManager/system-connections/dn42-*.nmconnection` | `0600` | NM keyfile 插件要求仅 root 可读写 |
| `/usr/local/lib/dn42-daemon/network-persist.sh` | `0755` | 物理接口增量 hook；不含密钥 |
| `/etc/systemd/system/dn42-daemon-network-persist.service` | `0644` | 安装脚本放置的 boot hook unit |
| `/etc/NetworkManager/dispatcher.d/90-dn42-daemon` | `0755` | NM dispatcher，转调托管 hook |
| `/usr/local/bin/dn42-daemon` | `0755` | root 所有 |

---

## 6. 加固清单

### 6.1 节点

- [ ] 专用系统用户不可行（需要 root），但通过 systemd 限制写路径（见 `deploy/systemd/dn42-daemon.service`）。
- [ ] `ProtectSystem=strict` + `ReadWritePaths` 仅放开 `/etc/bird`、`/etc/network/interfaces.d`、`/etc/network/if-up.d`、状态目录。
- [ ] `UMask=0077`、`PrivateTmp=yes`、`NoNewPrivileges=yes`、`RestrictAddressFamilies=AF_UNIX AF_INET AF_INET6 AF_NETLINK`。
- [ ] 只监听回环，或配置 `allowedCidrs` + 防火墙。
- [ ] `gpg` 使用专用 `--homedir`；`~/.gnupg` 不用于守护进程。
- [ ] 确认 `/var/lib/dn42-daemon` 与 `/etc/dn42-daemon` 不在备份同步盘/版本库中。
- [ ] 停用旧的 `update_conf_core.sh` 定时任务（cron / systemd timer），避免覆盖生成文件。
- [ ] 定期备份 `gnupg/`、`secrets/`、`state.json`、`generations/`、`trusted/`（加密存放）。
- [ ] 监控 `systemctl status dn42-daemon`、`journalctl -u dn42-daemon`、`/v1/health`。
- [ ] Bird 侧：apply 前已用 `bird -p` 校验；`birdc configure` 失败**不会**自动恢复旧文件，需按备份/快照人工恢复（见 [limitations.md](limitations.md)）。

### 6.2 客户端

- [ ] 私钥使用口令保护（`gpg` 保护私钥 / SSH key passphrase）。
- [ ] 固定节点指纹并定期核对。
- [ ] 只读账号使用 `ReadOnly` 角色。
- [ ] 项目目录纳入版本控制并审查 diff，apply 前先看 `plan`。
- [ ] 不要在共享/公用机器上保存 Admin 密钥。
- [ ] 优先使用 SSH 隧道连接远程节点。

### 6.3 运维流程

- [ ] 变更窗口内 apply，确认 `birdc show protocols` 正常后再 confirm。
- [ ] 每次 apply 前记录 `baseGeneration` 与 `birdConfHash`。
- [ ] 回滚演练：在测试节点验证 `apply/rollback` 的接口回滚与超时回滚（Bird 文件不会自动恢复）。
- [ ] 轮换密钥后清理旧信任条目并通知所有客户端。
- [ ] 审计日志按月归档并校验完整性（离线哈希）。

---

## 7. 已知限制

1. **前向保密**：新客户端在握手中加入临时 X25519 公钥；服务端生成临时 X25519 密钥并返回公钥。会话实际密钥由 `HKDF(payloadSessionKey, salt = X25519 shared secret)` 派生，临时私钥用完即清零；节点长期 PGP 密钥日后泄露也不能单独解密历史会话。没有临时公钥的旧握手会被拒绝，不再走载荷密钥回退。X25519 的纯 C# 实现（BigInteger）当前优先保证正确性，未做严格常量时间加固；临时私钥只存在于单次握手内存中。
2. **无 TLS**：即使有信封，握手元数据（客户端指纹、节点名、时间）与流量模式仍可被观察；无法抵御主动阻断。
3. **明文 HTTP + 基础限流**：握手限流、认证失败锁定和跨进程窗口已实现；仍建议只通过 SSH 隧道/内网暴露 HTTP。
4. **错误响应形态不统一**：apply/Bird/内部错误目前以明文 `ErrorResponse` 返回，可能泄露操作细节（不含密钥）。
5. **管理端点扩大攻击面**：`reconcile`、`diagnostics`、`daemon/config`、`trust/*` 需要 `Admin`；这些端点只能通过加密会话调用，且应在 SSH 隧道或受控内网内使用。`trust` 变更会提升信任库版本，使其他会话在下一次请求时失效。
6. **回滚范围有限**：`apply/rollback` 只回滚待确认的接口变更；Bird 文件在 `birdc configure` 失败时会自动恢复上一代文件，完整历史恢复使用 `/v1/generations/rollback`。
7. **节点密钥空口令**：`init` 自动生成的节点密钥无口令，依赖 `0700` 权限、root 隔离与磁盘加密。
8. **审计非远端防篡改**：本地哈希链可检测单行修改，但 root 可重写整链；尚无远端锚定。
9. **机密仅靠文件权限**：`secrets/` 未做磁盘加密；主机 root 可读。
10. **客户端固定值存储未强化**：桌面端设置文件可能明文保存指纹（只影响可用性，不影响私钥）。
11. **无硬件密钥/HSM 支持**：gpg 可用智能卡，但未经测试与文档化。
12. **gpg 依赖系统实现**：守护进程不解析 OpenPGP，安全性取决于系统 `gpg` 版本与 keyring 配置；需保持更新。
13. **节点 root 即完全控制**：守护进程无法防御已获得 root 的攻击者。

---

## 8. 报告安全问题

请勿在公开 issue 中披露未修复漏洞。通过仓库维护者提供的私密渠道报告，并附：受影响版本、复现步骤、影响评估、建议修复。修复发布前请勿公开细节。

---

## 9. 相关文档

- 协议细节与规范字符串：[protocol.md](protocol.md)
- 部署与权限：[operations.md](operations.md)
- 决策背景：[adr/001-http-session-gpg.md](adr/001-http-session-gpg.md)、[adr/003-aot-gpg-tooling.md](adr/003-aot-gpg-tooling.md)
- 限制清单：[limitations.md](limitations.md)
