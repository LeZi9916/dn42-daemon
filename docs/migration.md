# 从旧方案迁移

旧方案：每台节点上有一份 `update_conf_core.sh`，用 `wget` 从 `https://delivery.leziblog.dn42/bird/...` 下载 `bird.conf`、`conf.d/*`、`templates/*`、`node/<node>/*`，`mv` 覆盖 `/etc/bird` 后执行 `birdc c`。仓库里的 `refs/` 就是这套内容的基线副本。

新方案：把同一份 `refs/` **导入**为项目块，由守护进程按 generation 生成 `/etc/bird`（仍是同一份 Bird 语义），写盘前用 `bird -p` 校验，并保留 generation 快照供手工恢复。

> **重要现状**：导入与预览、守护进程 `/v2/plan|validate|apply` 与桌面端推送 UI（MVP）均已实现。本文分两阶段：
> - **阶段 A（现在可做）**：导入、逐节点预览、差异核对、准备回滚；
> - **阶段 B（客户端可调用 apply 后）**：使用桌面端（接入后）或 `Dn42Daemon.Client` 完成首次推送、验证、切换。
>
> 在阶段 B 完成前，请**不要**停掉旧 updater，否则节点将失去配置更新能力。

---

## 1. 迁移前后对照

| 项目 | 旧方案 | 新方案 |
| --- | --- | --- |
| 配置来源 | `delivery.leziblog.dn42`（wget） | 项目仓库（`refs/` 导入，桌面端编辑） |
| 传输 | 每节点独立脚本 + 明文 HTTP 下载 | 守护进程 API（握手 + 加密信封） |
| 写盘 | `mv` 覆盖 `/etc/bird` 全部文件 | 生成 `bird.conf` + `blocks/` + `assets/`，只接管这些位置 |
| 生效 | `birdc c` | `birdc configure`（失败自动回滚） |
| 变更单元 | 整份文件 | 块（带 order）+ generation |
| 回滚 | 手工从备份恢复 | 手工从 `generations/<n>/bird/` 恢复（API 仅回滚待确认接口变更） |
| 审计 | 无（仅 shell 历史） | `audit-YYYYMM.jsonl` + 操作 ID |
| 节点局部配置 | `/etc/bird/conf.d/local/` | `/etc/bird/blocks/nodes/<node>/` |
| 定时更新 | cron/systemd timer 跑脚本 | 桌面端显式 plan/apply（或后续定时策略） |

映射细节（哪个文件变成哪个块、order 如何分配见 [bird-blocks.md §5](bird-blocks.md#5-从旧-refs-迁移的映射规则)。

---

## 2. 阶段 A：导入与试运行

### 2.1 冻结并备份现状（每台节点）

```bash
# Back up all of /etc/bird and the current Bird process state
sudo tar -C /etc -czf /root/bird-backup-$(date +%F).tgz bird
sudo birdc show status > /root/bird-status-before.txt
sudo birdc show protocols > /root/bird-protocols-before.txt
sudo birdc show route count > /root/bird-routes-before.txt

# Record how the legacy updater is scheduled
crontab -l > /root/crontab-before.txt 2>/dev/null || true
systemctl list-timers --all | grep -i -E 'bird|dn42|conf' || true
grep -R "update_conf_core" /etc/cron* /etc/systemd/system 2>/dev/null || true
```

备份至少保留到新方案稳定运行一周，并且**异地**留一份。

### 2.2 导入 `refs/`

桌面端 → 「导入项目」→ 选择 `refs/` 目录（设置中的 `RefsRoot` 可自动发现仓库根下的 `refs/`）→ 目标项目目录。

内部执行 `ProjectStore.Import(refsRoot, projectRoot)`（已实现）：

- 生成 `dn42-project.json`、`shared/bird/`、`nodes/<node>/`；
- 把旧 `update_conf_core.sh` 复制到 `<project>/legacy/<node>/` 仅作留档（**不会执行**）；
- 返回导入警告（缺失文件、无 `id.conf`、`static.conf` 无 include、未识别文本等）。

导入后先处理警告，再继续。

### 2.3 核对导入结果

| 检查项 | 方法 | 期望 |
| --- | --- | --- |
| 节点数 | 查看项目节点列表 | 12：`ca1 cn1 cn2 de1 de2 hk1 internal jp1 jp2 uk1 us1 us2` |
| 全局块数 | `shared/bird/blocks.json` | 与 `refs/bird.conf` 的 include 数 + 内联协议数一致（`conf.d/local/id.conf` 与 `static.conf` 不计） |
| 节点 identity | `nodes/<node>/node.json` 的 `identity` | `ownIpv4`/`ownIpv6`/`nodeId`/`region`/`country` 与 `refs/node/<node>/id.conf` 一致 |
| static  | 每节应有 4 个 `node.static.*` | 对应 `announced_route_v4/v6`、`inet_announced_route_v4/v6` |
| 资产 | `shared/bird/blocks.json#assets` | 含 `legacy.suspended_routes_custom` → `assets/suspended_routes_custom.json` |
| 内容一致 | 对比块正文与 `refs/` 原文件 | 除 `static` 块的 include 被内联替换外，其余逐字一致 |

抽查命令（项目目录在桌面端设置中查看）：

```bash
PROJECT="$HOME/.config/Dn42Daemon/projects/dn42"   # example path
diff -u refs/conf.d/functions.conf \
  "$PROJECT/shared/bird/blocks/global.conf.d.functions.conf"
diff -u refs/node/ca1/id.conf \
  "$PROJECT/nodes/ca1/bird/blocks/node.id.conf"
```

> 块 ID 由导入器生成（如 `global.conf.d.functions.conf`），以实际 `blocks.json` 为准。

### 2.4 逐节点预览与差异核对

桌面端 → 选择节点 → 「生成预览」：

- 显示合并后的 `bird.conf`（include 列表）、块数、文件数、警告；
- 记录 `birdConfHash`。

与现网对比（**只读**）：

```bash
# Current include structure
grep -n '^include' /etc/bird/bird.conf

# Contents of files included by the current config
sudo head -n 40 /etc/bird/conf.d/functions.conf
```

核对重点：

1. **顺序**：旧 `bird.conf` 的 include 顺序在预览中保持（导入器按出现顺序 ×10 分配 order）；`static.conf` 的位置由 `staticOrder` 保持。
2. **id/定义块位置**：`node.id` 使用旧 `conf.d/local/id.conf` 的位置，确保后面的 filter 能引用到 `OWNIP` 等 define。
3. **全局块 vs 节点块**：旧 `static.conf` 的 4 个 `protocol static` 变成节点块；其余保持全局。
4. **路径变化**：include 从 `/etc/bird/conf.d/...` 变为 `/etc/bird/blocks/...`；块内容里若**硬编码**了 `conf.d/local/...` 路径（如自定义 include），需要改成块 ID 或 `assets/` 路径。
5. **`conf.d/local/` 下没有对应节点的文件**（如 `internal` 没有 `update_conf_core.sh`）不影响导入；其 static 块使用空路由文件并给出警告，请补内容。

### 2.5 准备回滚包

```bash
# Keep a filesystem-only rollback archive on every node (independent of the daemon)
sudo tar -C /etc -czf /root/bird-rollback-$(date +%F).tgz bird
sudo cp /root/bird-backup-$(date +%F).tgz /root/bird-rollback-$(date +%F).tgz
```

回滚步骤见第 6 节。

---

## 3. 阶段 B：切换（客户端可调用 apply 后）

### 3.1 停用旧 updater

先确认新方案能在**金丝雀节点**上成功 apply，再全面停用。

```bash
# 1) Find the schedule
systemctl list-timers --all | grep -i -E 'bird|dn42'
crontab -l | grep update_conf_core

# 2) Disable it (systemd timer example)
sudo systemctl disable --now bird-update.timer

# 3) Or comment out the crontab entry (back it up first)
crontab -l > /root/crontab-$(date +%F).bak
crontab -e   # comment out the update_conf_core.sh line
```

同时把 `update_conf_core.sh` 改名/移走，防止误执行：

```bash
sudo mv /usr/local/bin/update_conf_core.sh /root/update_conf_core.sh.disabled
```

> 不要删除旧脚本与备份，回滚时要用。

### 3.2 金丝雀节点首次推送

选一个流量小、可快速恢复的节点（如 `internal` 或 `ca1`）：

1. 通过桌面端（已接入：节点集群→连接→推送部署）或 `DaemonClient` 连接节点，先 `plan`，确认：
   - 块差异只包含预期项；
   - `birdConfHash` 与阶段 A 预览一致（若项目未变）；
   - 无 `missing_blob` / 哈希不匹配；
2. `validate`（`bird -p`），再 `apply`；
3. 若进入待确认：在 120s 窗口内检查 Bird，再 `apply/confirm`。

节点侧观察：

```bash
sudo birdc show status
sudo birdc show protocols
sudo birdc show route count
sudo journalctl -u dn42-daemon -n 50 --no-pager
sudo journalctl -u bird -n 50 --no-pager
```

判定通过：

- 所有期望协议为 `up`/`start`（与 `bird-protocols-before.txt` 对比一致）；
- 路由数量与变更前同一量级（允许正常波动）；
- 无新增 Bird 错误；
- 生文件权限正确：

```bash
ls -l /etc/bird/bird.conf /etc/bird/blocks/global | head
sudo sha256sum /etc/bird/bird.conf
```

### 3.3 推广到其余节点

按「低风险 → 高风险」顺序逐台执行，每台之间留观察窗口。建议顺序：`internal` → `ca1` → `jp1/jp2` → `hk1` → `de1/de2` → `uk1` → `cn1/cn2` → `us1/us2`（按实际业务调整）。

每台节点：

1. 安装并启用守护进程（见 [operations.md](operations.md#2-安装)）；
2. 停旧 updater（3.1）；
3. plan → validate → apply → 验证 → confirm；
4. 记录 `operationId` 与 `generation` 到变更单。

### 3.4 清理旧文件（可选，延后）

新 `bird.conf` 只 include `/etc/bird/blocks/...`，旧的 `conf.d/`、`templates/`、`peers/` 不再被引用。**不要立即删除**：

```bash
# Confirm no block content still references the legacy path
grep -R "conf.d/" /etc/bird/blocks /etc/bird/assets 2>/dev/null || echo "no references"
```

确认后可以打包移走（而不是直接 `rm`）：

```bash
sudo tar -C /etc -czf /root/bird-legacy-$(date +%F).tgz bird/conf.d bird/templates bird/peers
sudo mv /etc/bird/conf.d /root/bird-conf.d.removed
```

`install.sh` 与 daemon 都不会自动删除这些目录。

---

## 4. 验证清单

- [ ] `birdc show status` 中 router id、版本与迁移前一致；
- [ ] `birdc show protocols` 无 `down`/`start` 异常，peer 数量一致；
- [ ] `birdc show route count` 在预期范围；
- [ ] `bird -p -c /etc/bird/bird.conf` 无错误；
- [ ] `grep '^include' /etc/bird/bird.conf` 全部指向 `/etc/bird/blocks/` 或 `/etc/bird/assets/`；
- [ ] `sha256sum /etc/bird/bird.conf` 与守护进程 `state.json` 的 `generatedBirdConfHash` 一致；
- [ ] `/var/lib/dn42-daemon/generations/<n>/bird/` 有完整快照；
- [ ] `/v2/health` 正常、`journalctl -u dn42-daemon` 无 error；
- [ ] `audit-YYYYMM.jsonl` 有本次 apply 记录；
- [ ] 旧 updater 已停用（`systemctl list-timers`、`crontab -l` 无残留）；
- [ ] 网络接口/隧道状态与迁移前一致（`ip -br a`、`wg show`）；
- [ ] 回滚包可用（在测试目录解包验证一次）。

---

## 5. 常见迁移问题

| 问题 | 原因 | 处理 |
| --- | --- | --- |
| 预览中块顺序与旧配置不同 | 手工改过 `order`，或有多个块 `order` 相同 | 检查警告；按需调整 `order` 保持原顺序 |
| `static` 块内容为空 | 节点缺 `announced_route_*.conf` | 补齐节点路由文件后重新导入/编辑 |
| 生成后 Bird 报 `OWNIP` 未定义 | `node.id` 块位置被移到使用它的 filter 之后 | 把 `node.id` 的 `order` 调到引用之前（通常保持导入值 10） |
| 资产路径引用失效 | 旧脚本用 `/etc/bird/conf.d/suspended_routes_custom.json` | 改为 `/etc/bird/assets/suspended_routes_custom.json` |
| 生成文件被旧脚本覆盖 | updater 未真正停用 | 再次确认 cron/timer，必要时临时改脚本权限 `chmod -x` |
| 节点上仍有 `conf.d/local/*` 导致重复定义 | 旧 `bird.conf` 还在被 include（未切换） | 确认 `/etc/bird/bird.conf` 已是生成版本 |
| `birdc configure` 失败 | 块语法/版本差异 | `bird -p -c` 定位；回滚该节点 generation |

---

## 6. 回滚

### 6.1 单节点回滚到上一 generation

```bash
# API rollback only cancels a pending interface change (encrypted request):
#   POST /v2/apply/rollback  {"operationId":"<id>"}
# It does NOT restore Bird files. Restore Bird manually from a generation snapshot:
sudo cp -a /var/lib/dn42-daemon/generations/000041/bird/. /etc/bird/
sudo birdc configure
```

### 6.2 回退到旧 updater 方案

```bash
# 1) Stop the daemon so it no longer owns /etc/bird
sudo systemctl disable --now dn42-daemon

# 2) Restore the full legacy configuration
sudo tar -C /etc -xzf /root/bird-rollback-YYYY-MM-DD.tgz

# 3) Restore and enable the legacy updater
sudo mv /root/update_conf_core.sh.disabled /usr/local/bin/update_conf_core.sh
sudo systemctl enable --now bird-update.timer   # or restore crontab
sudo crontab /root/crontab-YYYY-MM-DD.bak

# 4) Reload Bird and verify
sudo birdc configure
sudo birdc show protocols
```

> 回退后旧脚本会重新覆盖 `/etc/bird`，生成的 `blocks/` 会被保留但不再被 include（`bird.conf` 已被覆盖）。确认无误后再决定是否删除 `blocks/`。

### 6.3 保留数据

- 回退不要求卸载守护进程；保留 `/var/lib/dn42-daemon` 便于再次切换。
- 若要彻底卸载且保留状态：`sudo ./uninstall.sh`（默认行为）。

---

## 7. 迁移后的运营差异

| 操作 | 旧方案 | 新方案 |
| --- | --- | --- |
| 改一条 peer | 改服务器上的文件 → 等节点定时拉取 | 桌面端改块 → plan → apply → confirm |
| 临时改配置 | 直接 SSH 改 `/etc/bird` | 改块（生成文件会被覆盖，手改会丢失） |
| 查看历史 | shell 历史/无 | generation + 审计日志 |
| 新增节点 | 加目录 + 改脚本 | 加 `node.json` + 节点块，安装守护进程后推送 |
| 紧急回滚 | 从备份解包 | 手工解包备份 / generation 快照（API 仅回滚待确认接口变更） |

关键纪律：**`/etc/bird/bird.conf` 与 `/etc/bird/blocks/` 是生成文件，不要手工编辑**。所有变更都应回到项目块。

---

## 8. 相关文档

- 块映射与 order 规则：[bird-blocks.md](bird-blocks.md)
- 安装、升级、排障：[operations.md](operations.md)
- 配置 schema：[configuration.md](configuration.md)
- 安全注意事项（尤其停用旧 updater 的原因）：[security.md](security.md)


## 从管理 API v1 切换到 SSH

1. 保留项目和节点状态备份，安排节点与桌面端同时切换。
2. 将 `daemon.json` 的 `schemaVersion` 更新为 `2`，删除 `listen`、`allowedCidrs` 和旧会话、信任库字段，再显式填写 `sshAccess.principals`。旧信任库只用于核对迁移名单。
3. 按 [SSH 访问配置](operations.md#25-ssh-访问配置) 创建专用账号并独立部署公钥。按安全渠道核验 SSH 主机密钥。应用专用的 PGP 指纹不能转换为 SSH 主机指纹。
4. 验证至少一条 Admin 管理连接和 root 本地控制通道后再继续其余节点。旧客户端与旧协议不参与回退。

## 启用 SSH 管理通道的加固版本

1. 同时升级桌面端和节点。代次回滚与手动对账现在需要稳定的 `operationId`。在升级前确认或回滚原有的待确认操作，并保留上一代配置与状态备份。
2. 核对 `network.commitConfirmSeconds` 及项目覆盖值都在 1 至 3600 秒内。节点仍单独维护的 BIRD 文件应逐个写入 `bird.allowedNodeIncludes`，并确认 `bird.configReadGroup` 对应节点实际运行 BIRD 的组。
3. 如果启用了远端审计锚定，将接收端迁移到受系统信任的 HTTPS，限制含 Bearer 凭据的 `daemon.json` 仅 root 可读。需要时先暂停发布，保留本地审计记录。
4. 在试点节点验证专用账号的实际 SSH 策略、root 本地恢复通道、配置校验与断线后按操作 ID 查询。通过 SSH 探测 `/v2/info` 识别实际运行的版本，并检查旧 TCP 管理端口已经关闭。
