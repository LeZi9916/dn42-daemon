using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>One trust entry rendered on the security page.</summary>
    public sealed class TrustEntryRowViewModel
    {
        /// <summary>
        /// Initializes a new instance of the TrustEntryRowViewModel class.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public TrustEntryRowViewModel(TrustEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Entry = entry;
        }

        /// <summary>
        /// Gets or sets the entry.
        /// </summary>
        public TrustEntry Entry { get; }

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        public string Name => string.IsNullOrWhiteSpace(Entry.Name) ? "—" : Entry.Name;

        /// <summary>
        /// Gets or sets the method Label.
        /// </summary>
        public string MethodLabel => Entry.Method == AuthenticationMethod.Ssh ? "SSH" : "OpenPGP";

        /// <summary>
        /// Gets or sets the method Key.
        /// </summary>
        public string MethodKey => Entry.Method == AuthenticationMethod.Ssh ? "ssh" : "pgp";

        /// <summary>
        /// Gets or sets the role Label.
        /// </summary>
        public string RoleLabel => Entry.Role == TrustRole.Admin ? "Admin" : "ReadOnly";

        /// <summary>
        /// Gets a value indicating whether admin is active.
        /// </summary>
        public bool IsAdmin => Entry.Role == TrustRole.Admin;

        /// <summary>
        /// Gets or sets the identity.
        /// </summary>
        public string Identity => Entry.Identity;

        /// <summary>
        /// Gets or sets the fingerprint Label.
        /// </summary>
        public string FingerprintLabel => string.IsNullOrWhiteSpace(Entry.Fingerprint)
            ? "—"
            : ViewModelFormat.ShortHash(Entry.Fingerprint.Replace(" ", string.Empty, StringComparison.Ordinal), 16);

        /// <summary>
        /// Gets or sets the full Fingerprint.
        /// </summary>
        public string FullFingerprint => string.IsNullOrWhiteSpace(Entry.Fingerprint) ? "—" : Entry.Fingerprint;

        /// <summary>
        /// Gets or sets the added Label.
        /// </summary>
        public string AddedLabel => ViewModelFormat.TimeOrDash(Entry.AddedAt);
    }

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

    /// <summary>ComboBox item for the trust role.</summary>
    public sealed class TrustRoleOption
    {
        /// <summary>
        /// Initializes a new instance of the TrustRoleOption class.
        /// </summary>
        /// <param name="role">The role.</param>
        /// <param name="label">The label.</param>
        public TrustRoleOption(TrustRole role, string label)
        {
            Role = role;
            Label = label;
        }

        /// <summary>
        /// Gets or sets the role.
        /// </summary>
        public TrustRole Role { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Returns a string representation of the current object.
        /// </summary>
        /// <returns>A string representation of the current object.</returns>
        public override string ToString() => Label;
    }

    /// <summary>ComboBox item for the authentication method.</summary>
    public sealed class TrustMethodOption
    {
        /// <summary>
        /// Initializes a new instance of the TrustMethodOption class.
        /// </summary>
        /// <param name="method">The method.</param>
        /// <param name="label">The label.</param>
        public TrustMethodOption(AuthenticationMethod method, string label)
        {
            Method = method;
            Label = label;
        }

        /// <summary>
        /// Gets or sets the method.
        /// </summary>
        public AuthenticationMethod Method { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Returns a string representation of the current object.
        /// </summary>
        /// <returns>A string representation of the current object.</returns>
        public override string ToString() => Label;
    }

    /// <summary>
    /// Represents security Options.
    /// </summary>
    public static class SecurityOptions
    {
        /// <summary>
        /// Gets or sets the roles.
        /// </summary>
        public static IReadOnlyList<TrustRoleOption> Roles { get; } =
        [
            new TrustRoleOption(TrustRole.Admin, "Admin（可 apply / confirm / 回滚）"),
            new TrustRoleOption(TrustRole.ReadOnly, "ReadOnly（只读查询）")
        ];

        /// <summary>
        /// Gets or sets the methods.
        /// </summary>
        public static IReadOnlyList<TrustMethodOption> Methods { get; } =
        [
            new TrustMethodOption(AuthenticationMethod.OpenPgp, "OpenPGP 公钥"),
            new TrustMethodOption(AuthenticationMethod.Ssh, "SSH 公钥 + principal")
        ];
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
