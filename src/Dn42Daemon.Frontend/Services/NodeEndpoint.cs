using Dn42Daemon.Contracts.Models;
using System.Globalization;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Formats the daemon endpoint of a node for display. The fleet list and the connection card
    /// share this helper so both always describe the same address, including the SSH tunnel form.
    /// </summary>
    public static class NodeEndpoint
    {
        /// <summary>
        /// Defines the not Configured constant.
        /// </summary>
        public const string NotConfigured = "未配置连接";

        /// <summary>
        /// Describes a stored node connection: the direct HTTP base URL, the SSH tunnel endpoint, or
        /// <see cref="NotConfigured"/> when the node has no usable address.
        /// </summary>
        public static string Describe(NodeConnectionSettings? connection)
        {
            if (connection is null)
            {
                return NotConfigured;
            }

            return connection.UseSshTunnel
                ? DescribeTunnel(connection.SshUser, connection.SshHost, connection.SshPort, connection.RemotePort)
                : DescribeDirect(connection.BaseUrl);
        }

        /// <summary>
        /// Describes a fully resolved connection profile. Client identities and legacy profiles are
        /// already merged at this point, so the text matches what a connect attempt would use.
        /// </summary>
        public static string Describe(ConnectionProfileModel profile)
        {
            ArgumentNullException.ThrowIfNull(profile);
            return profile.UseSshTunnel
                ? DescribeTunnel(profile.SshUser, profile.SshHost, profile.SshPort, profile.RemotePort)
                : DescribeDirect(profile.BaseUrl);
        }

        /// <summary>
        /// Performs describe Direct.
        /// </summary>
        /// <param name="baseUrl">The optional base Url.</param>
        /// <returns>The string.</returns>
        private static string DescribeDirect(string? baseUrl)
        {
            var value = baseUrl?.Trim() ?? string.Empty;
            return value.Length == 0 ? NotConfigured : value;
        }

        /// <summary>
        /// Performs describe Tunnel.
        /// </summary>
        /// <param name="user">The optional user.</param>
        /// <param name="host">The optional host.</param>
        /// <param name="sshPort">The ssh Port.</param>
        /// <param name="remotePort">The remote Port.</param>
        /// <returns>The string.</returns>
        private static string DescribeTunnel(string? user, string? host, int sshPort, int remotePort)
        {
            var hostName = host?.Trim() ?? string.Empty;
            if (hostName.Length == 0)
            {
                return NotConfigured;
            }

            var userName = user?.Trim() ?? string.Empty;
            var resolvedSshPort = sshPort > 0 ? sshPort : ConnectionProfileModel.DefaultSshPort;
            var resolvedRemotePort = remotePort > 0 ? remotePort : ConnectionProfileModel.DefaultRemotePort;
            var target = userName.Length == 0 ? hostName : userName + "@" + hostName;
            return target +
                   ":" + resolvedSshPort.ToString(CultureInfo.InvariantCulture) +
                   " → 127.0.0.1:" + resolvedRemotePort.ToString(CultureInfo.InvariantCulture);
        }
    }
}
