using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>One trust entry rendered on the security page.</summary>
    public sealed class TrustEntryRowViewModel
    {
        public TrustEntryRowViewModel(TrustEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Entry = entry;
        }

        public TrustEntry Entry { get; }

        public string Name => string.IsNullOrWhiteSpace(Entry.Name) ? "—" : Entry.Name;

        public string MethodLabel => Entry.Method == AuthenticationMethod.Ssh ? "SSH" : "OpenPGP";

        public string MethodKey => Entry.Method == AuthenticationMethod.Ssh ? "ssh" : "pgp";

        public string RoleLabel => Entry.Role == TrustRole.Admin ? "Admin" : "ReadOnly";

        public bool IsAdmin => Entry.Role == TrustRole.Admin;

        public string Identity => Entry.Identity;

        public string FingerprintLabel => string.IsNullOrWhiteSpace(Entry.Fingerprint)
            ? "—"
            : ViewModelFormat.ShortHash(Entry.Fingerprint.Replace(" ", string.Empty, StringComparison.Ordinal), 16);

        public string FullFingerprint => string.IsNullOrWhiteSpace(Entry.Fingerprint) ? "—" : Entry.Fingerprint;

        public string AddedLabel => ViewModelFormat.TimeOrDash(Entry.AddedAt);
    }

    /// <summary>One diagnostics check rendered on the security page.</summary>
    public sealed class DiagnosticRowViewModel
    {
        public DiagnosticRowViewModel(DiagnosticCheck check)
        {
            ArgumentNullException.ThrowIfNull(check);
            Check = check;
        }

        public DiagnosticCheck Check { get; }

        public string Label => Check.Label;

        public string Detail => Check.Detail;

        public string Remedy => Check.Remedy;

        public bool HasRemedy => !string.IsNullOrWhiteSpace(Check.Remedy);

        public string StatusLabel => Check.Status switch
        {
            DiagnosticStatus.Ok => "正常",
            DiagnosticStatus.Warning => "注意",
            DiagnosticStatus.Error => "错误",
            _ => Check.Status
        };

        public bool IsOk => Check.Status == DiagnosticStatus.Ok;

        public bool IsWarning => Check.Status == DiagnosticStatus.Warning;

        public bool IsError => Check.Status == DiagnosticStatus.Error;
    }

    /// <summary>ComboBox item for the trust role.</summary>
    public sealed class TrustRoleOption
    {
        public TrustRoleOption(TrustRole role, string label)
        {
            Role = role;
            Label = label;
        }

        public TrustRole Role { get; }

        public string Label { get; }

        public override string ToString() => Label;
    }

    /// <summary>ComboBox item for the authentication method.</summary>
    public sealed class TrustMethodOption
    {
        public TrustMethodOption(AuthenticationMethod method, string label)
        {
            Method = method;
            Label = label;
        }

        public AuthenticationMethod Method { get; }

        public string Label { get; }

        public override string ToString() => Label;
    }

    public static class SecurityOptions
    {
        public static IReadOnlyList<TrustRoleOption> Roles { get; } =
        [
            new TrustRoleOption(TrustRole.Admin, "Admin（可 apply / confirm / 回滚）"),
            new TrustRoleOption(TrustRole.ReadOnly, "ReadOnly（只读查询）")
        ];

        public static IReadOnlyList<TrustMethodOption> Methods { get; } =
        [
            new TrustMethodOption(AuthenticationMethod.OpenPgp, "OpenPGP 公钥"),
            new TrustMethodOption(AuthenticationMethod.Ssh, "SSH 公钥 + principal")
        ];
    }

    /// <summary>Formats a <see cref="DaemonConfigView"/> as grouped read-only text.</summary>
    public static class DaemonConfigFormatter
    {
        public static string Format(DaemonConfigView view)
        {
            ArgumentNullException.ThrowIfNull(view);

            var builder = new System.Text.StringBuilder();
            builder.AppendLine("[节点]");
            builder.AppendLine("  nodeName        " + view.NodeName);
            builder.AppendLine("  schemaVersion   " + view.SchemaVersion.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("  listen          " + string.Join(", ", view.Listen));
            builder.AppendLine("  allowedCidrs    " + string.Join(", ", view.AllowedCidrs));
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
            builder.AppendLine("  sessionIdle     " + view.SessionIdleMinutes.ToString(CultureInfo.InvariantCulture) + "min");
            builder.AppendLine("  sessionMax      " + view.SessionMaxHours.ToString(CultureInfo.InvariantCulture) + "h");
            builder.AppendLine("  clockSkew       " + view.ClockSkewSeconds.ToString(CultureInfo.InvariantCulture) + "s");
            builder.AppendLine("  maxBodyBytes    " + view.MaxBodyBytes.ToString(CultureInfo.InvariantCulture));
            builder.AppendLine("  trustedRoot     " + view.TrustedRoot);
            builder.AppendLine("  gpg / ssh       " + view.GpgBinary + " / " + view.SshKeygenBinary);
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
}
