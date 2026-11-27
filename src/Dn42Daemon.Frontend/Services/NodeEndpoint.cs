using System.Globalization;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Formats the daemon endpoint of a node for display. The fleet list and the connection card
/// share this helper so both always describe the same address.
/// </summary>
public static class NodeEndpoint
{
    /// <summary>
    /// Defines the not Configured constant.
    /// </summary>
    public const string NotConfigured = "未配置连接";

    /// <summary>
    /// Formats a locally enrolled SSH endpoint.
    /// </summary>
    /// <param name="profile">The local profile to describe.</param>
    /// <returns>The SSH target or an unconfigured label.</returns>
    /// <exception cref="ArgumentNullException">The profile is null.</exception>
    public static string Describe(ConnectionProfileModel profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var host = profile.SshHost.Trim();
        if (host.Length == 0)
        {
            return NotConfigured;
        }

        var displayHost = host.Contains(':') && !host.StartsWith('[') ? "[" + host + "]" : host;
        return profile.SshUser + "@" + displayHost + ":" + profile.SshPort.ToString(CultureInfo.InvariantCulture);
    }

}
