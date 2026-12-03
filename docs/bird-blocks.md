# Bird 配置块

dn42-daemon 不再把整份 Bird 配置当作一个文件，而是拆成**带顺序的顶层片段**（block），由守护进程合并并按依赖生成单个 `bird.conf`。本文说明块模型、合并算法、节点替换/禁用规则、生成结果与旧配置迁移规则。

---

## 1. 模型

### 1.1 块定义（`BirdBlockDefinition`）

```json
{
  "id": "global.functions",
  "title": "conf.d/functions.conf",
  "kind": "Functions",
  "order": 60,
  "enabled": true,
  "replacesGlobalBlockId": null
}
```

| 字段 | 说明 |
| --- | --- |
| `id` | 块标识，必须匹配 `^[a-z0-9][a-z0-9._-]{0,63}$`，在**同一作用域内**唯一 |
| `title` | 展示名，仅用于 UI/审计，不参与生成 |
| `kind` | `Defines` / `Tables` / `Functions` / `Filters` / `Template` / `Protocol` / `Peer` / `Raw`，仅用于分类与编辑器模板 |
| `order` | 合并排序主键，整数，越小越靠前，默认 `0` |
| `enabled` | 默认 `true`；`false` 的块不参与生成 |
| `replacesGlobalBlockId` | 仅节点块可用：声明「替换某个全局块」 |

块的**正文**不在 JSON 里，而是独立文件：

- 全局块：`<project>/shared/bird/blocks/<id>.conf`
- 节点块：`<project>/nodes/<node>/bird/blocks/<id>.conf`

作用域（global / node）由所在文件位置决定，`BirdBlockDefinition` 本身没有 `scope` 字段。

### 1.2 块集合（`blocks.json`）

共享目录 `<project>/shared/bird/blocks.json`：

```json
{
  "schemaVersion": 1,
  "blocks": [
    { "id": "global.dn42net", "title": "conf.d/dn42net.conf", "kind": "Defines", "order": 20, "enabled": true },
    { "id": "global.functions", "title": "conf.d/functions.conf", "kind": "Functions", "order": 60, "enabled": true }
  ],
  "assets": [
    { "id": "legacy.suspended_routes_custom", "path": "assets/suspended_routes_custom.json" }
  ],
  "disabledGlobalBlockIds": []
}
```

节点目录 `<project>/nodes/<node>/bird/blocks.json`：

```json
{
  "schemaVersion": 1,
  "blocks": [
    {
      "id": "node.id",
      "title": "ca1 identity",
      "kind": "Defines",
      "order": 10,
      "enabled": true
    },
    {
      "id": "node.static.announced_route_v4.conf",
      "title": "ca1 announced_route_v4.conf",
      "kind": "Protocol",
      "order": 180,
      "enabled": true,
      "replacesGlobalBlockId": null
    }
  ],
  "disabledGlobalBlockIds": ["global.pipe"]
}
```

字段说明：

- `schemaVersion` 必须为 `1`（`SchemaVersions.BirdBlocks`）。
- `disabledGlobalBlockIds` 只对节点集合有意义：该节点不启用所列全局块。
- `assets` 只在共享集合中定义；资产路径必须以 `assets/` 开头。
- JSON 属性名为 camelCase，**未知字段会被拒绝**（源生成 `UnmappedMemberHandling.Disallow`）。

### 1.3 资产（`BirdAssetDefinition`）

非 `.conf` 的配套文件（如 `suspended_routes_custom.json`），按 `path`（`assets/...`）落到 `/etc/bird/assets/...`，可由块内容引用。作为 include 输入的资产会在引用处展开，资产仍按其原始路径部署。

### 1.4 参数化 Peer 模板

在「Bird 配置块 → Peer 模板」中新增共享模板或节点模板。新建或编辑 Peer 时，可选用项目共享模板和所属节点的模板。选「空白 Peer」可直接创建普通 Peer。模板和关联数据保存在共享 `bird/blocks.json` 的可选 `peerTemplates` 字段，下发时按目标节点展开为普通的 BGP 配置。

以下示例沿用已有的原生 `template bgp dnpeers`，包括它的 BFD、路由表、扩展下一跳和通道设置。把原生模板保存在常规的 `Template` 配置块，再在「Peer 模板」页签新增一个名为「DN42 双栈 Peer」的参数化模板，使用下面的变量和正文。项目需要有示例用到的 `dn42_route_default_import` 与 `dn42_route_default_export` 过滤函数，以及 `NODE_REGION` 和 `NODE_COUNTRY` 常量。

| 变量 | 默认值 | 示例填写值 |
| --- | --- | --- |
| `REMOTE_AS` | 必填 | `4242420028` |
| `REMOTE_IP` | 必填 | `fe80::28` |
| `LINK_INTERFACE` | 必填 | `0028-cn-can` |
| `POLICY_ARG1` | `2` | 使用默认值 |
| `POLICY_ARG3` | `34` | 使用默认值 |
| `MIN_BANDWIDTH` | `{{NODE_MIN_BANDWIDTH}}` | 使用当前节点的值 |

```bird
protocol bgp DN42_{{peer.REMOTE_AS}}_CN_v6 from dnpeers {
    neighbor {{peer.REMOTE_IP}} % '{{peer.LINK_INTERFACE}}' as {{peer.REMOTE_AS}};

    ipv4 {
        import where dn42_route_default_import({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
        export where dn42_route_default_export({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
    };

    ipv6 {
        import where dn42_route_default_import({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
        export where dn42_route_default_export({{peer.POLICY_ARG1}}, {{peer.MIN_BANDWIDTH}}, {{peer.POLICY_ARG3}}, NODE_REGION, NODE_COUNTRY, {{peer.REMOTE_AS}});
    };
}
```

选择模板后只填写一次远端 ASN。生成预览会把该值同时写入协议名、邻居声明和四处策略调用。模板参数用 `{{peer.NAME}}` 引用，正文、默认值和覆盖值中可用 `{{NAME}}` 引用节点变量。取消「覆盖默认值」会恢复使用模板值。

关联 Peer 可以保留自己的 BIRD 正文修改。编辑器显示带占位符的正文和目标节点的生成预览。在关联 Peer 编辑器中，可以从「Peer 模板」下拉框切换到项目共享模板或当前节点的模板。首次选中新模板时会载入它的正文和默认值，并带入同名变量已填写的覆盖值。切回已选过的模板可恢复本次编辑的草稿。确认生成预览后点击「应用 Peer」保存关联。

更新模板时，独立的文本修改自动合并，重叠修改可逐段选择模板版本、Peer 版本或手动合并。模板保存前验证每个关联 Peer，错误会列出节点和 Peer。模板被引用时，需要先把关联 Peer 切换到其他模板或删除这些 Peer，才能删除模板。

---

## 2. 合并算法

实现：`src/Dn42Daemon.Core/Bird/BirdBlockMerger.cs`（已实现）。

### 2.1 输入

- 该节点视角下的全部块：全局块 + 该节点的节点块（桌面端组装，守护进程只接受描述符）。
- `disabledGlobalBlockIds`：该节点要禁用的全局块。
- 每个块的 `sha256` 与 `size` 必须与随请求提交的 blob 一致。

### 2.2 校验（失败即中止）

按顺序执行，任一失败抛 `BirdConfigurationException`：

1. 块 ID 非法 → 失败。
2. 块 ID 重复 → 失败。
3. **全局块**设置了 `replacesGlobalBlockId` → 失败（只有节点块能替换）。
4. `sha256` 不是 64 位小写十六进制，或 `size < 0` → 失败。
5. `disabledGlobalBlockIds` 中的 ID 不存在，或存在但不是全局块 → 失败；重复列出 → **警告**。
6. 节点块的 `replacesGlobalBlockId` 指向不存在的全局块 → 失败。
7. 被替换的目标同时出现在 `disabledGlobalBlockIds` 中 → 失败。
8. 多个**启用**的节点块替换同一个全局块 → 失败。
9. 合并后没有任何启用块 → 失败。

以下情况只产生警告：同一 `order` 被多个块使用（提示顺序不确定，按下一节的稳定规则排序）。

### 2.3 筛选

1. `enabled == false` 的块直接排除（节点块即使声明替换，也不会占用「替换者」名额）。
2. 全局块若命中 `disabledGlobalBlockIds`，排除。
3. 全局块若被某个**启用**的节点块替换，排除（由节点块顶上）。

### 2.4 排序（默认顺序）

```
order 升序
  → 同 order 时 scope：Global(0) 在 Node(1) 之前
    → 同 order 同 scope 时 id 的序数（Ordinal）升序
```

因此：

- 没有依赖冲突时，不同 `order` 的块按 `order` 排序。
- 相同 `order` 的全局块总是排在节点块前面。
- 相同 `order` 的同类块按 ID 字典序稳定排列，保证「同样的输入产生同样的 `bird.conf`」（便于哈希比较与回滚）。

### 2.5 生成

守护进程先展开每条允许的 include。被其他块直接或间接引用的块只在引用处展开，不会再次作为顶层块生成。生成器还会识别块之间对常量、函数、过滤器、路由表及协议模板等命名符号的引用，让被引用的声明先出现。没有依赖冲突的块沿用默认排序；引用成环时，校验会拒绝该配置。

```bird
# Generated by dn42-daemon. Do not edit.

# 010 global global.dn42net
define OWNAS = 4242423377;

# 020 node node.id
router id 192.0.2.1;
```

`storage.root`（默认 `/var/lib/dn42-daemon`）保留原始块、资产和资源声明。生成的单文件及其 SHA-256 随代次保存，`state.json` 指向当前代次。升级前的已应用配置会继续使用原先的代次文件，直到下一次推送或历史代次重放生成单文件。

### 2.6 节点单独维护的 include

需要保留节点本机的 BIRD 文件时，在 root 管理的 `daemon.json` 中将绝对路径逐个加入 `bird.allowedNodeIncludes`，例如 `/etc/bird/conf.d/local/policy.conf`。源文件必须是 root 拥有的普通文件，其路径不能经过符号链接，也不能放在守护进程自动清理的 `blocks/` 或 `assets/` 目录。嵌套引用的节点文件同样需要逐个登记。项目块和节点文件中的 include 使用精确文件名。

守护进程为每次应用复制已登记的输入，固定嵌套引用，并把副本保存在代次的 `bird-includes/` 中。校验进程在隔离的根目录和网络命名空间内以非特权用户运行，配置输入与 BIRD 运行库使用只读挂载。systemd 节点使用临时服务，OpenRC 节点使用 Bubblewrap。生成时把相同的输入内容内联进生产 `bird.conf`。节点文件以后发生变化时需要重新应用才会生效。内嵌节点本机输入的配置经 SSH API 返回实际哈希和说明，完整内容可在节点上查看。回滚使用目标代次中已保存的副本，缺少外部文件快照的旧代次需要人工迁移。

---

## 3. 节点替换与禁用

### 3.1 替换全局块

场景：某个节点的 `kernel.conf` 需要额外的 `learn` 或不同的表。

```json
{
  "id": "node.kernel",
  "title": "ca1 kernel override",
  "kind": "Protocol",
  "order": 130,
  "enabled": true,
  "replacesGlobalBlockId": "global.kernel"
}
```

结果：

- `global.kernel` 不出现在该节点的生成结果中。
- `node.kernel` 使用自己的 `order`（这里是 130）参与排序——**替换块的默认顺序由节点块自己的 `order` 决定**，不会继承被替换块的顺序。建议让替换块使用与目标全局块相同的 `order`，以保持语义位置。
- 其他节点不受影响（每个节点各自合并）。

限制：

- 一个全局块最多被一个启用的节点块替换。
- 替换目标不能同时被禁用。
- 替换目标必须是**全局**块。

### 3.2 禁用全局块

```json
{
  "disabledGlobalBlockIds": ["global.pipe", "global.collector"]
}
```

结果：该节点视角下这些全局块不生成；其他节点仍正常使用。适合「某节点不跑 pipe / 不连 route collector」。

### 3.3 禁用节点块

节点块 `enabled: false`：不生成该块；若它原本声明替换全局块，则**保留**被替换的全局块（因为「替换者」未启用）。

---

## 4. 生成的目录结构

```
/etc/bird/
├─ bird.conf                                  # 单文件生效配置
└─ assets/
    └─ suspended_routes_custom.json
```

写入行为（`BirdConfigApplier`）：

1. 逐个写目标文件（临时文件 + 原子替换，默认权限 `0600`）。
2. 扫描旧的托管 `blocks/` 和当前 `assets/`，删除**不在期望集合**内的文件。
3. 删除因此产生的空目录。

安全性：

- 所有相对路径在拼接前用 `PathRules.TryNormalizeRelativePath` 校验，并检查结果仍在 `bird.root` 内（`BirdConfigPaths.ToAbsolutePath`），防止 `../` 越界。
- **apply 前校验**：`ApplyCoordinator` 在临时目录生成同一份配置并运行 `bird -p`；失败返回 422 `validation_failed`，不会写入 `/etc/bird`。
- **不触碰 `/etc/bird` 其他内容**：删除范围严格限制在 `blocks/`、`assets/` 内（以及重写 `bird.conf`）。
- **不会**删除 `/etc/bird` 下的其他内容（旧 `conf.d/`、`templates/`、`peers/`、自定义脚本），也不会删除 `bird.conf` 以外的根级文件。
- `bird.root` 之外的路径不会被触碰。

---

## 5. 从旧 `refs/` 迁移的映射规则

实现：`LegacyBirdImporter`（已实现）。基线为仓库内 `refs/`，与节点上 `update_conf_core.sh` 拉取的是同一套内容。

### 5.1 全局部分

解析 `refs/bird.conf` 的顶层结构，按出现顺序处理，`order` 从 10 开始，每项 +10（`static.conf` 按其内部 `protocol static` 数量 × 10 递增）：

| 旧内容 | 新模型 |
| --- | --- |
| `include "/etc/bird/conf.d/local/id.conf";` | 不生成全局块；记下位置作为**所有节点 `node.id` 的 order** |
| `include "/etc/bird/conf.d/static.conf";` | 不生成全局块；按其内部 `protocol static` 拆成**节点块**（见 5.2） |
| 其他 `include "...conf.d/x.conf"` | 全局块 `global.<slug>`，`title` 为相对路径，`order` 递增 |
| 通配 include（如 `conf.d/*.table`） | 按文件名排序展开，每个文件一个全局块 |
| 通配 include 展开为空 | 警告 |
| include 文件缺失 | 警告并跳过 |
| 被 include 的 `.json` 文件 | 转为资产，路径 `assets/<slug>.json` |
| `conf.d/local/` 下的其他 include | 跳过（节点局部文件走节点路径） |
| 顶层非 include 文本（如 `protocol device {...}`、`protocol direct {...}`、`protocol bfd ...`） | 全局块 `global.<首行 slug>`，kind 按内容推断 |
| 非 include 顶层文本无法识别 | 作为 `Raw` 块导入并警告 |

kind 推断顺序：`.table` → `Tables`；文件名含 `filter` → `Filters`；含 `functions` → `Functions`；`templates/` 前缀 → `Template`；`peers/` 前缀 → `Peer`；内容以 `template ` 开头 → `Template`；以 `protocol ` 开头 → `Protocol`；含 `define ` → `Defines`；否则 `Raw`。

### 5.2 节点部分

| 旧内容 | 新模型 |
| --- | --- |
| `refs/node/<node>/id.conf` | 节点块 `node.id`，kind `Defines`，order = `conf.d/local/id.conf` include 位置；同时解析出 `NodeIdentity`（`OWNIP`、`NODE_ID`、社区等）写入 `node.json` |
| `refs/conf.d/static.conf` 中每个 `protocol static` | 每个节点各生成一个 `node.static.<routeFile>` 节点块，kind `Protocol`，order = `staticOrder + index*10` |
| `static.conf` 内 `include ".../local/<routeFile>"` | 用该节点 `refs/node/<node>/<routeFile>` 的内容**替换 include**（文件缺失则用空内容并警告） |
| 被 static 引用的路由文件（`announced_route_v4.conf` 等） | 不再作为独立节点块（已并入 static 块） |
| 节点目录下其他 `*.conf` | 节点块 `node.extra.<slug>`，order 从 500 起 +10，按文件名排序 |
| `refs/conf.d/suspended_routes_custom.json` | 资产 `legacy.suspended_routes_custom`，路径 `assets/suspended_routes_custom.json` |
| `refs/node/<node>/update_conf_core.sh` | 复制到 `<project>/legacy/<node>/update_conf_core.sh` 仅作留档，不再执行 |
| 节点目录名不合法 | 略并警告 |

节点名规则：`^[a-z0-9][a-z0-9-]{0,31}$`。现有 `refs/node` 下 12 个节点（`ca1`、`cn1`、`cn2`、`de1`、`de2`、`hk1`、`internal`、`jp1`、`jp2`、`uk1`、`us1`、`us2`）全部合法。

导入结果中的警告（缺失文件、无 `id.conf`、static 无 include、raw 文本等）应逐条处理后再首次推送。

### 5.3 与旧 `bird.conf` 的差异

| 旧方案 | 新方案 |
| --- | --- |
| `bird.conf` 直接写 include + 内联协议 | 导入为项目块，部署时合成为单文件 |
| 节点局部配置在 `/etc/bird/conf.d/local/` | 节点块在 `/etc/bird/blocks/nodes/<node>/` |
| 由 `update_conf_core.sh` 覆盖文件后 `birdc c` | 由守护进程按 generation 生成，写盘前 `bird -p` 校验，`birdc configure` 重载 |
| 更新即生效，无确认 | Bird 变更 apply 后立即重载；物理接口变更走 commit-confirm（默认 120s） |
| 无法判断「配置是否变化」 | 每个 generation 有 `birdConfHash` |

---

## 6. 示例

### 6.1 最小两块

`shared/bird/blocks.json`：

```json
{
  "schemaVersion": 1,
  "blocks": [
    { "id": "global.base", "title": "base definitions", "kind": "Defines", "order": 10, "enabled": true }
  ]
}
```

`shared/bird/blocks/global.base.conf`：

```bird
define OWNAS = 4242423377;
router id 172.22.137.104;
```

`nodes/ca1/bird/blocks.json`：

```json
{
  "schemaVersion": 1,
  "blocks": [
    { "id": "node.id", "title": "ca1 identity", "kind": "Defines", "order": 10, "enabled": true }
  ]
}
```

生成结果：

```bird
# Generated by dn42-daemon. Do not edit.

# 010 global global.base
define OWNAS = 4242423377;

# 010 node node.id
router id 172.22.137.104;
```

> 两者 `order` 都是 10 时，全局块在前（scope 次序），再按 ID 排序。

### 6.2 替换 + 禁用

节点 `ca1` 的 `blocks.json`：

```json
{
  "schemaVersion": 1,
  "blocks": [
    { "id": "node.kernel", "title": "ca1 kernel", "kind": "Protocol", "order": 130, "enabled": true, "replacesGlobalBlockId": "global.kernel" }
  ],
  "disabledGlobalBlockIds": ["global.collector"]
}
```

合并结果（全局块 `global.kernel`、`global.collector` 被排除，`node.kernel` 在 order 130 处）：

```bird
# 120 global global.pipe
# 此处为 global.pipe 的配置正文

# 130 node node.kernel
# 此处为 node.kernel 的配置正文
```

### 6.3 常见错误与含义

| 错误信息（英文，源码原文） | 原因 |
| --- | --- |
| `Duplicate Bird block id 'x'.` | 同一节点视角内 ID 重复 |
| `Global block 'x' cannot replace another block.` | 给全局块设置了 `replacesGlobalBlockId` |
| `Disabled global block 'x' does not exist.` | `disabledGlobalBlockIds` 写了不存在的 ID |
| `Node block 'b' replaces missing global block 'g'.` | 替换目标不存在或不是全局块 |
| `Multiple node blocks replace global block 'g'.` | 两个启用的节点块替换同一全局块 |
| `Global block 'g' is both disabled and replaced.` | 同一目标既禁用又被替换 |
| `No enabled Bird blocks remain after merging.` | 所有块都被禁用/替换掉 |
| `Missing blob for block 'x' (sha256).` | manifest 未带对应内容 |
| `Hash mismatch for block 'x': expected ..., got ...` | 内容与描述符不一致 |

---

## 7. 相关实现

- 合并：`src/Dn42Daemon.Core/Bird/BirdBlockMerger.cs`
- 生成：`src/Dn42Daemon.Core/Bird/BirdConfigGenerator.cs`
- 路径与越界检查：`src/Dn42Daemon.Core/Bird/BirdConfigPaths.cs`
- 落盘与清理：`src/Dn42Daemon.Core/Bird/BirdConfigApplier.cs`
- 重载：`src/Dn42Daemon.Core/Bird/BirdReloader.cs`
- 旧配置导入：`src/Dn42Daemon.Core/Bird/LegacyBirdImporter.cs`、`BirdConfigTextParser.cs`、`IdConfParser.cs`
- 模型：`src/Dn42Daemon.Contracts/Models/BirdConfig.cs`
