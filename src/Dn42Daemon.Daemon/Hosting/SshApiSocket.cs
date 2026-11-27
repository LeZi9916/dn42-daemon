using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;

namespace Dn42Daemon.Daemon.Hosting;

/// <summary>
/// Defines the Unix socket shared by the daemon and the unprivileged SSH bridge.
/// </summary>
internal static class SshApiSocket
{
    /// <summary>Gets the root-owned API socket directory.</summary>
    internal const string DirectoryPath = "/run/dn42-daemon-ssh";

    /// <summary>Gets the only endpoint used by the daemon API.</summary>
    internal const string Path = DirectoryPath + "/api.sock";

    /// <summary>Gets the local group allowed to reach the API socket.</summary>
    private const string GroupName = "dn42-ssh";

    /// <summary>Defines the private directory creation permissions.</summary>
    private const UnixFileMode OwnerDirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// Prepares the private socket directory and acquires the exclusive listener lock.
    /// </summary>
    /// <returns>The listener lock and its API socket group.</returns>
    /// <exception cref="IOException">The directory, lock, or existing socket cannot be prepared safely.</exception>
    [SupportedOSPlatform("linux")]
    internal static (FileStream ListenerLock, uint GroupId) Prepare()
    {
        var groupId = LinuxLocalSecurity.ResolveGroupId(GroupName);
        LinuxLocalSecurity.VerifyRootDirectory("/run");
        Directory.CreateDirectory(DirectoryPath, OwnerDirectoryMode);
        LinuxLocalSecurity.VerifyRootDirectory(DirectoryPath);
        LinuxLocalSecurity.SetRootGroup(DirectoryPath, groupId);
        File.SetUnixFileMode(DirectoryPath, OwnerDirectoryMode | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);

        var listenerLock = new FileStream(DirectoryPath + "/listener.lock", new FileStreamOptions
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
        try
        {
            RemoveStaleSocket(Path);
            return (listenerLock, groupId);
        }
        catch
        {
            listenerLock.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Removes a root-owned socket inode left behind after shutdown.
    /// </summary>
    /// <param name="path">The verified socket path.</param>
    /// <exception cref="IOException">The path exists and is not a root-owned socket.</exception>
    internal static void RemoveStaleSocket(string path)
    {
        if (!LinuxLocalSecurity.TryInspectPath(path, out var existing))
        {
            return;
        }

        if (existing.UserId != 0 || (existing.Mode & LinuxLocalSecurity.FileTypeMask) != LinuxLocalSecurity.SocketFileType)
        {
            throw new IOException($"'{path}' exists and is not a root-owned Unix socket.");
        }

        File.Delete(path);
    }

    /// <summary>
    /// Allows Kestrel to bind the fixed Unix endpoint and sets restrictive access before listening.
    /// </summary>
    /// <param name="endpoint">The endpoint requested by the socket transport.</param>
    /// <param name="groupId">The group allowed to connect.</param>
    /// <returns>The bound local socket.</returns>
    /// <exception cref="IOException">An unexpected endpoint was requested or secure permissions could not be set.</exception>
    /// <exception cref="PlatformNotSupportedException">The operating system is not Linux.</exception>
    internal static Socket Bind(EndPoint endpoint, uint groupId)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The application socket requires Linux.");
        }

        if (endpoint is not UnixDomainSocketEndPoint || !string.Equals(endpoint.ToString(), Path, StringComparison.Ordinal))
        {
            throw new IOException("The daemon API can only bind its designated Unix socket.");
        }

        var socket = SocketTransportOptions.CreateDefaultBoundListenSocket(endpoint);
        try
        {
            LinuxLocalSecurity.SetRootGroup(Path, groupId);
            File.SetUnixFileMode(Path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
