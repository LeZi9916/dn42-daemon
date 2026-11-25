using Dn42Daemon.Client;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Translates client/transport failures into actionable Chinese text. Trust related errors get
    /// an explicit next step instead of a generic message.
    /// </summary>
    public static class ConnectionErrors
    {
        /// <summary>
        /// Defines the fingerprint Mismatch constant.
        /// </summary>
        public const string FingerprintMismatch =
            "节点指纹与固定指纹不一致。请核对节点地址与节点名称；如果节点密钥确实已轮换，请把新指纹更新到“固定 PGP 指纹”后重试。";

        /// <summary>
        /// Defines the trust Failure constant.
        /// </summary>
        public const string TrustFailure =
            "节点身份校验失败，无法建立可信连接。请核对固定 PGP 公钥/指纹，并确认没有连到错误的节点或中间人代理。";

        /// <summary>
        /// Performs describe.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns>The string.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
        /// <exception cref="DirectoryNotFoundException">Thrown when the directory cannot be found.</exception>
        /// <exception cref="FileNotFoundException">Thrown when the file cannot be found.</exception>
        /// <exception cref="System.Security.Cryptography.CryptographicException">Thrown when a cryptographic operation fails.</exception>
        /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
        /// <exception cref="InvalidDataException">Thrown when the data is invalid.</exception>
        /// <exception cref="UriFormatException">Thrown when the URI is malformed.</exception>
        public static string Describe(Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception);

            return exception switch
            {
                DaemonClientException daemon => DescribeDaemon(daemon),
                HttpRequestException => "无法连接到 daemon：请检查节点地址、端口与网络连通性。若使用 SSH 隧道，请确认主机、用户与私钥配置。",
                TaskCanceledException => "操作已取消或超时。请检查网络后重试。",
                UnauthorizedAccessException => "无法读取密钥文件：请检查文件路径与访问权限。",
                FileNotFoundException notFound => "找不到文件：" + (string.IsNullOrWhiteSpace(notFound.FileName) ? notFound.Message : notFound.FileName),
                DirectoryNotFoundException => "密钥文件所在目录不存在，请重新选择文件。",
                UriFormatException => "节点地址格式无效，请输入类似 http://127.0.0.1:8787/ 的地址。",
                System.Security.Cryptography.CryptographicException => "私钥解密失败：口令可能不正确，或密钥文件已损坏。",
                InvalidDataException invalid => "密钥或数据格式无法识别：" + invalid.Message,
                IOException io => "文件读写失败：" + io.Message,
                ArgumentException argument => "连接参数无效：" + argument.Message,
                _ => DescribeUnknown(exception)
            };
        }

        /// <summary>
        /// Performs describe Daemon.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns>The string.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public static string DescribeDaemon(DaemonClientException exception)
        {
            ArgumentNullException.ThrowIfNull(exception);

            return exception.Code switch
            {
                "fingerprint_mismatch" => FingerprintMismatch,
                "node_mismatch" => "daemon 报告的节点名与当前配置不一致。请确认填写的节点名称与目标节点一致，再重新连接。",
                "server_identity_mismatch" => TrustFailure,
                "server_signature_invalid" => TrustFailure,
                "session_hmac_invalid" => "会话确认码校验失败，连接可能被篡改。请检查网络路径与节点配置后重新连接。",
                "session_mismatch" => "会话标识不匹配，握手可能被劫持。请断开后重新连接；若持续出现，请检查节点日志。",
                "counter_mismatch" => "会话计数器不匹配，当前连接已失效。请断开并重新连接。",
                "encrypt_failed" => "请求加密失败，会话密钥可能已失效。请重新连接。",
                "decrypt_failed" => "响应解密失败，会话密钥可能已失效。请断开并重新连接。",
                "invalid_response" => "daemon 返回了无法解析的响应。请确认 daemon 版本与前端兼容。",
                "not_connected" => "尚未连接 daemon，请先在节点集群页面连接目标节点。",
                "invalid_profile" => "连接参数不完整：SSH 隧道需要填写主机与用户名。",
                "generation_conflict" => "远端代次已变化（可能有人同时推送）。请重新拉取状态并重新生成计划，避免覆盖他人的变更。",
                "pending_confirmation" => "节点上已有待确认操作。请先确认或回滚该操作，再发起新的推送。",
                "drift_detected" => "检测到节点状态漂移（配置可能被手动修改）。请先核对运行状态，再重新拉取状态并生成计划。",
                "validation_failed" => "配置校验未通过，daemon 已拒绝应用。请根据校验信息修正配置块后重试。",
                "missing_blob" or "invalid_blob" => "推送内容不完整（blob 缺失或哈希无效）。请重新拉取状态后重试；若仍失败，请重新生成推送清单。",
                "schema_unsupported" => "daemon 不支持当前的清单/块版本，请升级 daemon 或前端后重试。",
                "invalid_manifest" => "推送清单无效：" + exception.Message,
                "operation_not_found" => "找不到对应操作（可能已过期或已被清理）。请重新拉取状态后重试。",
                "untrusted_identity" => "客户端身份不在节点的信任列表中。请让节点管理员添加你的 PGP/SSH 身份后重试。",
                "signature_invalid" => "请求签名校验失败：请检查客户端私钥是否与 daemon 信任配置匹配。",
                "session_expired" or "session_unknown" or "session_required" => "会话已失效，请断开后重新连接。",
                "too_many_sessions" => "会话数已达上限，请关闭其他客户端或稍后重连。",
                "trust_changed" => "节点信任配置已变化，请重新连接并核对固定指纹。",
                "counter_rejected" or "replay_detected" or "request_expired" or "request_not_yet_valid" => "会话安全校验失败，请断开后重新连接。",
                "bird_unavailable" => "BIRD 查询失败：请确认 BIRD 正在运行，且 daemon 有权限访问 birdc。" + AppendDetail(exception.Message),
                "ip_not_allowed" => "节点拒绝了当前来源地址。请检查 daemon 的访问控制，或改用 SSH 隧道。",
                "forbidden" => "当前身份没有执行该操作的权限（可能是只读身份）。",
                "not_implemented" => "daemon 尚未实现该接口，请升级 daemon。",
                "reconcile_failed" => "触发对账失败：节点可能正在应用其他变更，或无法读写受管文件。请稍后重试并查看节点日志。",
                "generation_not_found" => "该代次已不存在（可能被保留策略清理）。请刷新代次列表后重试。",
                "missing_secret" => "清单缺少密钥值：请先在“网络资源”页为被隧道引用的密钥设置值，再重新推送。",
                "diagnostics_failed" => "诊断执行失败：daemon 无法读取配置或路径。请查看节点日志。",
                "trust_store_unavailable" => "节点信任库不可用（可能未初始化节点身份）。请在节点上执行 init/identity 后重试。",
                "trust_entry_missing" => "信任条目已不存在，可能已被其他管理员删除。请刷新后重试。",
                "trust_entry_conflict" => "信任条目已存在且内容不同。请先删除旧条目，或使用相同的公钥/principal。",
                "body_too_large" => "请求体过大，请减少单次推送的内容。",
                "internal_error" => "daemon 内部错误，请查看节点日志后重试。",
                "ssh_sign_failed" => "SSH 签名失败：请确认 ssh-keygen 可用、私钥路径正确，并且私钥未被口令保护（或已由 ssh-agent 托管）。",
                "ssh_unavailable" => "未找到 OpenSSH 客户端（ssh/ssh-keygen）。请安装 OpenSSH 并确认其位于 PATH 中。",
                "ssh_tunnel_failed" => "SSH 隧道启动失败：请检查主机、用户、端口与私钥权限。" + AppendDetail(exception.Message),
                "ssh_tunnel_timeout" => "SSH 隧道连接超时：请确认远程主机可达，且 daemon 正在监听配置的远程端口。",
                "http_error" => "daemon 返回 HTTP 错误：" + exception.Message,
                "invalid_request" => "daemon 拒绝了请求：" + exception.Message,
                _ => "daemon 返回错误（" + exception.Code + "）：" + exception.Message
            };
        }

        /// <summary>
        /// Performs describe Unknown.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <returns>The string.</returns>
        private static string DescribeUnknown(Exception exception)
        {
            var typeName = exception.GetType().Name;
            if (typeName.Contains("Pgp", StringComparison.Ordinal) ||
                typeName.Contains("Cipher", StringComparison.Ordinal))
            {
                return "PGP 私钥或口令无效：口令可能不正确，或私钥文件与固定公钥不匹配。";
            }

            if (typeName.Contains("Socket", StringComparison.Ordinal) ||
                typeName.Contains("Network", StringComparison.Ordinal))
            {
                return "网络连接失败：请检查节点地址、端口与防火墙设置。";
            }

            return "连接失败：" + exception.Message;
        }

        /// <summary>
        /// Performs append Detail.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <returns>The string.</returns>
        private static string AppendDetail(string message)
        {
            return string.IsNullOrWhiteSpace(message) ? string.Empty : "（" + message + "）";
        }
    }
}
