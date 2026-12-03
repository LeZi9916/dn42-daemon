using Dn42Daemon.Client;

namespace Dn42Daemon.Frontend.Services;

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
        "节点指纹与固定指纹不一致。请核对节点地址与节点名称；如果节点密钥确实已轮换，请把新指纹更新到本机 SSH 主机指纹后重试。";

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
            HttpRequestException => "无法连接到 daemon：请检查节点地址、端口与网络连通性。请核对 SSH 配置。",
            TaskCanceledException => "操作已取消或超时。请检查网络后重试。",
            UnauthorizedAccessException => "无法读取密钥文件：请检查文件路径与访问权限。",
            FileNotFoundException notFound => "找不到文件：" + (string.IsNullOrWhiteSpace(notFound.FileName) ? notFound.Message : notFound.FileName),
            DirectoryNotFoundException => "密钥文件所在目录不存在，请重新选择文件。",
            UriFormatException => "节点地址格式无效，请填写 SSH 主机名或 IP 地址。",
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
            "fingerprint_mismatch" or "ssh_host_key_mismatch" => FingerprintMismatch,
            "ssh_profile_required" => "请在“编辑节点”的“SSH 连接”页签保存本机配置。",
            "project_changed" => "项目已切换，原连接已关闭。",
            "ssh_connection_failed" or "ssh_transport_failed" => "SSH 连接失败。请核对节点地址、主机指纹和公钥授权。",
            "ssh_authentication_failed" => "节点拒绝了所选 SSH 公钥。请核对 SSH 用户和节点授权。",
            "ssh_profile_changed" => "本机 SSH 配置已变更，请重新发起连接。",
            "ssh_key_passphrase_required" => "所选 SSH 私钥需要口令。",
            "ssh_key_unavailable" => "无法读取或解锁 SSH 私钥。请核对文件权限和私钥口令。",
            "ssh_agent_unavailable" => "无法连接本机 SSH agent。请确认它正在运行，或选择本机私钥文件。",
            "ssh_agent_key_missing" => "本机 SSH agent 没有与指定指纹匹配的密钥。",
            "ssh_connect_timeout" or "request_timeout" => "SSH 连接或请求超时，请检查节点网络和 daemon 状态。",
            "protocol_mismatch" => "daemon 协议版本与客户端不兼容。",
            "operation_journal_unavailable" => "无法保存操作记录。本次请求尚未发送，请检查本机数据目录。",
            "operation_target_changed" => "请返回原项目，使用原 SSH 主机指纹和账号连接原节点，然后查询操作。",
            "operation_outcome_unknown" =>
                "应用结果未确认，操作 ID：" + exception.OperationId + "。请重连相同节点后在运行状态页查询该操作。",
            "node_mismatch" => "daemon 报告的节点名与当前配置不一致。请确认填写的节点名称与目标节点一致，再重新连接。",
            "invalid_response" => "daemon 返回了无法解析的响应。请确认 daemon 版本与前端兼容。",
            "not_connected" => "尚未连接 daemon，请先在节点集群页面连接目标节点。",
            "invalid_profile" => "连接参数不完整：请检查 SSH 主机、用户名、端口、主机指纹和凭据。",
            "generation_conflict" => "远端代次已变化（可能有人同时推送）。请重新拉取状态并重新生成计划，避免覆盖他人的变更。",
            "pending_confirmation" => "节点上已有待确认操作。请先确认或回滚该操作，再发起新的推送。",
            "drift_detected" => "检测到节点状态漂移（配置可能被手动修改）。请先核对运行状态，再重新拉取状态并生成计划。",
            "validation_failed" => "配置校验未通过，daemon 已拒绝应用。请根据校验信息修正配置块后重试。",
            "missing_blob" or "invalid_blob" => "推送内容不完整（blob 缺失或哈希无效）。请重新拉取状态后重试；若仍失败，请重新生成推送清单。",
            "schema_unsupported" => "daemon 不支持当前的清单/块版本，请升级 daemon 或前端后重试。",
            "invalid_manifest" => "推送清单无效：" + exception.Message,
            "operation_not_found" => "找不到对应操作（可能已过期或已被清理）。请重新拉取状态后重试。",
            "bird_unavailable" => "BIRD 查询失败：请确认 BIRD 正在运行，且 daemon 有权限访问 birdc。" + AppendDetail(exception.Message),
            "forbidden" => "当前身份没有执行该操作的权限（可能是只读身份）。",
            "not_implemented" => "daemon 尚未实现该接口，请升级 daemon。",
            "reconcile_failed" => "触发对账失败：节点可能正在应用其他变更，或无法读写受管文件。请稍后重试并查看节点日志。",
            "generation_not_found" => "该代次已不存在（可能被保留策略清理）。请刷新代次列表后重试。",
            "tunnel_adoption_mismatch" => "无法接管隧道。请刷新网络实况，核对项目中的链路参数和密钥与节点匹配后重试。" +
                AppendDetail(exception.Message),
            "missing_secret" => "清单缺少密钥值：请先在“网络资源”中为隧道引用分配 WireGuard 密钥，再重新推送。",
            "diagnostics_failed" => "诊断执行失败：daemon 无法读取配置或路径。请查看节点日志。",
            "body_too_large" => "请求体过大，请减少单次推送的内容。",
            "internal_error" => "daemon 内部错误，请查看节点日志后重试。",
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
