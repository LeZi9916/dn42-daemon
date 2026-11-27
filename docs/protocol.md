# SSH 管理 API

## 传输与身份

桌面端使用 SSH.NET 建立 SSH 连接，校验已带外固定的主机密钥，再用选定私钥或本机 agent 登录。客户端向 SSH 服务请求固定命令 `dn42-api-v2`。OpenSSH 经 `ForceCommand` 启动以登录用户身份运行的 `dn42-daemon ssh-stdio`，通过 stdin/stdout 将 HTTP/1.1 字节流接到 `/run/dn42-daemon-ssh/api.sock`。管理 API 没有 TCP 监听地址。

守护进程使用内核提供的 Unix 对端 UID 查找 `sshAccess.principals`，在每次请求时校验授权。队列里的写操作在进入执行阶段前再次校验。请求头与 JSON 字段不能指定账号或角色。根用户使用独立的本地控制 socket。

## HTTP 约定

- API 版本路径为 `/v2`。请求与响应使用现有 camelCase JSON DTO。
- `X-Dn42-Request-Id` 是可选的 32 位小写 GUID 文本。收到合法值时原样返回，否则守护进程生成值。错误 JSON 含 `code`、`message`、`requestId`。
- `GET /v2/info` 返回 `nodeName`、`daemonVersion`、`protocolVersion`、`actor` 和 `role`。桌面端先校验节点名与协议版本，再发送业务请求。
- `GET /v2/health` 也需要已授权 SSH 账号。其他端点使用 `POST` 和 JSON 请求体。空请求传 `{}`。
- 未授权返回 `403`。请求超限返回 `413` 或 `429`。代次冲突、待确认冲突和操作 ID 冲突返回 `409`。旧 `/v1` 路径返回 `404`。

## 端点与角色

| 路径（相对于 `/v2`） | 角色 | 用途 |
| --- | --- | --- |
| `/info`、`/health` | ReadOnly、Admin | 当前节点、账号角色和健康状态 |
| `/state`、`/status`、`/plan` | ReadOnly、Admin | 状态与计划 |
| `/files`、`/generations/list`、`/generations/get` | ReadOnly、Admin | 代次目录及其引用的数据块 |
| `/operations/get`、`/history` | ReadOnly、Admin | 操作结果与历史 |
| `/bird/config`、`/bird/status`、`/bird/protocols`、`/bird/routes`、`/bird/raw`、`/network/state` | ReadOnly、Admin | BIRD 与网络实况 |
| `/validate`、`/apply`、`/apply/confirm`、`/apply/rollback` | Admin | BIRD 校验、应用、确认和回滚 |
| `/generations/rollback`、`/reconcile`、`/audit`、`/diagnostics`、`/daemon/config` | Admin | 代次回滚、对账、审计与运维诊断 |

`/files` 最多接受 128 个哈希，只返回当前或保留代次引用且仍存在的 blob。单次响应最多包含 8 MiB 的原始 blob 内容。历史分页参数为 `offset` 与 `limit`。有下一页时响应包含 `nextOffset`。

`/plan` 和 `/validate` 接受包含密钥引用及 SHA-256 摘要的 manifest。仅 `/apply` 接受 `secretValues`，并检查值与描述符摘要。客户端为每次 apply、代次回滚和手动对账生成 `operationId`，分别与 `manifest`、`generation` 或空的业务载荷一起提交。同一账号用相同 ID 和内容重复提交会获得已记录的结果。相同 ID 的内容变化会返回冲突。连接中断后，先用 `/operations/get` 查询原 ID。守护进程重启时，如果无法确认已受理操作的结果，会在操作记录中明确提示核对节点状态。

## BIRD Looking Glass

`/v2/bird/status`、`/v2/bird/protocols` 与 `/v2/bird/raw` 的 `Status`、`Protocols`、`ProtocolsAll`、`ProtocolDetail` 命令从同一份定时快照读取。协议列表接受 `includeAll` 和精确匹配的 `protocolName`。

请求头 `X-Dn42-Bird-Details: 1` 启用兼容扩展字段。快照响应包含 UTC `sampledAt` 和 `stale`。启用 `includeAll` 时，BGP 行还包含 BIRD 已报告的 `neighborAddress`、`neighborAsn` 和 `bgpState`。该请求头也会为管理员的 `/v2/daemon/config` 响应增加 `birdQuerySocketPath` 和 `birdQueryRefreshSeconds`。省略请求头可沿用旧版 JSON 响应格式。

刷新失败后，最近成功的快照仍可读取，扩展响应将返回 `stale: true`。启动时没有快照或最新快照已超过 5 分钟时，返回 `503 bird_unavailable`。

`/v2/bird/routes` 按 `table` 实时查询。可选的 IPv4 或 IPv6 CIDR `prefix` 使用 BIRD 的 `show route for` 转发查找语义。合法查询没有匹配结果时返回空列表。路由行上限 `limit` 为 1–1000，默认 200。`/v2/bird/raw` 的 `Routes`、`RouteFor`、`Interfaces`、`Memory` 命令同样实时执行。实时查询的 BIRD 响应读取上限为 1 MiB，截断时返回 `truncated: true`。实时查询的连接正忙时返回 `429 bird_query_busy`。

节点安装、换钥及恢复流程见 [运维手册](operations.md)。

收到 `RecoveryRequired` 时，守护进程保留恢复记录并暂停新写入和自动对账。已受理操作的 ID 不会因重连改变。结果查询不重发原请求。达到持久回执预算时，新写入返回 `503 operation_journal_full`，已有 ID 的查询和去重继续工作。
