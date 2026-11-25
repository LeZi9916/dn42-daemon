# ADR-006：多网络持久化后端

- 状态：已接受（已实现；真机 systemd-networkd/netplan/NetworkManager 验证待补）
- 日期：2026-11-25
- 相关：[configuration.md](../configuration.md)、[operations.md](../operations.md)、[architecture.md](../architecture.md)

## 背景

节点上的接口持久化此前只有 `ifupdown` 与 `runtime-only`。dn42 节点实际可能运行：

- Debian/Ubuntu 传统 `ifupdown`；
- 纯 systemd-networkd 节点；
- Ubuntu netplan（renderer 为 networkd）；
- NetworkManager 管理的服务器/桌面节点。

用户要求 daemon 启动时通过参数指定后端，并新增 systemd-networkd、netplan、NetworkManager 支持。现有 `INetworkPersistenceBackend` 只接收 `InterfaceDesired`；隧道由 `TunnelRegistry` 运行时管理。

## 决策

1. 新增规范后端名：`ifupdown`、`systemd-networkd`、`netplan`、`networkmanager`、`runtime-only`。默认仍是 `ifupdown`。
2. 启动参数 `--network-backend <name>`（`run`/`doctor`）覆盖 `network.backend`；配置中的未知值直接报错，不再静默回落。
3. 虚拟接口（Dummy/Anycast）写各后端原生片段：
   - systemd-networkd：`10-dn42-<name>.netdev` + `.network`；
   - netplan：`90-dn42-<name>.yaml`（`dummy-devices`，networkd renderer）；
   - NetworkManager：`dn42-<name>.nmconnection`（`type=dummy`，确定性 UUID，0600）。
4. 物理接口不写原生配置。原因：
   - systemd-networkd 只应用第一个匹配的 `.network`，无法安全地向任意已有文件追加地址；
   - netplan 按 ID 合并，使用 `match:` 的现有物理定义会与新增同设备定义冲突；
   - NetworkManager profile 按设备独占，新增 profile 会替换而不是追加。
   因此物理接口的 owned 地址、MTU、up/down 由共享 `/usr/local/lib/dn42-daemon/network-persist.sh` 在 boot 执行；NetworkManager 还通过 dispatcher 在 `up` 事件执行。脚本只做增量操作，删除地址仍由 reconcile 负责。虚拟接口 `desiredState=Down` 时，systemd-networkd 使用 `ActivationPolicy=down`，netplan 使用 `activation-mode: manual`（`off` 会渲染为 `always-down`，阻止后续 live 改 Up）。
5. 持久化后端不执行 `ifup`/`netplan apply`/`networkctl reconfigure`/`nmcli connection up`；live 变更仍由 `InterfaceManager` + commit-confirm 负责。NetworkManager 仅执行非激活的 `nmcli connection reload`。
6. `ApplyCoordinator.InitializeAsync` 在启动时按当前 state 重写持久化文件，使切换后端无需重新推送相同 manifest。无 pending 时清理其他后端的托管文件；pending 时延后到 confirm，回滚不清理。
7. 不新增 `daemon.json` 路径字段；三个原生后端使用固定约定路径，路径集中在 Core `NetworkBackendPaths`，测试可注入临时目录。

## 后果

正面：

- 一个 daemon 可以适配主流网络管理栈，节点无需替换现有网络管理方式。
- 物理接口仍保持“只增量、不重写”的安全约束。
- 虚拟接口使用原生配置，重启后由对应网络管理栈恢复，不依赖 daemon 先启动。
- 切换后端有自动迁移/清理路径，避免两套配置同时生效。

负面/代价：

- 物理接口依赖共享 hook 与静态 systemd unit；未安装 unit 时只能由 daemon reconcile 恢复，诊断会告警。
- NetworkManager 的 Dummy MTU/desired-down 需要 hook（`NMSettingDummy` 无 MTU 属性）。
- netplan 需要 ≥ 0.107 且 networkd renderer；systemd-networkd 的 `ActivationPolicy` 需要 systemd ≥ 248。
- 新后端需要 root 写 `/etc/systemd/network`、`/etc/netplan`、`/etc/NetworkManager/system-connections` 和 `/usr/local/lib/dn42-daemon`；主 unit 的 `ReadWritePaths` 已相应扩展。
- 后端切换的清理依赖 daemon 完成一次启动刷新/apply；诊断 `network.inactiveFiles` 仅提示，不强制删除。

## 备选方案

| 方案 | 未采用原因 |
| --- | --- |
| systemd-networkd 物理接口写 `.network.d` drop-in | 需要先确定匹配的 vendor `.network` 文件名，跨发行版/自定义配置不可靠 |
| netplan 物理接口写同 ID fragment | 使用 `match:` 的现有定义会冲突；地址列表合并语义也不适合“只追加 owned 地址” |
| NetworkManager 物理接口写新 profile | profile 独占设备，会替换既有 DHCP/静态配置 |
| 直接 `ip` 命令（不持久化） | 重启丢失，正是 runtime-only 的已知限制 |
| 每节点 Ansible | 引入外部编排，无法由桌面端直接回滚 |

## 后续

- 评估 systemd-networkd 物理接口的原生 drop-in 自动发现（`networkctl cat @<if>` 等）。
- 评估在 netplan 中安全合并物理接口（仅当能证明无 `match:` 冲突）。
- 隧道（WireGuard/GRE/IPIP）的原生持久化单独设计。
