# ADR 005：把运维操作暴露给桌面端（对账/诊断/配置/信任），以及桌面端密钥的存放方式

> 历史设计。管理传输与认证以 [SSH 管理 API](../protocol.md) 为准。
- 状态：已接受（`0.2.0` 桌面端能力补齐）
- 日期：2026-11-25
- 关联：[security.md](../security.md)、[protocol.md](../protocol.md)、[limitations.md](../limitations.md)

---

## 背景

`0.2.0` 之前，以下能力只有 CLI 或进程内 API，没有 `/v1` 端点，因此 Avalonia 桌面端无法使用：

1. `doctor`（配置/路径检查）；
2. `daemon.json` 生效内容查看；
3. `trust list/add/remove`（信任库管理）；
4. 手动对账（`ReconcileService` 与本地控制 socket 有 `reconcile` 命令，但无 HTTP 端点）；
5. 历史代次枚举（`StateStore.ListGenerations` 存在但无端点，导致 `/v1/generations/rollback` 在桌面端不可用）。

同时，daemon 早已支持 `ApplyManifest.SecretValues` 与隧道 `*Ref`，但桌面端从未发送 secret，导致 WireGuard 隧道无法从 UI 建成。

本次决策要回答两个问题：

- **A.** 这些运维操作是否应通过 HTTP `/v1` 暴露？如需暴露，授权与会话语义如何？
- **B.** 客户端密钥值（WireGuard 私钥/PSK）在桌面端应如何存放？

---

## 决策 A：新增管理端点，全部要求 Admin，并显式处理信任版本变更

新增端点（详见 [protocol.md](../protocol.md#52-加密端点已实现)）：

| 端点 | 授权 | 说明 |
| --- | --- | --- |
| `POST /v1/reconcile` | Admin | 与后台 `ReconcileService` 调用同一 `ApplyCoordinator.ReconcileAsync`；仅在发生修复时写 history/audit |
| `POST /v1/generations/list|get` | 任意会话 | 只返回元数据/描述符，内容仍用 `/v1/files` |
| `POST /v1/diagnostics` | Admin | 复用 `doctor` 检查逻辑（存储、Bird、网络后端、工具、信任库、已应用状态、审计锚定） |
| `POST /v1/daemon/config` | Admin | 路径/开关/数值投影，**不含**密钥材料与 `auditAnchor.bearerToken` |
| `POST /v1/trust/list|add|remove` | Admin | 复用 `TrustStore`；PGP 条目由节点 `gpg` 导入取指纹 |

理由：

- 这些操作都可以通过 `ssh root@node` 完成，把它们放进受控的加密会话不会扩大能力集合，只是把“已经拥有 root 等价权限的管理员”的操作路径搬到桌面端；
- 桌面端没有 shell，缺这些端点意味着每次诊断/信任变更都要登录节点；
- 授权沿用现有 `TrustRole`：`ReadOnly` 只读查询，`Admin` 才能改动，避免引入新角色。

### 信任版本变更与响应封包

`TrustStore.AddAsync/RemoveAsync` 会提升 `Version`，而 `SessionService.TryGetRecord` 逐请求校验版本。若“先改信任库、再封响应”，`SealResponse` 会因为 `trust_changed` 失败，客户端看到 500，尽管变更已经生效。

决策：

- 新增 `ISessionService.RefreshTrustVersion(sessionId)`，只把**本次执行变更的会话**重新对齐到新版本；其他会话保持原版本，下一次请求返回 `trust_changed`。
- `ApiRouter` 在信任变更成功后调用该方法，再封包。
- 语义上可以理解为“本次请求已由新版本的信任库授权”：请求本身是在旧版本下完成验签与解密的，而变更由该身份执行。

同时修正 `/v1/session/logout` 的顺序：先封 `AckResponse`，再 `Revoke`，否则撤销后无法封包（此前该端点恒返回 500）。

### 被否决的替代方案

| 方案 | 否决原因 |
| --- | --- |
| 不暴露，继续只用 CLI | 桌面端无法完成诊断/信任轮换；每次操作需要登录每台节点 |
| 使用本地控制 socket 转发 | socket 只有目录权限保护、无对端凭据认证，且不能跨主机使用（桌面端通过 SSH 隧道也拿不到 Unix socket） |
| 让信任变更不提升版本 | 会破坏“信任变更即失效旧会话”的安全属性 |
| 给 `SessionResponse` 增加角色字段 | 会改动签名规范串，需要协议 v2；本次不做（桌面端改为尝试后按 `forbidden` 提示） |

---

## 决策 B：桌面端使用本地密钥仓库，项目文件只存引用

- 值存放在 `%APPDATA%/Dn42Daemon/secrets/<node>/<secretId>`：每项一个文件，Unix `0700/0600`，原子写。
- 项目（`node.json`）只保存 `privateKeyRef`/`presharedKeyRef`；与 daemon 的 `SecretDescriptor` 一一对应，**不改 `node.json` schema**。
- 推送清单的秘密描述符从隧道引用推导：本地有值 → 计算 SHA-256 与之比较，仅在上传缺失或哈希不同时携带 `secretValues`；本地无值但节点有 → 沿用节点描述符并告警；两边都没有 → 生成清单阶段失败（`missing_secret`）。
- 界面只显示“已设置/缺失 + sha256 前 8 位”，不提供“显示/复制”入口。

理由：

- 项目目录是明文且通常进 git，绝不能让密钥值进入；
- 单一 JSON 仓库文件容易在并发写/损坏时丢失全部密钥，且不利于原子替换；逐文件更简单；
- 依赖操作系统账户隔离即可满足“避免误提交/误入日志”的主要风险；更强的静态加密（DPAPI/Secret Service）留作后续（见 limitations）。

### 被否决的替代方案

| 方案 | 否决原因 |
| --- | --- |
| 值写入 `node.json` | 明文进 git；违反“项目只描述期望状态”的模型 |
| 每次推送时让用户重新输入 | 无法做增量推送（每次都要粘贴全部密钥），且易出错 |
| 在 daemon 侧生成密钥并只回传公钥 | daemon 需要写临时文件并执行 `wg pubkey`；当前设计已支持客户端生成（`X25519` 实现可复用） |

---

## 影响

- 桌面端新增「网络资源」「审计与代次」「安全与诊断」三页，运行状态页扩展（路由/只读命令/生成配置/漂移/操作详情）。
- 新增契约：`AdminContracts.cs`；全部登记到 `Dn42JsonContext`（AOT 必需）。
- 新错误码：`missing_secret`（422）、`generation_not_found`（404）、`trust_store_unavailable`/`diagnostics_failed`（503）。
- 行为变更：apply 会删除不再被引用且未声明的 secret；此前只计划删除、从不执行。
- 测试：`ApiRouterAdminEndpointTests` 覆盖 logout/信任的封包顺序；`SecretVaultTests`、`NetworkViewModelTests`、`AuditViewModelTests`、`SecurityViewModelTests` 覆盖新 UI。

## 后续

- 客户端角色回传（协议 v2）；
- 桌面端密钥仓库的静态加密（DPAPI / Secret Service / libsecret）；
- 信任变更的“计划-审批”流程（当前是一次确认对话框）。
