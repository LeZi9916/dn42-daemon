# 限制与待办

本页集中列出当前不可用与已知缺陷，避免把设计目标当作已完成功能。实现状态以源码与 CI 为准（版本 `0.2.0`）。

---

## 1. 功能状态

| 能力 | 状态 | 说明 |
| --- | --- | --- |
| Bird 块合并/生成/落盘 | 已实现 | `BirdConfigGenerator` / `BirdConfigApplier`，写盘前 `bird -p` 校验 |
| Bird 重载 | 已实现 | 仅当 `birdConfHash` 变化时执行 `birdc configure` |
| `refs/` 导入 | 已实现 | 桌面端「导入项目」；旧 updater 脚本仅留档 |
| 项目/状态/历史/审计存储 | 已实现 | `state.json`、`generations/`、`history.jsonl`、`audit-YYYYMM.jsonl` |
| 节点身份生成 | 已实现 | `init` 自动生成 RSA-4096 签名主密钥 + 加密子密钥（空口令） |
| `identity` / `trust` CLI | 已实现 | 信任条目 `pgp:<FPR>` / `ssh:<principal>` |
| 会话握手 + AES-GCM 信封 | 已实现 | 严格计数器、重放缓存、会话上限 256；X25519 临时密钥提供前向保密 |
| `plan` / `validate` / `apply` | 已实现 | 乐观并发、`bird -p` 校验、generation 快照 |
| `apply/confirm` / `apply/rollback` | 部分实现 | 待确认窗口只覆盖**接口**变更；`apply/rollback` 不恢复旧 Bird 文件 |
| 接口管理 | 已实现 | 物理接口增量地址/MTU/up-down；dummy/anycast 创建 |
| 多网络后端持久化 | 已实现 | `ifupdown` / `systemd-networkd` / `netplan` / `networkmanager` / `runtime-only`；启动参数 `--network-backend` 覆盖配置 |
| 隧道 WireGuard/GRE/IPIP | 已实现 | 密钥经 `StateStore` secrets 解析；apply 会删除不再被任何期望隧道引用的密钥 |
| 本地控制 socket | 已实现 | `/run/dn42-daemon/control.sock`：status/confirm/rollback/reconcile，0700 目录 + 0600 socket（无对端凭据认证） |
| Bird 查询端点 | 已实现 | `/v1/bird/status|protocols|routes|raw` |
| 桌面端连接/推送/状态 UI | 已实现 | 连接、拉取、Validate/Plan/Apply、pending 确认、BIRD 状态/协议/路由/只读命令/生成配置对照/漂移/操作详情 |
| 桌面端网络资源 UI | 已实现 | 接口/隧道/密钥编辑（离线）、live 实况对照、手动对账（Admin） |
| 桌面端审计与代次 UI | 已实现 | 哈希链校验、代次列表与块内容预览、按代次重新应用（Admin） |
| 桌面端安全与诊断 UI | 已实现 | 身份/指纹对照、信任条目增删（Admin）、`doctor` 检查、生效配置只读视图 |
| `/v1/files` | 已实现 | 按 SHA-256 拉取状态/生成中已有的 blob；桌面端用于代次块内容预览 |
| `/v1/bird/config` | 已实现 | 返回当前 generation 生成的 `bird.conf` 与哈希 |
| `/v1/network/state` | 已实现 | 接口/隧道 live 状态（`ip`/`wg` 查询） |
| 手动对账端点 | 已实现 | `POST /v1/reconcile`（Admin）；与 apply 共用串行闸门，仅在发生修复时写 history/audit |
| 代次列表/详情端点 | 已实现 | `POST /v1/generations/list|get`；`get` 返回块/资产描述符，内容仍需 `/v1/files` |
| 诊断与生效配置端点 | 已实现 | `POST /v1/diagnostics`、`POST /v1/daemon/config`（Admin，不含密钥材料） |
| 信任管理端点 | 已实现 | `POST /v1/trust/list|add|remove`（Admin）；PGP 条目由节点 gpg 导入取指纹 |
| 周期对账/漂移修复 | 已实现 | 后台按 `network.reconcileSeconds` 对账；修复 Bird 文件、autostart 接口/隧道和当前网络后端 |
| `logging.level` 过滤 | 未实现 | 宿主尚未读取该配置 |
| `storage.maxTotalBytes` 清理 | 未实现 | 仅保留字段 |
| 限流与失败锁定 | 已实现 | 跨进程文件限流（握手 5/分钟/IP，其他 120/分钟）；连续 5 次认证失败锁定 15 分钟 |
| 审计查询端点 | 已实现 | `/v1/audit`（Admin，按 `yyyyMM` 查询；返回 SHA-256 哈希链校验结果） |
| 审计远端锚定/签名发布 | 已实现 | 周期 PGP 签名 checkpoint，POST 到 `auditAnchor.endpoint`；本地保留未发送锚点 |
| Bird 历史 generation 回滚 | 已实现 | `POST /v1/generations/rollback` 以旧 generation 内容重新 apply |
| 多节点批量推送 | 已实现（MVP） | 桌面端可保持多个连接并批量 Pull/Validate/Plan/Apply；客户端提供 `BatchPushService` |
| 浏览器/移动客户端 | 不支持 | 硬性要求 `X-Dn42-Client: desktop` |
| TLS / HTTP2 | 不支持 | 仅明文 HTTP，依赖隧道或内网 |

---

## 2. 已知限制

1. **前向保密强制**：所有握手必须携带客户端 X25519 临时公钥；没有临时公钥的旧握手会以 `invalid_request` 拒绝，不再回退到载荷密钥。
2. **明文 HTTP**：握手元数据可观察；直连模式必须靠 `allowedCidrs` + 防火墙。
3. **错误响应**：会话建立后的业务/Bird/内部错误统一返回加密 `ErrorResponse`；会话前的限流、认证锁定和握手解析错误只能明文返回。
4. **授权规则**：`apply`、`confirm`、`rollback`、`generations/rollback`、`reconcile`、`audit`、`diagnostics`、`daemon/config`、`trust/*` 强制 `Admin`；只读会话可查询状态/历史/BIRD/网络实况/代次元数据。
5. **Bird 重载失败恢复**：`bird -p` 失败不会落盘；`birdc configure` 失败时会用上一代 generation 文件恢复并重载，恢复失败写入错误日志。
6. **回滚语义有限**：`apply/rollback` 回滚待确认的接口命令，并恢复 apply 前的 state/Bird 文件/持久化快照；完整回到任意旧 generation 请用 `POST /v1/generations/rollback`。
7. **接口持久化依赖 backend**：`ifupdown` 写入 `interfaces.d`；`systemd-networkd`/`netplan`/`networkmanager` 写各自原生片段；`runtime-only` 重启后状态丢失。
8. **必须 root**：写 `/etc/bird`、执行 `birdc`、改接口都需要 root。
9. **Linux 专用运行**：Windows 只能构建/分析，不能运行守护进程（桌面端除外）。
10. **AOT 与 libc 绑定**：Linux 产物依赖构建机 glibc 下限；跨发行版需重编。
11. **JSON 严格模式**：未知字段导致反序列化失败，升级配置时可能「突然不兼容」。
12. **生成文件不可手改**：对 `/etc/bird/bird.conf`、`blocks/`、`assets/` 的手工修改会在下次 apply 被覆盖。
13. **块内容即 Bird 语法**：守护进程只做 `bird -p` 校验；坏块会导致 apply 失败（写盘前）。
14. **资产不参与 include**：资产只是文件落地，需由块内容显式引用。
15. **`refs/` 导入是一次性快照**：旧 updater 之后的上游变更不会自动进入项目。
16. **导入启发式**：非 include 顶层文本按规则分类，可能落到 `Raw` 并警告；顶层注释/空行可能丢失。
17. **`ProjectDefinition.sharedBirdDirectory`/`nodesDirectory` 暂不生效**：加载器固定 `shared/bird` 与 `nodes`。
18. **审计哈希链与远端锚定**：每行有 `previousHash`/`hash`，可检测本地单行篡改；启用 `auditAnchor` 后会把签名链头发布到远端。root 仍可在发布前整体重写本地文件，远端只能证明“曾经看到过”某个链头；`history.jsonl` 不含哈希链。
19. **密钥空口令**：`init` 生成的节点密钥无口令，依赖文件权限与磁盘加密。
20. **secret 仅文件权限保护**：无静态加密、无 HSM。
21. **桌面端设置文件可能明文保存指纹**（仅影响可用性/防误报，不泄露私钥）。
22. **单进程串行 apply**：所有 apply 经同一信号量；大项目生成/落盘可能变慢。
23. **`maxTotalBytes` 未强制执行**；`ManifestOptions.force` 字段仍未实现（daemon 不读取），因此桌面端不暴露“强制”开关。
24. **Windows 测试限制**：受限沙箱中 VSTest 主机可能被拦截，需直接运行测试 exe（CI 不受影响）。
25. **客户端无法预知自身角色**：会话协议不回传 `role`，桌面端的管理按钮常显，由服务端返回 `forbidden` 后给出提示。
26. **桌面端密钥仓库为本地明文文件**：`%APPDATA%/Dn42Daemon/secrets/<node>/<secretId>`（Unix 下 0600），只防项目/git/日志泄漏，不防同一账户的本地读取；不随项目同步。
27. **代次内容预览依赖 blob 保留**：`generations/get` 只返回描述符，块内容需仍在 `blobs/` 中；超出 `keepGenerations` 或手工清理后会显示“内容缺失”。
28. **信任变更会使其他会话失效**：`trust/add|remove` 提升信任库版本；执行者会话被重新对齐并保持可用，其他客户端需重新握手。
29. **手动对账与 apply 串行**：`/v1/reconcile` 与 apply 共用同一把闸门；节点正在应用时请求会等待，客户端应设置超时。
30. **手写 `daemon.json` 的部分 section 会丢失该 section 的默认值**：源码生成器把 `init`-only 属性当作构造参数，JSON 中缺失的成员会被显式赋成 `null`/`0` 并覆盖属性初始值（`set` 访问器不受影响）。`DaemonConfigLoader.Normalize` 补齐**顶层缺失**的 section，并对 `network` section 的 backend/路径做逐字段兜底；其他 section 存在但不完整时仍会在校验阶段以明确错误被拒绝（不是 NRE）。建议先 `init` 生成完整配置再改值，或整段省略某个 section。
31. **同一反序列化行为影响其它 DTO**：`state.json`、`ApplyManifest`、项目文件等同样使用 `init` 属性；由本仓库的写端生成的文件是完整的，但手工编辑/旧版本文件缺少新字段时可能得到 `null` 集合。
32. **物理接口使用共享 hook，而非后端原生配置**：systemd-networkd 只应用第一个匹配的 `.network`，netplan 无法安全合并 `match:` 物理定义，NetworkManager profile 会替换已有连接；因此物理接口的附加地址/MTU/up-down 由 `/usr/local/lib/dn42-daemon/network-persist.sh` 在 boot（以及 NM dispatcher up 事件）执行。该 hook 只增量替换 owned 地址，不删除非 owned 地址。
33. **原生后端的版本要求**：`systemd-networkd` 后端需要 systemd ≥ 248（`ActivationPolicy`）；`netplan` 后端需要 netplan ≥ 0.107（`dummy-devices`）并使用 networkd renderer。低版本节点请继续使用 `ifupdown` 或 `runtime-only`。
34. **NetworkManager 的 MTU 由 hook 持久化**：`NMSettingDummy` 没有 MTU 属性，因此虚拟 Dummy 的 MTU 和 desired-down 由共享 hook 在启动/dispatcher 事件后设置，NM profile 只负责创建和地址。
35. **隧道不参与多后端持久化**：WireGuard/GRE/IPIP 仍由 `TunnelRegistry` 用 `ip`/`wg` 运行时创建，重启后由 daemon 启动对账恢复；三个新后端不生成 WireGuard/GRE/IPIP 原生配置。
36. **切换后端后的旧文件清理**：启动刷新会写新后端文件；无 pending 时自动删除其他后端的托管文件，pending 时延后到 confirm。若守护进程在切换后从未完成一次 apply/reconcile，旧文件可能继续存在，诊断页 `network.inactiveFiles` 会提示。卸载脚本不会自动删除网络片段，避免断网。
37. **未知 `network.backend` 不再静默回落**：配置加载会拒绝未知值；升级旧配置时请改成受支持名称。

---

## 3. 后续计划（优先级建议）

1. 将 X25519 协商升级为协议 v2 并重新编号握手前缀。
2. 远端锚点接收端参考实现/验证工具与链头长期归档。
3. 打包：`.deb`/`.rpm`、校验和签名、发布流水线。
4. 统一反序列化默认值：把可被外部编辑/旧版本读取的 DTO（`DaemonConfiguration`、`StateSnapshot`、`ApplyManifest`、项目文件）改为 `set` 访问器或提供显式默认，消除「缺失成员覆盖初始值」的行为（见限制 30/31）。

---

## 4. 兼容性说明

- 项目与 Bird blocks 的 `schemaVersion` 为 `1`，节点配置为 `2`；读取器仍接受节点 schema `1`，保存时写为 `2`。其他 schema 变更需提供迁移或明确拒绝旧数据。
- 协议 `v1` 稳定前，握手前缀与信封格式可能微调；以 [protocol.md](protocol.md) 与源码常量为准。
- 版本号：`DaemonVersionInfo.Version`（当前 `0.2.0`），`/v1/health` 与 `/v1/identity` 均返回。
