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
| ifupdown 持久化 + autostart reconcile | 已实现 | `network.backend=ifupdown` 写入 `interfaces.d`；启动时恢复 autostart 接口/隧道 |
| 隧道 WireGuard/GRE/IPIP | 已实现 | 密钥经 `StateStore` secrets 解析 |
| 本地控制 socket | 已实现 | `/run/dn42-daemon/control.sock`：status/confirm/rollback/reconcile，0700 目录 + 0600 socket（无对端凭据认证） |
| Bird 查询端点 | 已实现 | `/v1/bird/status|protocols|routes|raw` |
| 桌面端连接/推送/状态 UI | 已实现（MVP） | 连接、拉取、Validate/Plan/Apply、pending 确认、BIRD 状态与历史 |
| `/v1/files` | 已实现 | 按 SHA-256 拉取状态/生成中已有的 blob |
| `/v1/bird/config` | 已实现 | 返回当前 generation 生成的 `bird.conf` 与哈希 |
| `/v1/network/state` | 已实现 | 接口/隧道 live 状态（`ip`/`wg` 查询） |
| 周期对账/漂移修复 | 已实现 | 后台按 `network.reconcileSeconds` 对账；修复 Bird 文件、autostart 接口/隧道和 ifupdown |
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
4. **授权规则**：`apply`、`confirm`、`rollback`、`generations/rollback` 强制 `Admin`；只读会话可查询状态/历史/BIRD 信息。
5. **Bird 重载失败恢复**：`bird -p` 失败不会落盘；`birdc configure` 失败时会用上一代 generation 文件恢复并重载，恢复失败写入错误日志。
6. **回滚语义有限**：`apply/rollback` 回滚待确认的接口命令，并恢复 apply 前的 state/Bird 文件/持久化快照；完整回到任意旧 generation 请用 `POST /v1/generations/rollback`。
7. **接口持久化依赖 backend**：`ifupdown` 会写入 `interfaces.d`；`runtime-only` 重启后状态丢失。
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
23. **`maxTotalBytes` 未强制执行**。
24. **Windows 测试限制**：受限沙箱中 VSTest 主机可能被拦截，需直接运行测试 exe（CI 不受影响）。

---

## 3. 后续计划（优先级建议）

1. 将 X25519 协商升级为协议 v2 并重新编号握手前缀。
2. 远端锚点接收端参考实现/验证工具与链头长期归档。
3. 打包：`.deb`/`.rpm`、校验和签名、发布流水线。

---

## 4. 兼容性说明

- 项目与 Bird blocks 的 `schemaVersion` 为 `1`，节点配置为 `2`；读取器仍接受节点 schema `1`，保存时写为 `2`。其他 schema 变更需提供迁移或明确拒绝旧数据。
- 协议 `v1` 稳定前，握手前缀与信封格式可能微调；以 [protocol.md](protocol.md) 与源码常量为准。
- 版本号：`DaemonVersionInfo.Version`（当前 `0.2.0`），`/v1/health` 与 `/v1/identity` 均返回。
