namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Transport used to reach the daemon. Mirrors the connection's <c>useSshTunnel</c> flag as a
    /// labelled choice so the node editor can offer a "连接方式" selector instead of a checkbox.
    /// </summary>
    public sealed class ConnectionModeOption
    {
        /// <summary>
        /// Initializes a selectable transport option.
        /// </summary>
        /// <param name="name">Label shown in the selector.</param>
        /// <param name="hint">Helper text describing how the transport reaches the daemon.</param>
        /// <param name="useSshTunnel">Whether the transport forwards through an SSH tunnel.</param>
        private ConnectionModeOption(string name, string hint, bool useSshTunnel)
        {
            Name = name;
            Hint = hint;
            UseSshTunnel = useSshTunnel;
        }

        /// <summary>
        /// Gets every selectable transport in display order: direct HTTP first, SSH tunnel second.
        /// </summary>
        public static IReadOnlyList<ConnectionModeOption> All { get; } =
        [
            new ConnectionModeOption(
                "HTTP 直连",
                "直接访问 daemon 的 HTTP 地址，需填写节点地址。",
                useSshTunnel: false),
            new ConnectionModeOption(
                "SSH 隧道",
                "通过 SSH 主机把本机临时端口转发到远端 daemon 端口，节点地址由隧道接管。",
                useSshTunnel: true)
        ];

        /// <summary>
        /// Gets the label shown in the "连接方式" selector.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the helper text explaining how the transport reaches the daemon.
        /// </summary>
        public string Hint { get; }

        /// <summary>
        /// Gets a value indicating whether the transport forwards through an SSH tunnel. This is the
        /// value persisted as the connection's <c>useSshTunnel</c> field.
        /// </summary>
        public bool UseSshTunnel { get; }

        /// <summary>
        /// Returns the transport option that matches a persisted tunnel flag.
        /// </summary>
        /// <param name="useSshTunnel">The persisted <c>useSshTunnel</c> value.</param>
        /// <returns>The SSH tunnel option when <paramref name="useSshTunnel"/> is true; otherwise the direct HTTP option.</returns>
        public static ConnectionModeOption Find(bool useSshTunnel)
        {
            return useSshTunnel ? All[1] : All[0];
        }

        /// <summary>
        /// Returns <see cref="Name"/> so plain-text bindings and logs show the label.
        /// </summary>
        /// <returns>The transport label.</returns>
        public override string ToString()
        {
            return Name;
        }
    }
}
