# ADR-002：Bird 配置以块生成 include-only 的 bird.conf

- 状态：已接受（核心已实现）
- 日期：2026-11-23
- 相关：[bird-blocks.md](../bird-blocks.md)、[architecture.md](../architecture.md)

## 背景

旧方案由 `update_conf_core.sh` 下载整份 `bird.conf` 与 `conf.d/*`、`templates/*`，`mv` 覆盖 `/etc/bird` 后 `birdc c`。问题：

- 无法知道「这次到底改了什么」，也没有回滚；
- 节点差异（如 `conf.d/local/id.conf`、按节点拆分的 `announced_route_*.conf`）靠脚本拼接；
- 多个节点共享同一份上游文件，单点改动影响面不可控；
- 无法在写盘前校验，也没有原子性。

## 决策

1. 配置被拆成**块（block）**：每块是一段顶层 Bird 片段，带 `id`、`kind`、`order`、`enabled`，节点块可选 `replacesGlobalBlockId`。
2. 块作用域：`global`（所有节点共享）与 `node`（仅该节点）。项目目录中分别存放，节点可 `disabledGlobalBlockIds` 排除全局块。
3. 合并规则固定：过滤禁用/被替换 → 按 `(order, scope, id)` 排序 → 校验哈希/大小 → 生成。
4. **`bird.conf` 只包含 include**，块写到 `/etc/bird/blocks/global|nodes/<node>/`，资产写到 `/etc/bird/assets/`。
5. 只接管上述路径；删除范围严格限制在 `blocks/`、`assets/` 内的非期望文件，不触碰 `/etc/bird` 其他内容。
6. 每次 apply 生成 `generation` 快照与 `birdConfHash`，用于比较与回滚。

## 后果

正面：

- 变更可 diff、可审计、可回滚；节点差异显式化（替换/禁用）。
- 合并结果确定性可复现（稳定排序 + 哈希校验），便于「是否真的变了」的判断。
- 与旧 `refs/` 可一一映射，迁移路径清晰。
- 生成文件只读（`0444`），减少手工误改。

负面/代价：

- 用户不能再直接编辑 `/etc/bird/bird.conf`（会被覆盖），必须改项目块。
- 块顺序是显式 `order`，合并/拆分时需要理解排序规则；重复 order 只是警告，可能产生意外顺序。
- 一个全局块只能被一个节点块替换，复杂节点覆盖需要拆分块。
- 资产不自动 include，需块内容引用。
- 生成器不做完整 Bird 语法分析，apply 前用 `bird -p` 在临时目录校验；reload 失败不会自动恢复旧文件。

## 备选方案

| 方案 | 未采用原因 |
| --- | --- |
| 继续维护整份文件 + git 管理 | 节点差异仍需脚本拼接；无运行时回滚 |
| 每节点一份完整配置 | 重复内容多，跨节点一致性差 |
| 模板引擎（Jinja/Mustache 风格） | 需要引入模板运行时与语法，AOT/依赖复杂；块模型更简单可审计 |
| 直接调用 `birdc` 逐条配置 | Bird 不支持事务式在线配置，仍需文件 |

## 后续

- 在 apply 前用 `bird -p -c` 做语法预检查（当前字段 `bird.validationTimeoutSeconds` 已预留）。
- 评估块级依赖声明（避免仅靠 order 维持 define/filter 顺序）。
