using Dn42Daemon.Daemon.Hosting;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Exercises the kernel credentials and path metadata used by the daemon's local security boundary.
/// </summary>
public sealed class LinuxLocalSecurityTests
{
    /// <summary>
    /// Indicates that Linux kernel integration tests are supported on the current test host.
    /// </summary>
    public static bool IsLinux => OperatingSystem.IsLinux();

    /// <summary>
    /// A connected Unix socket exposes the actual local UID on both endpoints.
    /// </summary>
    /// <returns>A task that completes after the socket credentials are verified.</returns>
    [Fact(SkipUnless = nameof(IsLinux), Skip = "Linux SO_PEERCRED is required.")]
    public async Task UnixConnectionExposesItsKernelPeerUid()
    {
        var path = Path.Combine(Path.GetTempPath(), "dn42-" + Guid.NewGuid().ToString("N") + ".sock");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            listener.Bind(new UnixDomainSocketEndPoint(path));
            listener.Listen(1);
            var cancellation = TestContext.Current.CancellationToken;
            await client.ConnectAsync(new UnixDomainSocketEndPoint(path), cancellation);
            using var accepted = await listener.AcceptAsync(cancellation);

            Assert.True(LinuxLocalSecurity.TryGetPeerUserId(accepted, out var clientUid));
            Assert.True(LinuxLocalSecurity.TryGetPeerUserId(client, out var listenerUid));
            Assert.Equal(GetEffectiveUserId(), clientUid);
            Assert.Equal(clientUid, listenerUid);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Filesystem verification reports a symlink instead of the directory at its target.
    /// </summary>
    [Fact(SkipUnless = nameof(IsLinux), Skip = "Linux statx is required.")]
    public void PathInspectionDoesNotFollowLinks()
    {
        var directory = Directory.CreateTempSubdirectory("dn42-ownership-");
        try
        {
            var link = Path.Combine(directory.FullName, "link");
            Directory.CreateSymbolicLink(link, directory.FullName);
            Assert.True(LinuxLocalSecurity.TryInspectPath(directory.FullName, out var target));
            Assert.Equal(LinuxLocalSecurity.DirectoryType, target.Mode & LinuxLocalSecurity.FileTypeMask);
            Assert.Equal(GetEffectiveUserId(), target.UserId);
            Assert.True(LinuxLocalSecurity.TryInspectPath(link, out var linked));
            Assert.NotEqual(LinuxLocalSecurity.DirectoryType, linked.Mode & LinuxLocalSecurity.FileTypeMask);
            Assert.False(LinuxLocalSecurity.TryInspectPath(Path.Combine(directory.FullName, "absent"), out _));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Retrieves the process UID independently of the peer credential lookup.
    /// </summary>
    /// <returns>The effective process UID.</returns>
    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();
}
