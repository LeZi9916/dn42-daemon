# HTTP 与会话协议

本文定义桌面客户端与节点守护进程之间的 `/v1` 协议。**状态说明**：

- **已实现**：协议常量与规范字符串、HKDF 密钥派生、服务端确认值、AES-256-GCM 信封、`/v1/session` 握手、信封中间件与严格计数器、重放缓存、信任库、`/v1/identity`、`/v1/status`、`/v1/state`、`/v1/files`、`/v1/plan`、`/v1/validate`、`/v1/apply`、`/v1/operations/get`、`/v1/apply/confirm`、`/v1/apply/rollback`、`/v1/reconcile`、`/v1/generations/list|get|rollback`、`/v1/history`、`/v1/audit`、`/v1/diagnostics`、`/v1/daemon/config`、`/v1/trust/list|add|remove`、`/v1/bird/status|protocols|routes|raw|config`、`/v1/network/state`。
- **实现中**：`logging.level` 过滤、`maxTotalBytes` 强制清理。
- **已实现**：强制 X25519 临时密钥前向保密、多节点批量推送、服务端审计/锁定。
- **后续**：协议 v2（重新编号握手前缀；当前 v1 已强制临时公钥）。

客户端与服务端应严格按本文实现；任何文本编码、换行、字段顺序的偏差都会导致签名/HMAC 校验失败。

---

## 1. 传输约定

| 项 | 值 |
| --- | --- |
| 协议 | HTTP/1.1，明文 `http://`（不依赖 TLS，见 [security.md](security.md)） |
| 默认监听 | `http://127.0.0.1:8787` |
| 基础路径 | `/v1` |
| 编码 | UTF-8，JSON 属性名 camelCase |
| JSON `byte[]` 字段 | **标准 Base64**（System.Text.Json 默认，含 `=` 填充） |
| 规范字符串 / AAD / 请求头中的标识 | **Base64URL 无填充**（`-` `_`，无 `=`） |
| JSON 严格性 | 未知成员被拒绝（`UnmappedMemberHandling.Disallow`） |
| 请求体上限 | `security.maxBodyBytes`，默认 8 MiB（Kestrel `MaxRequestBodySize`） |
| 响应头 | `X-Dn42-Request-Id`、`Cache-Control: no-store`，无 `Server` 头 |
| 时钟偏差容忍 | `security.clockSkewSeconds`，默认 60 秒 |
| 握手上限 | `ProtocolConstants.MaxHandshakeLifetimeSeconds` = 120 秒 |
| 重放窗口 | `ProtocolConstants.ReplayWindowMinutes` = 10 分钟（设计） |
| 会话空闲超时 | `security.sessionIdleMinutes`，默认 15 分钟 |
| 会话最长寿命 | `security.sessionMaxHours`，默认 8 小时 |
| 凭证 | 不使用 Cookie/Bearer；使用会话 ID + 加密信封 |

### 1.1 请求头

| 头 | 说明 |
| --- | --- |
| `X-Dn42-Client: desktop` | **所有** `/v1` 请求必须携带（`/v1/health` 除外）。缺失返回 400 `client_header_required` |
| `X-Dn42-Session: <base64url(sessionId)>` | 握手后的加密请求必须携带；缺失/非法返回 401 `session_required` |
| `X-Dn42-Request-Id` | **仅响应**：服务端为每个请求生成，用于日志/审计关联 |
| `X-Dn42-Counter` | **仅响应**：服务端返回响应信封的计数器；请求计数器在信封内（`counter`），不需要请求头 |

**注意**：`X-Dn42-Client` 只是客户端类型标记，**不是**认证手段。它存在的目的是防止浏览器/未知客户端误用 API，并让实现保持在单一客户端形态上。

### 1.2 JSON 枚举值

协议 JSON 中的枚举使用 .NET 枚举名原样（PascalCase）：

- `authMethod`: `OpenPgp` | `Ssh`
- `role`: `Admin` | `ReadOnly`
- `kind`: `WireGuard` | `Gre` | `IpIp` 等

但**握手规范字符串中的认证方法名是小写**：`openpgp` | `ssh`（见 3.1）。两者不可混用。

---

## 2. 身份与信任引导

### 2.1 获取节点身份

```http
GET /v1/identity
X-Dn42-Client: desktop
```

```json
{
  "nodeName": "ca1",
  "daemonVersion": "0.2.0",
  "protocolVersion": 1,
  "apiVersion": "v1",
  "pgpFingerprint": "0123456789ABCDEF0123456789ABCDEF01234567",
  "pgpPublicKeyArmored": "-----BEGIN PGP PUBLIC KEY BLOCK-----\n...\n-----END PGP PUBLIC KEY BLOCK-----\n",
  "authMethods": ["OpenPgp"],
  "blockSchemaVersion": 1
}
```

- 指纹来自 `/var/lib/dn42-daemon/identity/node.fingerprint`，公钥来自同目录 `node.pub.asc`。
- 若尚未生成节点身份，`pgpFingerprint` 与 `pgpPublicKeyArmored` 为空串，`authMethods` 为空数组，且会话端点返回 503 `identity_unavailable`。`dn42-daemon init` 会自动生成身份（需要 `gpg`）。
- 该端点在建立会话前可用，是**唯一的信任引导入口**。

### 2.2 带外核对（必须）

客户端第一次连接某节点时必须：

1. 读取 `/v1/identity` 的 `pgpFingerprint`；
2. 通过**独立可信通道**（SSH 录节点配置管理、当面）核对：
   ```bash
   gpg --homedir /var/lib/dn42-daemon/gnupg --with-colons --fingerprint \
     | awk -F: '/^fpr:/ {print $10}'
   ```
3. 用户在客户端确认指纹后固定（pinning），之后指纹变化即拒绝连接并要求人工复核。

**不允许**「首次自动信任」（TOFU）作为默认行为：API 是明文 HTTP，首次公钥可被中间人替换。

### 2.3 信任条目（`TrustEntry`）

```json
{
  "name": "laptop",
  "method": "OpenPgp",
  "identity": "pgp:ABCDEF0123456789ABCDEF0123456789ABCDEF01",
  "role": "Admin",
  "fingerprint": "ABCDEF0123456789ABCDEF0123456789ABCDEF01",
  "addedAt": "2026-11-23T12:00:00+00:00"
}
```

| 字段 | 说明 |
| --- | --- |
| `name` | 显示名 |
| `method` | `OpenPgp` 或 `Ssh` |
| `identity` | **带前缀的标识**：PGP 为 `pgp:<40 位指纹>`，SSH 为 `ssh:<principal>`；握手 `clientIdentity` 必须完全一致 |
| `role` | `Admin`（可 apply/confirm/rollback）或 `ReadOnly`（仅查询） |
| `fingerprint` | PGP 主密钥指纹；SSH 时为公钥的 `SHA256:...` 指纹（用于固定） |
| `addedAt` | 加入时间 |

存储位置：`<storage.root>/trusted/`：

```
trusted/
├─ trust.json       # TrustStoreDocument：entries
└─ ssh/             # SSH 公钥（按指纹命名/引用）
```

信任库版本（内容哈希）变化会使现有会话失效（`ITrustStore.Version`）。CLI：

```bash
# PGP：导入公钥并登记身份 pgp:<fingerprint>
dn42-daemon trust add --type pgp --name laptop --role admin --file client.pub.asc

# SSH：登记身份 ssh:<principal> 并保存公钥
dn42-daemon trust add --type ssh --name alice --role readonly \
  --principal alice --file ~/.ssh/id_ed25519.pub

# 查看 / 移除
dn42-daemon trust list
dn42-daemon trust remove --type pgp --identity pgp:<FINGERPRINT>
```

- OpenPGP 客户端密钥会导入节点专用 keyring（`<storage>/gnupg`）。
- SSH 客户端使用 `ssh-keygen -Y verify`，节点以内存中的 `allowed_signers` 内容校验（命名空间固定 `dn42-daemon`），不依赖 `~/.ssh/authorized_keys`。

---

## 3. 会话握手（已实现）

端点：`POST /v1/session`，`Content-Type: application/json`，**不加密**，但携带 `X-Dn42-Client: desktop`。成功时响应头包含 `X-Dn42-Session: <base64url(sessionId)>`。

### 3.1 请求

```json
{
  "v": 1,
  "authMethod": "OpenPgp",
  "clientIdentity": "pgp:ABCDEF0123456789ABCDEF0123456789ABCDEF01",
  "sessionId": "AAECAwQFBgcICQoLDA0ODw==",
  "clientNonce": "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
  "issuedAt": 1795000000,
  "expiresAt": 1795000120,
  "encryptedSessionKey": "<OpenPGP ciphertext, standard Base64>",
  "clientEphemeralPublicKey": "<32-byte X25519 public key, standard Base64>",
  "signature": "<detached signature, standard Base64>"
}
```

> JSON 中的 `byte[]` 由 System.Text.Json 编码为**标准 Base64**（可能含 `+`、`/`、`=`）；下文的规范字符串、AAD 与 `X-Dn42-Session` 头使用**无填充 Base64URL**。两者不可混用。

- `sessionId`：16 字节随机（`SessionIdBytes`），必须未在重放窗口内出现过。
- `clientNonce`：32 字节随机（`NonceBytes`）。
- `clientIdentity`：必须是信任库条目的 `Identity` 原文（`pgp:<FPR>` 或 `ssh:<principal>`），且参与签名。
- `issuedAt`/`expiresAt`：Unix 秒；`expiresAt - issuedAt ≤ 120`；服务端按 `clockSkewSeconds` 校验当前时间落在区间内。
- `encryptedSessionKey`：把 **`SessionKeyPayload` 的规范 JSON** 用节点 PGP 公钥加密后的字节（OpenPGP，二进制或装甲均可）。**两种认证方式都用 PGP 加密**；服务端为兼容旧客户端，允许 SSH 认证时该字段直接是明文 JSON（首字节 `{`），新客户端不应使用该路径。
- `clientEphemeralPublicKey`：客户端临时 X25519 公钥（32 字节，必填），参与签名；服务端必须返回临时公钥并启用前向保密。缺失或长度错误时拒绝握手。
- `signature`：对 3.2 的规范握手字节做**裸分离签名**：
  - `OpenPgp`：`gpg --detach-sign`，签名者指纹必须等于信任条目的 `fingerprint`。
  - `Ssh`：`ssh-keygen -Y sign -n dn42-daemon`（SSHSIG，命名空间 `dn42-daemon`）。

#### SessionKeyPayload（明文，加密前）

```json
{
  "v": 1,
  "sessionId": "AAECAwQFBgcICQoLDA0ODw==",
  "sessionKey": "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
  "clientNonce": "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
  "clientIdentity": "pgp:ABCDEF0123456789ABCDEF0123456789ABCDEF01",
  "issuedAt": 1795000000,
  "expiresAt": 1795000120,
  "nodeName": "ca1"
}
```

服务端必须校验：`sessionId`/`clientNonce`/`clientIdentity`/`issuedAt`/`expiresAt` 与请求体一致、`sessionKey` 恰好 32 字节且非全零、`nodeName` 等于本节点、时间窗口有效、该 `sessionId`/签名未在重放窗口内使用。

### 3.2 规范握手字节（签名对象）

UTF-8，字段按下列顺序，**每行以 `\n` 结尾（最后一行也有）**：

```
dn42-daemon-session-v1\n
<base64url(sessionId)>\n
<base64url(clientNonce)>\n
<issuedAt 十进制>\n
<expiresAt 十进制>\n
<openpgp|ssh>\n
<clientIdentity>\n
<nodeName>\n
<base64url(SHA-256(encryptedSessionKey))>\n
<base64url(clientEphemeralPublicKey)>\n
```

- 第一行是 `ProtocolConstants.HandshakePrefix` = `dn42-daemon-session-v1`。
- `issuedAt`/`expiresAt` 使用不定长十进制、`InvariantCulture`、无前导零、无符号。
- 认证方法名固定小写；`NodeName` 为服务端节点名（客户端必须已知目标节点名，通常来自连接配置）。
- 时间戳行与 `clientIdentity`、`nodeName` 原样拼接，**不做转义**；因此这几项不得包含 `\n`/`\r`。

等价参考实现（C#，与 `SessionCanonicalizer` 一致）：

```csharp
var lines = new[]
{
    "dn42-daemon-session-v1",
    Base64Url.Encode(sessionId),
    Base64Url.Encode(clientNonce),
    issuedAt.ToString(CultureInfo.InvariantCulture),
    expiresAt.ToString(CultureInfo.InvariantCulture),
    authMethod == AuthenticationMethod.OpenPgp ? "openpgp" : "ssh",
    clientIdentity,
    nodeName,
    Base64Url.Encode(SHA256.HashData(encryptedSessionKey)),
};
if (clientEphemeralPublicKey.Length > 0)
{
    lines = [.. lines, Base64Url.Encode(clientEphemeralPublicKey)];
}
var handshake = Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n");
var transcriptHash = SHA256.HashData(handshake);
```

### 3.3 服务端响应

```json
{
  "v": 1,
  "sessionId": "AAECAwQFBgcICQoLDA0ODw==",
  "serverNonce": "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
  "serverEphemeralPublicKey": "<32-byte X25519 public key, standard Base64>",
  "serverIdentity": "pgp:ABCDEF0123456789ABCDEF0123456789ABCDEF01",
  "issuedAt": 1795000001,
  "expiresAt": 1795003601,
  "hmac": "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=",
  "signature": "<detached signature, standard Base64>"
}
```

| 字段 | 说明 |
| --- | --- |
| `serverNonce` | 32 字节随机 |
| `serverEphemeralPublicKey` | 服务端临时 X25519 公钥；客户端请求带临时公钥时必填，参与响应签名 |
| `serverIdentity` | `pgp:<节点指纹>`；客户端应校验前缀并与固定指纹比较 |
| `issuedAt`/`expiresAt` | 会话有效期（受 `sessionIdleMinutes`/`sessionMaxHours` 限制） |
| `hmac` | 服务确认：`HMAC-SHA256(sessionKey, serverConfirm)`，见 3.4 |
| `signature` | 服务端对 3.5 响应规范字节的分离签名（节点 PGP 密钥）；客户端用已固定公钥验证 |

### 3.4 密钥派生与服务端确认

```
transcriptHash = SHA-256(握手规范字节)

# 强制 X25519 临时密钥协商：
effectiveSessionKey = HKDF-SHA256(ikm = payload.sessionKey,
    salt = X25519(clientEphemeralPrivate, serverEphemeralPublic),
    info = "dn42-daemon/v1/x25519", L = 32)

k_c2s = HKDF-SHA256(ikm = effectiveSessionKey, salt = transcriptHash,
                    info = "dn42-daemon/v1/c2s", L = 32)
k_s2c = HKDF-SHA256(ikm = effectiveSessionKey, salt = transcriptHash,
                    info = "dn42-daemon/v1/s2c", L = 32)

serverConfirm = HMAC-SHA256(effectiveSessionKey,
    "server-confirm\n" + base64url(transcriptHash) + "\n" + base64url(serverNonce))
```

- `server-confirm` 字符串**没有末尾换行**。
- 客户端必须用常量时间比较 `serverConfirm` 与响应的 `hmac`；不匹配立即终止，不发送任何加密请求。
- 方向键不能互换：客户端用 `k_c2s` 加密请求、`k_s2c` 解密响应；服务端相反。

### 3.5 响应规范字节（服务端签名对象）

```
dn42-daemon-session-response-v1\n
<base64url(sessionId)>\n
<base64url(serverNonce)>\n
<base64url(hmac)>\n
<base64url(transcriptHash)>\n
<base64url(serverEphemeralPublicKey)>\n
```

- 第一行是 `ResponsePrefix` = `dn42-daemon-session-response-v1`。
- **`serverIdentity` 不参与**响应规范字节（仅用于校验节点名），这与 `SessionCanonicalizer.BuildResponseBytes` 的实现一致。
- 客户端重算 `transcriptHash` 并检查与响应中的 `base64url(transcriptHash)` 行一致（服务端也据此证明它看到了同一份握手）。

### 3.6 客户端校验清单

1. `sessionId` 与请求一致；
2. `serverIdentity` 为 `pgp:<node fingerprint>` 且指纹等于固定值；
3. `issuedAt`/`expiresAt` 合理（未过期、寿命不超上限）；
4. `hmac` 与本地计算一致（常量时间）；
5. 响应签名（若存在）的公钥指纹等于固定值；
6. 任一步失败 → 清空会话密钥、丢弃会话、报告错误，不重试自动信任。

---

## 4. 加密信封

所有会话建立后的 `/v1` 请求/响应体使用 AES-256-GCM 信封。

### 4.1 信封结构

```json
{
  "v": 1,
  "sid": "AAECAwQFBgcICQoLDA0ODw",
  "counter": 7,
  "requestId": "8f14e45fceea167a5a36dedd4bea2543",
  "ciphertext": "<standard Base64>",
  "tag": "<standard Base64, 16 bytes>"
}
```

### 4.2 Nonce

12 字节：

```
uint32 BE(direction) || int64 BE(counter)
```

- `direction`：`0` = client→server，`1` = server→client。
- `counter`：每个方向独立的、从 0 开始严格递增的整数。
- 同一会话同一方向**绝不重复**使用 (direction, counter)。

### 4.3 AAD

UTF-8，六个字段用单个 `\n` 连接，**无末尾换行**：

```
{v}\n{base64url(sid)}\n{counter}\n{method}\n{path}\n{requestId}
```

示例（method `POST`，path `/v1/apply`，v=1，counter=7，sid=`AAECAwQFBgcICQoLDA0ODw`，rid=`8f14...`）：

```
1
AAECAwQFBgcICQoLDA0ODw
7
POST
/v1/apply
8f14e45fceea167a5a36dedd4bea2543
```

- `method` 必须大写（如 `GET`、`POST`）。
- `path` 是**请求路径，不含查询串**；带查询参数的端点应把查询串纳入 path 或改用请求体（设计约定：当前端点均无查询串）。
- 三个文本字段不得包含 `\r`/`\n`，实现会拒绝（`EnvelopeCrypto.IsSafeLineValue`）。

### 4.4 计数器与重放

服务端（已实现）对每个会话维护 `NextRequestCounter`/`NextResponseCounter`，均从 0 开始：

- 请求信封的 `counter` 必须**恰好等于** `NextRequestCounter`（不接受跳号、乱序或回退）；成功后 +1；响应计数器同理；
- 客户端每次请求使用自己的 `NextRequestCounter`，成功后递增；
- 认证失败/解密失败不递增计数器；
- 会话 ID 与签名哈希进入 10 分钟重放缓存，重复握手返回 `replay_detected`；
- 同时最多 `MaxSessions=256` 个会话，超出返回 `too_many_sessions`；
- 认证失败统一返回 401 且不区分具体原因之外的领域错误码（见 6.2）。

### 4.5 加密步骤（参考）

```csharp
var key = keyC2s;                                  // 32 bytes
var nonce = new byte[12];
BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(0, 4), 0);      // c2s
BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4, 8), counter);
var aad = Encoding.UTF8.GetBytes($"{v}\n{Base64Url.Encode(sid)}\n{counter}\n{method}\n{path}\n{requestId}");
using var aes = new AesGcm(key, tagSizeInBytes: 16);
aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
```

---

## 5. 端点

所有受保护的请求/响应体都是 `EncryptedEnvelope`（见第 4 节），HTTP 方法统一为 `POST`。`/v1/health`、`/v1/identity`、`/v1/session` 是仅有的明文端点。

### 5.1 明文端点

| 方法 | 路径 | 要求 | 响应 |
| --- | --- | --- | --- |
| GET | `/v1/health` | 无请求头（仍受 IP 允许列表限制） | `{ "status": "ok", "version": "0.2.0" }` |
| GET | `/v1/identity` | `X-Dn42-Client` | `IdentityResponse`（见 2.1） |
| POST | `/v1/session` | `X-Dn42-Client`，请求体为 `SessionRequest` | `SessionResponse`，响应头 `X-Dn42-Session` |

`/v1/health` 不暴露节点名、指纹等信息。

### 5.2 加密端点（已实现）

下表请求体均为 `EncryptedEnvelope`；响应成功时为加密信封。**需 Admin 的端点**：`/v1/apply`、`/v1/apply/confirm`、`/v1/apply/rollback`、`/v1/generations/rollback`、`/v1/reconcile`、`/v1/audit`、`/v1/diagnostics`、`/v1/daemon/config`、`/v1/trust/*`；其余端点接受任意已认证会话（`ReadOnly` 可查询）。

| 方法 | 路径 | 用途 | 请求模型 → 响应模型 |
| --- | --- | --- | --- |
| POST | `/v1/session/logout` | 撤销当前会话（先封包后撤销） | — / `EmptyRequest` → `AckResponse` |
| POST | `/v1/status` | 状态快照 | `StateRequest` → `StateResponse` |
| POST | `/v1/state` | 状态快照（与 `/v1/status` 相同） | `StateRequest` → `StateResponse` |
| POST | `/v1/files` | 按 SHA-256 批量获取已有 blob | `FilesRequest` → `FilesResponse` |
| POST | `/v1/plan` | 计算计划，不落盘 | `PlanRequest` → `PlanResponse` |
| POST | `/v1/validate` | 校验 manifest 与 Bird 语法（`bird -p`） | `ValidateRequest` → `ValidateResponse` |
| POST | `/v1/apply` | 应用 manifest（需 Admin） | `ApplyRequest` → `ApplyResponse` |
| POST | `/v1/operations/get` | 查询操作 | `OperationRequest` → `OperationResponse` |
| POST | `/v1/apply/confirm` | 确认待确认的网络变更（需 Admin） | `ConfirmRequest` → `OperationResponse` |
| POST | `/v1/apply/rollback` | 取消待确认变更并执行接口回滚命令（需 Admin） | `RollbackRequest`（必须带 `operationId`）→ `RollbackResponse` |
| POST | `/v1/reconcile` | 手动对账，修复受管 Bird 文件与 autostart 接口/隧道（需 Admin） | `EmptyRequest` → `ReconcileResponse` |
| POST | `/v1/generations/list` | 历史代次元数据（最新在前） | `GenerationsRequest` → `GenerationsResponse` |
| POST | `/v1/generations/get` | 单个代次的块/资产描述符（内容再用 `/v1/files` 拉取） | `GenerationRequest` → `GenerationRecord` |
| POST | `/v1/generations/rollback` | 以历史 generation 的块/资源重新 apply（需 Admin） | `RollbackRequest`（必须带 `generation`）→ `OperationResponse` |
| POST | `/v1/history` | 操作历史 | `HistoryRequest` → `HistoryResponse` |
| POST | `/v1/audit` | 审计日志（需 Admin，按 `yyyyMM` 月份） | `AuditRequest` → `AuditResponse` |
| POST | `/v1/diagnostics` | 配置/路径/工具检查（需 Admin） | `EmptyRequest` → `DiagnosticsResponse` |
| POST | `/v1/daemon/config` | 生效配置只读视图（需 Admin，不含密钥材料） | `EmptyRequest` → `DaemonConfigView` |
| POST | `/v1/trust/list` | 信任条目（需 Admin） | `EmptyRequest` → `TrustListResponse` |
| POST | `/v1/trust/add` | 新增信任条目（需 Admin；PGP 会导入公钥取指纹） | `TrustAddRequest` → `TrustMutationResponse` |
| POST | `/v1/trust/remove` | 删除信任条目（需 Admin） | `TrustRemoveRequest` → `TrustMutationResponse` |
| POST | `/v1/bird/config` | 当前 generation 生成的 `bird.conf` | `BirdStatusRequest` → `GeneratedBirdConfResponse` |
| POST | `/v1/network/state` | 接口/隧道 live 状态 | `StateRequest` → `NetworkStateResponse` |
| POST | `/v1/bird/status` | `birdc show status` | `BirdStatusRequest` → `BirdStatusResponse` |
| POST | `/v1/bird/protocols` | `birdc show protocols [all] [name]` | `BirdProtocolsRequest` → `BirdProtocolsResponse` |
| POST | `/v1/bird/routes` | 路由查询（可截断） | `BirdRoutesRequest` → `BirdRoutesResponse` |
| POST | `/v1/bird/raw` | 白名单只读命令 | `BirdRawRequest` → `BirdRawResponse` |

说明：

- `StateResponse.GeneratedBirdConf` 字段目前为空串；读取生成配置请使用 `/v1/bird/config` 或查看节点 `/etc/bird/bird.conf`。
- `/v1/apply/rollback` 仅撤销**待确认的网络接口变更**；把 Bird 块/资源恢复到历史 generation 请使用 `/v1/generations/rollback`（见 8 节）。
- `/v1/session/logout` 先加密确认响应、再撤销会话：撤销后该会话无法再封包，因此顺序不可交换。
- **信任变更的会话语义**：`/v1/trust/add|remove` 成功后信任库 `version` 提升，所有会话在下一次请求时因 `trust_changed` 失效；**执行该请求的会话会被重新对齐到新版本**并正常返回响应，其他客户端需重新连接。
- `/v1/generations/list|get` 只返回元数据与描述符；块/资产内容仍需通过 `/v1/files` 按 SHA-256 拉取（代次被保留策略清理后内容会缺失）。
- `/v1/reconcile` 与 `apply` 共用同一把串行闸门：节点正在 apply 时该请求会等待，客户端应设置超时并提示稍后重试。
- `/v1/bird/raw` 只接受枚举 `BirdCommandKind` 中定义的只读命令。
- 限流：握手 5 次/分钟/IP，其他 120 次/分钟/IP 或会话；超限返回 429 + `Retry-After`。

### 5.3 未匹配路径

- `/v1/*` 未匹配：解密后返回 501 `not_implemented`。
- `/v1` 之外：404 `not_found`（明文）。
- 所有已实现端点均使用 `POST` + 加密信封；`/v1/health`/`/v1/identity` 例外。

---

## 6. 错误响应

统一结构（明文与加密响应使用同一 schema）：

```json
{
  "code": "validation_failed",
  "message": "Human readable message.",
  "requestId": "8f14e45fceea167a5a36dedd4bea2543",
  "details": []
}
```

`ErrorResponse.Code` 是稳定的机器可读标识；`message` 可读但客户端不应依赖其文本；`requestId` 用于与审计/服务日志关联。`details` 目前保留为空。

**加密边界（当前实现）**：会话建立前的错误、握手失败、`/v1/health|identity` 错误是明文；信封打开后的成功响应、`forbidden`、`not_implemented` 是加密信封；而 `ApplyException`、Bird 不可用、内部异常等业务错误通过 `WriteErrorAsync` 以**明文**返回。客户端必须同时处理两种形态（见 [limitations.md](limitations.md)）。

### 6.1 传输/会话错误（明文）

| HTTP | `code` | 场景 |
| --- | --- | --- |
| 403 | `ip_not_allowed` | 来源不在 `allowedCidrs` 且非回环 |
| 400 | `client_header_required` | 缺少/错误的 `X-Dn42-Client` |
| 400 | `invalid_json` | 请求体缺失或不是合法 JSON |
| 413 | `body_too_large` | 超过 `security.maxBodyBytes` |
| 401 | `session_required` | 缺少或非法的 `X-Dn42-Session` |
| 503 | `identity_unavailable` | 节点 PGP 身份未初始化（无会话服务） |
| 404 | `not_found` | `/v1` 之外的路径 |
| 500 | `internal_error` | 未处理异常（响应不带堆栈） |

### 6.2 握手失败（HTTP 401）

`SessionFailureReason` 映射为：

| `code` | 含义 |
| --- | --- |
| `untrusted_identity` | `clientIdentity` 不在信任库 |
| `signature_invalid` | 分离签名/SSHSIG 校验失败 |
| `replay_detected` | 会话 ID 或签名在重放窗口内重复 |
| `too_many_sessions` | 超过 256 个活动会话 |
| `session_unknown` / `session_expired` | 会话不存在/过期 |
| `trust_changed` | 信任库版本变化，会话失效 |
| `counter_rejected` | 信封计数器不等于期望值 |
| `decryption_failed` / `envelope_invalid` | 信封解密/AAD/字段非法 |
| `request_expired` / `request_not_yet_valid` | 握手时间戳越界 |
| `payload_decrypt_failed` / `payload_invalid` / `payload_mismatch` | `SessionKeyPayload` 解密/校验失败 |
| `payload_too_large` | 加密载荷超过限制 |
| `signing_failed` | 服务端响应签名失败 |
| `internal_error` | 其他内部错误 |

### 6.3 业务错误（加密或明文，见上）

| HTTP | `code` | 场景 |
| --- | --- | --- |
| 403 | `forbidden` | Admin 端点（`apply`/`confirm`/`rollback`/`generations/rollback`/`reconcile`/`audit`/`diagnostics`/`daemon/config`/`trust/*`）遇到只读会话（加密） |
| 404 | `operation_not_found` | 操作 ID 不存在（明文） |
| 404 | `generation_not_found` | 代次已被保留策略清理（加密） |
| 409 | `generation_conflict` | `baseGeneration` 与当前 generation 不一致（明文） |
| 409 | `pending_confirmation` | 已有待确认的网络变更（明文） |
| 409 | `drift_detected` | 漂移检测拒绝（预留）（明文） |
| 422 | `validation_failed` | Bird 语法/合并校验失败（明文） |
| 422 | `invalid_manifest` / `schema_unsupported` | manifest 版本/节点不匹配（明文） |
| 422 | `invalid_blob` | blob 哈希/内容不一致（明文） |
| 422 | `missing_secret` | 隧道引用的密钥既未声明也未存储（明文） |
| 400 | `missing_blob` | 缺少块/资产内容（明文） |
| 400 | `node_mismatch` | manifest 节点名不匹配（明文） |
| 503 | `bird_unavailable` | `birdc` 不可用（明文） |
| 503 | `trust_store_unavailable` | 节点未初始化信任库/身份（加密） |
| 503 | `diagnostics_failed` | daemon 未提供诊断服务（加密） |
| 501 | `not_implemented` | 未接入端点（加密） |
| 500 | `seal_failed` | 响应加密失败（明文） |

---

## 7. 版本与兼容

- `ProtocolConstants.Version = 1`，`ApiVersion = "v1"`。
- 破坏性变更必须升 `v` 与握手前缀（`dn42-daemon-session-v2`），并保留旧端点至少一个大版本。
- 客户端应读取 `/v1/health` 的 `version` 与 `/v1/identity` 的 `protocolVersion`，版本不匹配时给出明确提示而不是静默降级。
- `IdentityResponse.BlockSchemaVersion` 用于提示项目块 schema 兼容性。

---

## 8. 已知限制

- **无 TLS**：机密性依赖信封与会话密钥；握手阶段（公钥、sessionId、nonce、客户端标识）明文可被观察，但签名/加密可防篡改。
- **X25519 前向保密**：`SessionRequest.ClientEphemeralPublicKey` 与 `SessionResponse.ServerEphemeralPublicKey` 参与规范字符串签名；会话密钥为 `HKDF(payloadSessionKey, salt = X25519 shared secret, info = "dn42-daemon/v1/x25519")`。临时私钥不落盘。见 [security.md](security.md#7-已知限制)。
- **单客户端形态**：`X-Dn42-Client: desktop` 是硬性要求，无浏览器/移动端支持。
- **错误响应形态不统一**：业务错误目前以明文 `ErrorResponse` 返回（见 6 节），客户端需兼容。
- **`/v1/files` 只返回已有 blob**：新内容仍需随 manifest 提交。
- **回滚范围有限**：`/v1/apply/rollback` 只撤销待确认的接口变更；Bird 块/generation 的历史恢复使用 `/v1/generations/rollback`。
- **审计远端锚点**：`auditAnchor.endpoint` 接收 `AuditAnchorDocument`，签名对象为 `dn42-daemon-audit-anchor-v1` 规范字节；详见 `docs/operations.md`。

---

## 9. 实现索引

| 内容 | 位置 |
| --- | --- |
| 常量、模型 | `src/Dn42Daemon.Contracts/Protocol/SessionProtocol.cs` |
| 规范字符串 | `src/Dn42Daemon.Security/Protocol/SessionCanonicalizer.cs` |
| HKDF 派生/确认值 | `src/Dn42Daemon.Security/Protocol/SessionKeyDerivation.cs` |
| 会话服务、重放缓存 | `src/Dn42Daemon.Security/Sessions/` |
| 信任库 | `src/Dn42Daemon.Security/Trust/TrustStore.cs` |
| AES-GCM 信封 | `src/Dn42Daemon.Security/Cryptography/EnvelopeCrypto.cs` |
| Base64URL | `src/Dn42Daemon.Contracts/Encoding/Base64Url.cs` |
| gpg / ssh-keygen | `src/Dn42Daemon.Security/Gpg/`、`src/Dn42Daemon.Security/Ssh/` |
| apply/plan 编排 | `src/Dn42Daemon.Daemon/Apply/ApplyCoordinator.cs` |
| 路由与错误响应 | `src/Dn42Daemon.Daemon/Api/ApiRouter.cs` |
| 客户端实现 | `src/Dn42Daemon.Client/DaemonClient.cs` |
| IP 访问控制 | `src/Dn42Daemon.Daemon/Hosting/IpAccessControl.cs` |
