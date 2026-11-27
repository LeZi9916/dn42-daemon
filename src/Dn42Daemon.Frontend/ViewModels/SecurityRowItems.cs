using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>One diagnostics check rendered on the security page.</summary>
public sealed class DiagnosticRowViewModel
{
    /// <summary>
    /// Initializes a new instance of the DiagnosticRowViewModel class.
    /// </summary>
    /// <param name="check">The check.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public DiagnosticRowViewModel(DiagnosticCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        Check = check;
    }

    /// <summary>
    /// Gets or sets the check.
    /// </summary>
    public DiagnosticCheck Check { get; }

    /// <summary>
    /// Gets or sets the label.
    /// </summary>
    public string Label => Check.Label;

    /// <summary>
    /// Gets or sets the detail.
    /// </summary>
    public string Detail => Check.Detail;

    /// <summary>
    /// Gets or sets the remedy.
    /// </summary>
    public string Remedy => Check.Remedy;

    /// <summary>
    /// Gets a value indicating whether remedy is available.
    /// </summary>
    public bool HasRemedy => !string.IsNullOrWhiteSpace(Check.Remedy);

    /// <summary>
    /// Gets or sets the status Label.
    /// </summary>
    public string StatusLabel => Check.Status switch
    {
        DiagnosticStatus.Ok => "正常",
        DiagnosticStatus.Warning => "注意",
        DiagnosticStatus.Error => "错误",
        _ => Check.Status
    };

    /// <summary>
    /// Gets a value indicating whether ok is active.
    /// </summary>
    public bool IsOk => Check.Status == DiagnosticStatus.Ok;

    /// <summary>
    /// Gets a value indicating whether warning is active.
    /// </summary>
    public bool IsWarning => Check.Status == DiagnosticStatus.Warning;

    /// <summary>
    /// Gets a value indicating whether error is active.
    /// </summary>
    public bool IsError => Check.Status == DiagnosticStatus.Error;
}

/// <summary>Formats a <see cref="DaemonConfigView"/> as grouped read-only text.</summary>
public static class DaemonConfigFormatter
{
    /// <summary>
    /// Performs format.
    /// </summary>
    /// <param name="view">The view.</param>
    /// <returns>The string.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public static string Format(DaemonConfigView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        var builder = new System.Text.StringBuilder();
        builder.AppendLine("[节点]");
        builder.AppendLine("  nodeName        " + view.NodeName);
        builder.AppendLine("  schemaVersion   " + view.SchemaVersion.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine();
        builder.AppendLine("[存储]");
        builder.AppendLine("  root            " + view.StorageRoot);
        builder.AppendLine("  runtime         " + view.RuntimeDirectory);
        builder.AppendLine("  keepGenerations " + view.KeepGenerations.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("  maxTotalBytes   " + view.MaxTotalBytes.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine();
        builder.AppendLine("[Bird]");
        builder.AppendLine("  enabled         " + view.BirdEnabled);
        builder.AppendLine("  binary / ctl    " + view.BirdBinary + " / " + view.BirdCtl);
        builder.AppendLine("  root / config   " + view.BirdRoot + " / " + view.BirdConfigFile);
        builder.AppendLine(
            "  timeouts        reload " +
            view.BirdReloadTimeoutSeconds.ToString(CultureInfo.InvariantCulture) +
            "s · validate " +
            view.BirdValidationTimeoutSeconds.ToString(CultureInfo.InvariantCulture) +
            "s");
        builder.AppendLine();
        builder.AppendLine("[网络]");
        builder.AppendLine("  backend         " + view.NetworkBackend);
        builder.AppendLine("  commitConfirm   " + view.CommitConfirmSeconds.ToString(CultureInfo.InvariantCulture) + "s");
        builder.AppendLine("  reconcile       " + view.ReconcileSeconds.ToString(CultureInfo.InvariantCulture) + "s");
        builder.AppendLine("  interfaces      " + view.InterfacesFile);
        builder.AppendLine("  interfaces.d    " + view.InterfacesDirectory);
        builder.AppendLine();
        builder.AppendLine("[安全]");
        builder.AppendLine("  maxBodyBytes    " + view.MaxBodyBytes.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine();
        builder.AppendLine("[工具与日志]");
        builder.AppendLine("  ip / wg         " + view.IpBinary + " / " + view.WgBinary);
        builder.AppendLine("  logging.level   " + view.LoggingLevel);
        builder.AppendLine(
            "  auditAnchor     " +
            (view.AuditAnchorEnabled
                ? (view.AuditAnchorEndpoint ?? "（未配置 endpoint）") +
                  " · 每 " +
                  view.AuditAnchorIntervalSeconds.ToString(CultureInfo.InvariantCulture) +
                  "s"
                : "未启用"));
        return builder.ToString().TrimEnd();
    }
}
