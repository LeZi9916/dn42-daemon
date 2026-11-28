# SSH.NET 管理通道补丁

桌面端使用基于 SSH.NET 2026.0.1 的固定构建。构建从 GitHub codeload 取得该版本的源码 ZIP，核对项目中固定的 SHA-256，解压到 obj，然后用 Git 应用 [接收窗口补丁](receive-limits.patch) 和 [加密 PKCS#8 口令补丁](encrypted-pkcs8.patch)。离线构建可传入 `-p:Dn42SshNetSourceArchive=/absolute/path/2026.0.1.zip`，仍须通过相同的摘要检查。运行桌面客户端无需 Git 或 SSH 二进制。

补丁使启用输出限制的 SSH exec 通道按应用已读字节恢复接收窗口，并在入站 stdout 或 stderr 超过各自的总量预算时终止连接。它沿用原库的密码学、主机密钥验证流程与用户认证。应用层使用 256 KiB 接收窗口和每个已认证节点最多四个管理通道。补丁的源代码适用随附 [MIT 许可证](LICENSE)。
