# 架构

本文描述 dn42-daemon 的组件划分、数据流、应用流水线、Bird 配置生成、Native AOT 约束与节点上的状态布局。标注约定：

- **已实现**：仓库中已有代码并通过测试覆盖。
- **实现中**：接口/模型/部分实现已存在，端到端尚不可用。
- **后续**：仅有设计。

---

## 1. 组件

```
src/
├─ Dn42Daemon.Contracts        （已实现）
│    DTO、Manifest、Bird 块模型、JSON 源生成上下文、路径/网络校验、Schema 版本
├─ Dn42Daemon.Core             （已实现）
│    Bird：块合并、配置生成、落盘、`bird -p` 校验、重载、状态查询、旧 refs 导入
│    Project：项目加载/保存/导入
│    State：状态快照、generation、blob、secret、历史、审计日志
│    Planning：期望状态与差异计算
│    Networking：接口对账、多后端持久化、commit-confirm
│    Tunnels：WireGuard / GRE / IPIP
│    Process：外部进程执行器
├─ Dn42Daemon.Security
│    可选的 GnuPG 审计签名和 WireGuard 公钥派生
├─ Dn42Daemon.Client
│    SSH.NET 连接、主机密钥固定和 HTTP/JSON 调用
├─ Dn42Daemon.Daemon
│    Unix socket 对端授权、SSH stdio 桥接、/v2 API、apply 与本地控制
└─ Dn42Daemon.Frontend         （已实现）
     Avalonia 12.1.4 桌面端：项目/块编辑、Peer、变量、网络资源（接口/隧道/密钥 + 实况）、
     推送、运行状态、审计与代次、安全与诊断、设置；本地密钥仓库与 bird.conf 预览
```

依赖方向（守护进程侧）：

```
Daemon ──> Contracts
   ├─────> Core ──> Contracts
   └─────> Security ──> Contracts

Frontend ──> Contracts / Core / Security / Client
```

`Dn42Daemon.Daemon.csproj` 只引用 `Contracts`、`Core`、`Security`，因此 BouncyCastle 不会进入守护进程的 Native AOT 依赖图。`Core` 与 `Security` 只依赖 `Contracts`，便于在测试中直接实例化，不启动宿主。

---

## 2. 进程模型

- 节点的 OpenSSH 对专用账号执行固定命令。桥接进程通过 Unix socket 连接 Kestrel，守护进程无 TCP HTTP 监听。
- `ApiRouter` 从连接特性读取 Linux 对端 UID，并查询当前账号角色。root 本地管理使用独立控制 socket。
- 桌面端使用进程内 SSH.NET，通过无终端命令通道发送 HTTP/1.1 JSON。

### 并发与一致性

- 每个 apply 请求携带 `baseGeneration`；守护进程要求它与 `state.json` 的 `CurrentGeneration` **相等**，否则 409 `generation_conflict`（已实现）。
- 状态写入使用「临时文件 + `File.Move(overwrite)`」原子替换（`StateStore`、`BirdConfigApplier` 均已实现），避免半写状态。
- generation 目录为 `generations/<6 位序号>/`，保留数量由 `storage.keepGenerations` 控制；保留集合之外的 generation 目录与无引用 blob 会被清理（`StateStore.PruneGenerations`）。
- Bird 文件写入是「先写全部目标文件，再删除不在期望集合内的旧文件」删除范围**仅限** `blocks/` 与 `assets/`（见第 4 节）。
- apply 通过 `SemaphoreSlim` 串行化；同一时间只允许一个待确认的网络变更（`pending_confirmation`）。

---

## 3. 数据流

### 3.1 编辑侧（桌面端）

```
用户编辑 → 内存中的 ProjectSnapshot
  Project：dn42-project.json（名称、节点列表）
  GlobalBlocks：shared/bird/blocks.json + blocks/<id>.conf
  NodeBlocks：nodes/<node>/bird/blocks.json + blocks/<id>.conf
  NodeConfiguration：nodes/<node>/node.json（身份、接口、隧道）
  Assets：shared/bird/blocks.json#assets + assets/<id>
→ 保存：ProjectStore.Save（原子写；删除不再引用的块文件/资产文件）
→ 推送：构造 ApplyManifest（含块描述符、资源期望、blobs、secret 描述符与按需上传的 secretValues）
   WireGuard 密钥与分配单独存于项目的 .dn42-secrets/wireguard.json，旧本机密钥与节点现存值可回退使用
```

本地预览：桌面端可以按本机 `BirdRoot`（设置项，默认 `/etc/bird`）计算生成结果与哈希，**只预览不写盘**（`BirdBlocksViewModel.GeneratePreview`，已实现）；运行状态页还会把该哈希与节点 `/v2/bird/config` 的实际生成结果对比。把生成结果直接写入本机 `/etc/bird` 的「本地模式」尚未接入（后续）。

### 3.2 节点侧（守护进程）

SSH 登录 → 固定 stdio 桥接 → 管理 Unix socket → 检查对端 UID 与当前角色 → 分派 `/v2` JSON 请求。健康和节点信息与其他 API 共享此边界。

### 3.3 状态读取

```
POST /v2/status 或 /v2/state（经授权 SSH 管理通道）
 → StateStore.LoadState()：state.json
 → 返回 StateSnapshot（含 currentGeneration、blocks、assets、pending、lastApply）
```

`StateResponse.GeneratedBirdConf` 尚未填充；需要生成的配置文本时使用 `/v2/bird/config` 或读取 `/etc/bird/bird.conf`。`StateSnapshot.Drift` 由 `/v2/state|status` 实时计算，后台 `ReconcileService` 会周期修复受管 Bird 文件与 autostart 资源。

---

## 4. Bird 配置生成（已实现）

1. **合并与校验**：`BirdBlockMerger.Merge` 校验块 ID 和替换/禁用规则，`BirdConfigGenerator` 核对块与资产的哈希及字节数。
2. **展开引用并排序**：`BirdIncludePolicy.PrepareStandalone` 在引用处展开项目块和获准的节点输入，再将被引用的命名声明排在使用它们的块之前。默认顺序仍为 `(order, scope, id)`。规则细节见 [bird-blocks.md](bird-blocks.md)。
3. **校验与部署**：daemon 为同一份单文件候选运行 `bird -p`，验证通过后由 `BirdConfigApplier` 写入 `bird.conf` 和运行时资产。旧托管 `blocks/` 在首次部署单文件时清理。
4. **保存与重载**：原始块和资产保存在状态目录的内容库中，部署文件及获准节点输入的副本随代次保存。`BirdReloader` 在部署内容变化时执行 `birdc configure`，失败由应用恢复流程处理。

---

## 5. 应用流水线（已实现）

入口：`ApplyCoordinator`（`src/Dn42Daemon.Daemon/Apply/ApplyCoordinator.cs`）。

```
POST /v2/plan
  1. 校验 ApplyManifest schema、nodeName、baseGeneration（必须等于当前 generation）
  2. 解析 blob（manifest 提供或本地 blob 库命中）并校验哈希/大小
  3. 校验块 ID、替换/禁用关系、资源差异
  4. 生成 PlanResult（blocks/assets/birdConf/接口/隧道/secrets 差异、warnings）
  5. 不写盘、不创建 generation

POST /v2/validate
  6. 执行与 plan 相同的校验，并在临时目录生成 Bird 配置、运行 `bird -p`
  7. 返回 ValidateResponse（valid、messages、generatedBirdConfHash）

POST /v2/apply
  8. 再次校验 baseGeneration（串行化，SemaphoreSlim）
  9. 若已有待确认变更 → 409 pending_confirmation
 10. 若期望状态和部署内容均相同 → 直接 Succeeded（不产生新 generation）
 11. 写 secrets（secretValues）
 12. 应用接口：读取实际状态，执行增量 `ip` 命令，记录 inverse 命令
 13. 通过 `network.backend` 持久化接口（ifupdown / systemd-networkd / netplan /
     NetworkManager；runtime-only 不写；物理接口增量设置走共享 hook）
 14. 应用/删除隧道（WireGuard/GRE/IPIP，secret 从 StateStore 解析）
 15. 写 Bird 文件；birdConfHash 变化时执行 `birdc configure`
 16. 保存 generation 快照（generation.json、bird/、可选 bird-includes/）、state.json（Pending 可选）、
     history.jsonl、audit-YYYYMM.jsonl
 17. 若物理接口发生需要确认的变更：进入 AwaitingConfirmation，
     启动 commit-confirm（默认 120s）
```

操作状态机：`Queued → Validating → Applying → (AwaitingConfirmation) → Succeeded | Failed | RolledBack | RollbackFailed`。

确认与回滚：

- `POST /v2/apply/confirm`：确认待确认的网络变更，清除 `state.json#pending`，操作标记 `Succeeded`。
- 超时未确认：`CommitConfirmManager` 执行接口 inverse 命令并标记 `RolledBack`。
- `POST /v2/apply/rollback`：取消/回滚指定 `operationId` 的待确认变更。
- 应用失败时，恢复日志用于补偿接口、隧道、BIRD 文件和状态的变更。
- `POST /v2/generations/rollback` 从指定代次的原始块、资产和捕获的节点输入重建配置，生成新代次。

### 5.1 网络持久化后端

`INetworkPersistenceBackend` 只接收 `InterfaceDesired`；隧道仍由 `TunnelRegistry` 运行时管理。

```
NetworkPersistenceBackendFactory
 ├─ IfupdownBackend       /etc/network/interfaces.d + if-up.d
 ├─ SystemdNetworkdBackend /etc/systemd/network/10-dn42-*
 ├─ NetplanBackend         /etc/netplan/90-dn42-*
 ├─ NetworkManagerBackend  system-connections/dn42-*.nmconnection
 └─ RuntimeOnlyBackend     no files
```

- 虚拟接口（Dummy/Anycast）写各后端原生片段。
- 物理接口只做增量管理：共享 `network-persist.sh` 由 `dn42-daemon-network-persist.service` 在 boot 执行，NetworkManager 还会在 dispatcher `up` 事件执行；只 `ip addr replace`/MTU/up-down，不删除非 owned 地址。
- `FilePersistenceBackendBase` 负责临时文件、托管头校验、备份/回滚、stale 清理和 dry-run；`networkctl reload`/`netplan apply`/`nmcli connection up` 不会被持久化后端执行，live 变更仍由 `InterfaceManager` + commit-confirm 负责。
- 启动时 `ApplyCoordinator.InitializeAsync` 会按当前 state 重写持久化文件，因此切换后端后不必重新推送相同 manifest；无 pending 时会清理其他后端的托管文件。`/v2/diagnostics` 的 `network.inactiveFiles` 报告尚未清理的遗留文件。
- `--network-backend` 在加载配置后覆盖 `network.backend`；下游（host、coordinator、diagnostics、`/v2/daemon/config` 投影）都使用 effective 配置。

## 6. Native AOT 约束

守护进程的构建属性（`Directory.Build.props`，项目名 `Dn42Daemon.Daemon`）：

```xml
<PublishAot>true</PublishAot>
<StripSymbols>true</StripSymbols>
<InvariantGlobalization>true</InvariantGlobalization>
<JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault>
<IsAotCompatible>true</IsAotCompatible>
<EnableAotAnalyzer>true</EnableAotAnalyzer>
<EnableTrimAnalyzer>true</EnableTrimAnalyzer>
```

因此：

- **JSON 只能用源生成**：`Dn42JsonContext`（`[JsonSerializable]`）是唯一序列化入口；新增 DTO 必须同时加入上下文，否则运行时报「No JSON type info is registered」。API 层通过 `Dn42JsonContext.Default.GetTypeInfo(typeof(T))` 取 `JsonTypeInfo`。
- **无 MVC / 无 minimal API 端点扫描**：路由是手写字符串匹配（`ApiRouter`），避免基于反射的模型绑定。
- **无反序列化到 `object`/`dynamic`**，不使用 `JsonSerializer.Deserialize<T>` 的反射重载。
- OpenSSH 处理管理通道的密码学。守护进程仅在启用独立的 PGP 审计锚定时调用 GnuPG。
- **不使用 `System.CommandLine` 等反射型 CLI 框架**：`CliApplication` 手写参数解析。
- **不依赖区域设置**：数字/时间格式化显式使用 `CultureInfo.InvariantCulture`。
- **配置字段严格**：源生成选项为 `UnmappedMemberHandling.Disallow`，未知字段会导致反序列化失败（快速暴露配置错误，但升级时需注意兼容）。

### 平台

- Linux Native AOT 需在匹配目标 libc 的 Linux 环境构建。Ubuntu 使用 `clang`、`zlib1g-dev`，Alpine 使用 `clang`、`build-base`、`zlib-dev`。Windows 的 `scripts/publish-aot.ps1` 只用于 `win-x64`。
- glibc 目标为 `linux-x64`、`linux-arm64`，musl 目标为 `linux-musl-x64`、`linux-musl-arm64`。
- 桌面端不使用 AOT，按 `win-x64`/`linux-x64` 自包含发布。

---

## 7. 状态布局（节点）

`storage.root` 默认 `/var/lib/dn42-daemon`（systemd `StateDirectory=dn42-daemon`，权限 `0700`）：

```
/var/lib/dn42-daemon/
├─ state.json                    # StateSnapshot，0600；当前 generation、块/资产描述符、漂移、待确认
├─ identity/
│   ├─ node.pub.asc              # 节点 OpenPGP 公钥（ASCII armored）
│   └─ node.fingerprint          # 节点主密钥指纹（40 位十六进制大写）
├─ gnupg/                        # 专用 GNUPGHOME（0700，仅 gpg 使用）
├─ generations/
│   └─ 000001/
│       ├─ generation.json       # GenerationRecord（actor、birdConfHash、块/资产、源）
│       ├─ bird/                 # 该 generation 的单文件配置及运行时资产
│       └─ bird-includes/        # 可选，历史重放所需的节点 include 副本
├─ blobs/
│   └─ ab/ab12...                # 前端推送的原始块和资产，按 SHA-256 存储
├─ secrets/                      # 0700 目录，0600 文件；WireGuard 私钥/PSK 等
├─ history.jsonl                 # 操作历史（0600，只追加）
├─ commit-confirm.json           # 待确认网络变更（0600）
└─ audit/
    └─ audit-202611.jsonl        # 按月 JSONL，0600
```

配置默认 `/etc/dn42-daemon/daemon.json`（0600 建议，含信任/工具路径，不含私钥）。
运行时目录默认为 `/run/dn42-daemon`，保存 root 专用 `control.sock` 和隧道临时文件。SSH API 使用独立的 `/run/dn42-daemon-ssh/api.sock`。

Bird 侧布局（`bird.root` 默认 `/etc/bird`）：

```
/etc/bird/
├─ bird.conf                     # 生成的单文件配置，勿手改
└─ assets/<assetPath>            # 例如 assets/suspended_routes_custom.json
```

### 状态与回滚语义

- `StateSnapshot.CurrentGeneration` 指向当前生效的 generation；若有 `Pending`，当前代次仍待确认。
- **手工**回滚可读取 `generations/<n>/bird/` 快照重写 `/etc/bird` 再重载 Bird；blob 与旧 generation 在保留窗口内不删除，保证恢复可用。API 的 `apply/rollback` 目前只处理待确认的接口变更。
- 审计日志只追加，不随回滚删除（需要保留「发生过什么」）。

---

## 8. 失败处理

| 场景 | 行为 |
| --- | --- |
| `daemon.json` 不存在/非法 | `run` 启动前失败，退出码 1；systemd 记录日志 |
| 非回环监听但未配置 `allowedCidrs` | 配置校验失败（防止意外暴露） |
| 未知 `/v1` 路径 | 501 `not_implemented`；`/v1` 之外 404 `not_found` |
| 缺少 `X-Dn42-Client` | 400 `client_header_required` |
| 来源 IP 不在允许集合 | 403 `ip_not_allowed` |
| UID 未授权 | 连接拒绝或 403 `access_denied` |
| Bird 合并冲突（重复 ID、替换目标缺失等） | `BirdConfigurationException` → 422 `validation_failed`，写盘前失败 |
| `bird -p` 校验失败 | 422 `validation_failed`，不写盘 |
| `birdc configure` 失败 | 抛出 `BirdConfigurationException`；已写入的 Bird 文件**不会**自动恢复，操作 `Failed`，需人工从 generation 快照恢复 |
| 接口命令失败 | 已执行接口的 inverse 命令回滚，操作 `Failed` |
| 物理接口变更未在窗口内确认 | 超时执行接口回滚，操作 `RolledBack` |
| 进程崩溃 | `Restart=on-failure`；启动时恢复 `Pending` 状态并执行一次 reconcile；周期对账会修复受管文件与 autostart 资源 |

---

## 9. 相关文档

- 块模型与合并算法：[bird-blocks.md](bird-blocks.md)
- SSH 管理 API：[protocol.md](protocol.md)
- 威胁模型与加固：[security.md](security.md)
- 配置 schema：[configuration.md](configuration.md)
- 运维流程：[operations.md](operations.md)
- 迁移：[migration.md](migration.md)
- 决策记录：[adr/](adr/)
