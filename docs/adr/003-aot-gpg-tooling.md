# ADR-003：Native AOT + 系统 gpg/ssh-keygen 工具链

> 历史设计。管理传输与认证以 [SSH 管理 API](../protocol.md) 为准。
- 状态：已接受（AOT 配置与工具包装已实现）
- 日期：2026-11-23
- 相关：[architecture.md §6](../architecture.md#6-native-aot-约束)、[security.md](../security.md)

## 背景

守护进程运行在资源有限的 dn42 节点上，需要：

- 启动快、常驻内存小、无 JIT 预热；
- 单文件部署，避免在节点安装 .NET 运行时；
- 减少攻击面（无反射、无动态加载）。

OpenPGP 方面有两类候选：托管库（BouncyCastle）或系统 `gpg`。SSH 签名验证需要 SSHSIG（`ssh-keygen -Y`），托管实现稀缺。

## 决策

1. 守护进程使用 **Native AOT**：`PublishAot=true`、`Microsoft.NET.Sdk.Web`、`CreateSlimBuilder`、自定义字符串路由、源生成 JSON、`InvariantGlobalization=true`。
2. 目标 RID：`linux-x64`、`linux-arm64`；Linux AOT **只在 Linux/CI 上构建**（Windows 不能交叉编译操作系统）。
3. OpenPGP 与 SSH 交给系统工具：
   - `gpg` 使用**专用 `GNUPGHOME`**（`--homedir`），解析 `--status-fd 2` 的机器可读状态（要求 `DECRYPTION_OKAY`、`GOODMDC`、`VALIDSIG`）；
   - `ssh-keygen -Y sign/verify`，命名空间固定 `dn42-daemon`；
   - 子进程参数数组传递，不经 shell；不使用 `System.Diagnostics.Process` 的 shell 形式。
4. BouncyCastle 只出现在 `Dn42Daemon.Security.Pgp`（桌面端），**不进入守护进程依赖图**。
5. 桌面端不做 AOT，按 `win-x64`/`linux-x64` 自包含发布。

## 后果

正面：

- 单文件、无运行时依赖，部署与升级简单。
- 裁剪后二进制小、启动快、内存占用低。
- 密码学原语由系统维护的 gpg/OpenSSH 提供，减少自研风险。
- 无反射意味着依赖图可控，AOT 分析器能在构建期发现问题。

负面/代价：

- **必须为每个目标平台/发版构建**；glibc 下限绑定构建环境。
- gpg/ssh-keygen 必须存在于节点（部署脚本检查）；其行为/版本差异需兼容。
- 专用 keyring 增加备份/权限管理负担；`--homedir` 用错会退化为用户 keyring。
- AOT 限制开发方式：不能用反射序列化、不能用依赖反射的 CLI/DI 框架；新增 DTO 必须登记到 `Dn42JsonContext`。
- `PublishAot` 让调试/热重载体验变差。

## 备选方案

| 方案 | 未采用原因 |
| --- | --- |
| 框架依赖发布（framework-dependent） | 节点需安装 .NET 运行时；启动慢、体积大 |
| ReadyToRun / 单文件非 AOT | 仍有 JIT 与运行时依赖，收益不足 |
| BouncyCastle 在守护进程内 | 增大依赖图与裁剪难度；gpg 兼容性与密钥管理更成熟 |
| libgpgme 绑定 | 原生互操作复杂，AOT 下更麻烦；需要额外系统库 |
| 纯托管 SSH 签名库 | SSHSIG 支持不成熟 |

## 后续

- CI 中固定 Ubuntu 版本以明确 glibc 下限，并在发布说明标注。
- 评估 `PublishTrimmed` 与 `OptimizationPreference=Size` 的取舍。
- 为 gpg/ssh-keygen 增加版本探测与最低版本检查（`doctor` 扩展）。
