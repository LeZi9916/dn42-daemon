# 安全

## 访问边界

Linux 节点的 OpenSSH 提供公钥认证、节点主机密钥、密钥交换和加密。桌面端维护带外核验的主机 SHA-256 指纹。新主机或主机密钥变化时停止连接，主机密钥轮换应在独立可信渠道核对后更新桌面端配置。

为每个需要独立撤销的凭据分配专用非 root 账号。仅允许公钥登录和固定的 API 桥接命令，禁用 PTY、交互式 shell、SFTP、用户启动脚本和转发。由系统管理员维护授权公钥及账号，专用账号不得拥有 sudo 或可写的登录启动脚本。既有运维 SSH 登录可保留自己的配置。

桥接进程以登录账号的 UID 连接 `/run/dn42-daemon-ssh/api.sock`。访问组 `dn42-ssh` 控制能否建立 Unix socket 连接。守护进程通过 `SO_PEERCRED` 获取 UID，再根据 root 管理的 `sshAccess.principals` 授权。专用账号应具有独立且稳定的 UID。只有 root 可以访问本地恢复 socket。所有管理 TCP HTTP 监听均已移除。

## 撤销与审计

先更新 `sshAccess.principals`，用 `dn42-daemon access-reload` 重载账号权限并关闭受影响的 API 连接。再删除对应 SSH 公钥并终止旧的 SSH 登录会话。只改授权公钥文件会影响后续登录，已认证的 SSH 连接仍需处理。重新登记账号前清理旧会话，并避免将 UID 分配给其他身份。

修改操作的审计 actor 来源为授权 SSH 账号。SSH 登录、公钥指纹和相关连接由 `sshd` 记录。审计日志的哈希链与可选远端锚定独立于 SSH 登录。启用 PGP 远端锚定的节点使用独立的审计签名密钥、GnuPG 和通过系统信任库校验的 HTTPS 端点。含 Bearer 凭据的节点配置仅 root 可读。

## 项目和密钥

桌面端连接目标和凭据在本机按项目及节点绑定。旧项目保存时会移除 PGP 认证字段。旧 HTTP 和 SSH 连接元数据仅供人工核对。导入的项目不会更新本机信任记录。WireGuard 密钥按本地项目和节点隔离。预检仅传密钥引用与摘要，实际值只在管理通道内的授权 apply 上传。

守护进程以 root 管理 BIRD 与系统网络。BIRD 校验限制为 Admin，由独立的非特权 systemd 进程读取候选代次。节点自行维护的文件须在 `bird.allowedNodeIncludes` 逐个登记。保存进代次的副本同时用于校验和生产重载。ReadOnly 仍能查看 BIRD 配置和项目资产，应把内嵌在原文里的凭据视为这些账号可见的数据。

注册、角色和切换步骤见 [运维手册](operations.md#25-ssh-访问配置)。
