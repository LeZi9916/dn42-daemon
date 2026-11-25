# ADR-004：ifupdown 作为默认网络后端与 commit-confirm

- 状态：已接受（执行器已实现；ifupdown 持久化已接入；多后端扩展见 ADR-006）
- 日期：2026-11-23
- 相关：[configuration.md](../configuration.md)、[operations.md](../operations.md)

## 背景

节点需要管理：

- 物理接口的附加地址、MTU、up/down（不重写整个网络配置）；
- 隧道接口（WireGuard/GRE/IPIP）的创建、地址、MTU、对端与启动。

候选后端：ifupdown（`/etc/network/interfaces` + `interfaces.d`）、systemd-networkd、NetworkManager、直接 `ip`/`wg` 命令。dn42 节点多为 Debian/Ubuntu 且沿用 ifupdown；直接命令方式不持久，重启即丢失。

远程改网络接口的风险高：一个错误地址/MTU 可能导致失联，且无法再通过 API 回滚（连接已断）。

## 决策

1. **默认后端 `ifupdown`**：把期望状态写入 `/etc/network/interfaces.d/<name>`（或受控片段），通过 `ifup`/`ifquery` 应用与查询；不整体重写 `/etc/network/interfaces`。
2. 物理接口只做**增量管理**：额外地址、MTU、up/down、`auto`；不接管未声明 `adoptExisting` 的接口。
3. 隧道独立于物理接口建模（`TunnelDesired`），WireGuard 使用 `wg`，GRE/IPIP 使用 `ip`。
4. **commit-confirm**：物理接口变更默认 120 秒确认窗口（`network.commitConfirmSeconds`，可被 manifest 覆盖）。窗口内未确认则自动回滚。
5. 外部工具路径可配置（`tools.*`），便于测试注入与固定版本。
6. 后端抽象为 `network.backend`，当时只承诺 `ifupdown`；`systemd-networkd`/`netplan`/`networkmanager` 由 ADR-006 扩展。

## 后果

正面：

- 与现有 dn42 节点运维习惯一致（ifupdown 片段、`ifup` 脚本）。
- 变更持久化，重启后仍生效。
- commit-confirm 显著降低「改错失联」的风险。
- 物理接口与隧道分离，模型清晰。

负面/代价：

- 最初只支持 ifupdown；其他后端由 ADR-006 扩展。
- 依赖 `ifup`/`ifquery` 行为与发行版钩子（`if-up.d`）差异。
- 写 `/etc/network/interfaces.d` 需要 root，且与手工配置可能冲突（需清晰的所有权约定）。
- 确认窗口内进程崩溃会留下「未确认变更」；启动时会恢复 `Pending` 操作状态，但接口漂移对账尚未实现。
- 隧道密钥/PSK 需要单独的 secret 引用机制，增加复杂度。

## 备选方案

| 方案 | 未采用原因 |
| --- | --- |
| 直接 `ip`/`wg`（不持久） | 重启丢失；与「期望状态」模型不符 |
| systemd-networkd | 与现有节点基线不一致，迁移成本高 |
| NetworkManager | 桌面/服务器行为差异大，脚本化复杂 |
| netplan | 仅 Ubuntu，且需整体生成 YAML，冲突面大 |
| 每节点 Ansible | 引入外部编排系统，无法从桌面端直接回滚 |

## 后续

- 启动时对未确认变更做对账：读取 `state.json#pending`，超时则回滚（依赖 apply 编排）。
- 提供 `networkd` 后端适配评估。
- 把 `ifquery` 结果纳入漂移检测。
