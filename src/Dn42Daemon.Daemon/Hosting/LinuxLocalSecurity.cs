using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Dn42Daemon.Daemon.Hosting;

/// <summary>
/// Provides Linux kernel and account operations for the local management boundary.
/// </summary>
internal static class LinuxLocalSecurity
{
    /// <summary>Identifies socket-level Linux options.</summary>
    private const int SolSocket = 1;

    /// <summary>Identifies the Linux option for kernel peer credentials.</summary>
    private const int SoPeerCred = 17;

    /// <summary>Specifies the current working directory to statx.</summary>
    private const int AtFdcwd = -100;

    /// <summary>Prevents statx from following the final symlink.</summary>
    private const int AtSymlinkNoFollow = 0x100;

    /// <summary>Queries the file already open on the supplied descriptor.</summary>
    private const int AtEmptyPath = 0x1000;

    /// <summary>Specifies the file type and access mode in statx.</summary>
    private const uint StatxTypeAndMode = 0x0003;

    /// <summary>Specifies the owner and group IDs in statx.</summary>
    private const uint StatxOwner = 0x0018;

    /// <summary>Selects the file type bits of a Linux inode mode.</summary>
    internal const ushort FileTypeMask = 0xf000;

    /// <summary>Identifies a Linux Unix-domain socket inode.</summary>
    internal const ushort SocketFileType = 0xc000;

    /// <summary>Identifies a Linux directory inode.</summary>
    internal const ushort DirectoryType = 0x4000;

    /// <summary>Identifies a regular Linux file inode.</summary>
    private const ushort RegularFileType = 0x8000;

    /// <summary>Selects the write permission bits for group and other users.</summary>
    internal const ushort NonOwnerWrite = 0x0012;

    /// <summary>Specifies the Linux errno for a nonexistent filesystem path.</summary>
    private const int NoEntry = 2;

    /// <summary>Defines the size of the scratch buffer for local account lookup.</summary>
    private const int AccountBufferSize = 16_384;

    /// <summary>Defines the owned state files and trees read before the daemon can operate.</summary>
    private static readonly string[] s_stateEntries =
    [
        "generations", "blobs", "secrets", "apply-operations", "state.json", "apply-recovery.json",
        "apply-recovery.json.tmp", "commit-confirm.json", "history.jsonl", "audit"
    ];

    /// <summary>
    /// Reads the UID of a connected Unix socket peer directly from Linux.
    /// </summary>
    /// <param name="socket">The connected Unix socket.</param>
    /// <param name="userId">The UID reported by the kernel on success.</param>
    /// <returns>Whether a valid peer UID was available.</returns>
    internal static bool TryGetPeerUserId(Socket socket, out uint userId)
    {
        userId = uint.MaxValue;
        if (!OperatingSystem.IsLinux() || socket.AddressFamily != AddressFamily.Unix)
        {
            return false;
        }

        var size = 12U;
        if (GetSocketOption(socket.SafeHandle, SolSocket, SoPeerCred, out var credentials, ref size) != 0 ||
            size != 12 || credentials.ProcessId <= 0 || credentials.UserId == uint.MaxValue)
        {
            return false;
        }

        userId = credentials.UserId;
        return true;
    }

    /// <summary>
    /// Resolves a local account name using the Linux account database.
    /// </summary>
    /// <param name="name">Account name to resolve.</param>
    /// <returns>The account's UID, or null when lookup fails.</returns>
    internal static uint? ResolveUserId(string name)
    {
        var buffer = new byte[AccountBufferSize];
        return GetUserByName(name, out var user, buffer, (nuint)buffer.Length, out var result) == 0 && result != 0
            ? user.UserId
            : null;
    }

    /// <summary>
    /// Resolves a local group name using the Linux group database.
    /// </summary>
    /// <param name="name">Group name to resolve.</param>
    /// <returns>The group identifier.</returns>
    /// <exception cref="IOException">The group is missing or unavailable.</exception>
    internal static uint ResolveGroupId(string name)
    {
        var buffer = new byte[AccountBufferSize];
        if (GetGroupByName(name, out var group, buffer, (nuint)buffer.Length, out var result) != 0 || result == 0)
        {
            throw new IOException($"Required local group '{name}' does not exist.");
        }

        return group.GroupId;
    }

    /// <summary>
    /// Reads the mode and ownership of a Linux path without following its final symlink.
    /// </summary>
    /// <param name="path">The filesystem path.</param>
    /// <param name="info">The filesystem data reported by the kernel.</param>
    /// <returns>Whether the path exists.</returns>
    /// <exception cref="IOException">The path could not be inspected.</exception>
    internal static bool TryInspectPath(string path, out LinuxFileInfo info)
    {
        if (GetFileInfo(AtFdcwd, path, AtSymlinkNoFollow, StatxTypeAndMode | StatxOwner, out info) == 0 && info.HasRequiredFields)
        {
            return true;
        }

        if (Marshal.GetLastPInvokeError() == NoEntry)
        {
            return false;
        }

        throw new IOException($"Unable to verify ownership and mode of '{path}'.");
    }

    /// <summary>
    /// Rejects writable or non-root-owned directories on a path to a privileged file or socket.
    /// </summary>
    /// <param name="directory">The containing directory to validate, including its ancestors.</param>
    /// <exception cref="IOException">A directory is unavailable, unsafe, or a symbolic link.</exception>
    internal static void VerifyRootDirectory(string directory)
    {
        DirectoryInfo? current = new(Path.GetFullPath(directory));
        while (current is not null)
        {
            if (!TryInspectPath(current.FullName, out var info) || info.UserId != 0 ||
                (info.Mode & FileTypeMask) != DirectoryType || (info.Mode & NonOwnerWrite) != 0)
            {
                throw new IOException($"'{current.FullName}' must be a root-owned directory with no group or other write permission.");
            }

            current = current.Parent;
        }
    }

    /// <summary>
    /// Opens a trusted configuration file for read access and verifies the opened inode.
    /// </summary>
    /// <param name="path">The configured JSON path.</param>
    /// <returns>The opened stream, owned by the caller.</returns>
    /// <exception cref="IOException">The path or opened inode cannot be trusted.</exception>
    /// <exception cref="PlatformNotSupportedException">The current operating system is not Linux.</exception>
    internal static FileStream OpenRootConfiguration(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The daemon security boundary requires Linux.");
        }

        var fullPath = Path.GetFullPath(path);
        VerifyRootDirectory(Path.GetDirectoryName(fullPath)!);
        if (!TryInspectPath(fullPath, out var pathInfo) || pathInfo.UserId != 0 ||
            (pathInfo.Mode & FileTypeMask) != RegularFileType || (pathInfo.Mode & NonOwnerWrite) != 0)
        {
            throw new IOException($"'{fullPath}' must be a root-owned regular file with no group or other write permission.");
        }

        var handle = File.OpenHandle(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var descriptor = handle.DangerousGetHandle().ToInt32();
        if (GetFileInfo(descriptor, string.Empty, AtEmptyPath, StatxTypeAndMode | StatxOwner, out var info) != 0 ||
            !info.HasRequiredFields || info.UserId != 0 || (info.Mode & FileTypeMask) != RegularFileType ||
            (info.Mode & NonOwnerWrite) != 0)
        {
            handle.Dispose();
            throw new IOException($"'{fullPath}' must be a root-owned regular file with no group or other write permission.");
        }

        return new FileStream(handle, FileAccess.Read);
    }

    /// <summary>Checks that an already opened secret-bearing configuration is accessible only by its owner.</summary>
    /// <param name="stream">The opened configuration inode.</param>
    /// <exception cref="IOException">The inode metadata is unavailable or exposes the configuration to another account.</exception>
    internal static void RequireOwnerOnly(FileStream stream)
    {
        const int NonOwnerPermissions = 0x3f;
        var descriptor = stream.SafeFileHandle.DangerousGetHandle().ToInt32();
        if (GetFileInfo(descriptor, string.Empty, AtEmptyPath, StatxTypeAndMode | StatxOwner, out var info) != 0 ||
            !info.HasRequiredFields || info.UserId != 0 || (info.Mode & NonOwnerPermissions) != 0)
        {
            throw new IOException("A daemon configuration containing an audit bearer token must be readable only by root.");
        }
    }

    /// <summary>Rejects untrusted existing state storage before startup or recovery reads any of it.</summary>
    /// <param name="directory">The configured state root.</param>
    /// <exception cref="IOException">A descendant is not a root-owned regular file or trusted directory.</exception>
    internal static void VerifyStateStorage(string directory)
    {
        VerifyRootDirectory(directory);
        var pending = new Stack<string>(s_stateEntries.Select(name => Path.Combine(directory, name))
            .Where(entry => TryInspectPath(entry, out _)));
        while (pending.TryPop(out var entry))
        {
            if (!TryInspectPath(entry, out var info) || info.UserId != 0 || (info.Mode & NonOwnerWrite) != 0)
            {
                throw new IOException("Node state storage contains an untrusted entry.");
            }

            switch (info.Mode & FileTypeMask)
            {
                case DirectoryType:
                    foreach (var child in Directory.EnumerateFileSystemEntries(entry))
                    {
                        pending.Push(child);
                    }

                    break;
                case RegularFileType:
                    break;
                default:
                    throw new IOException("Node state storage must contain only directories and regular files.");
            }
        }
    }

    /// <summary>
    /// Updates the group that may connect to a freshly created local Unix socket.
    /// </summary>
    /// <param name="path">Path to the new socket inode.</param>
    /// <param name="groupId">Group ID to assign.</param>
    /// <exception cref="IOException">Ownership could not be updated.</exception>
    internal static void SetRootGroup(string path, uint groupId)
    {
        if (ChangeOwner(path, 0, groupId) != 0)
        {
            throw new IOException($"Unable to set socket group for '{path}'.");
        }
    }

    /// <summary>Represents the Linux ucred fields returned by SO_PEERCRED.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PeerCredentials
    {
        /// <summary>Stores the peer process ID.</summary>
        public int ProcessId;

        /// <summary>Stores the peer effective user ID at connection time.</summary>
        public uint UserId;

        /// <summary>Stores the peer effective group ID at connection time.</summary>
        public uint GroupId;
    }

    /// <summary>Represents the fields filled by Linux getpwnam_r.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct LinuxUser
    {
        /// <summary>Stores the account name pointer.</summary>
        public nint Name;

        /// <summary>Stores the password marker pointer.</summary>
        public nint Password;

        /// <summary>Stores the assigned Linux UID.</summary>
        public uint UserId;

        /// <summary>Stores the primary group ID.</summary>
        public uint GroupId;

        /// <summary>Stores the descriptive account field pointer.</summary>
        public nint Description;

        /// <summary>Stores the home directory pointer.</summary>
        public nint Home;

        /// <summary>Stores the login shell pointer.</summary>
        public nint Shell;
    }

    /// <summary>Represents the fields filled by Linux getgrnam_r.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct LinuxGroup
    {
        /// <summary>Stores the group name pointer.</summary>
        public nint Name;

        /// <summary>Stores the password marker pointer.</summary>
        public nint Password;

        /// <summary>Stores the assigned Linux GID.</summary>
        public uint GroupId;

        /// <summary>Stores the pointer to the member list.</summary>
        public nint Members;
    }

    /// <summary>Reads the required fields of the fixed-size Linux statx record.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    internal struct LinuxFileInfo
    {
        /// <summary>Identifies which fields returned data.</summary>
        [FieldOffset(0)]
        public uint Mask;

        /// <summary>Stores the numeric file owner.</summary>
        [FieldOffset(20)]
        public uint UserId;

        /// <summary>Stores the numeric file group.</summary>
        [FieldOffset(24)]
        public uint GroupId;

        /// <summary>Stores the file type and Unix permissions.</summary>
        [FieldOffset(28)]
        public ushort Mode;

        /// <summary>Indicates whether the kernel returned all fields used for validation.</summary>
        public readonly bool HasRequiredFields => (Mask & (StatxTypeAndMode | StatxOwner)) == (StatxTypeAndMode | StatxOwner);
    }

    /// <summary>Reads one kernel socket option.</summary>
    /// <param name="handle">The socket descriptor.</param>
    /// <param name="level">The socket option level.</param>
    /// <param name="option">The option identifier.</param>
    /// <param name="value">The returned peer credentials.</param>
    /// <param name="size">The buffer length supplied and returned.</param>
    /// <returns>Zero when successful.</returns>
    [DllImport("libc", EntryPoint = "getsockopt")]
    private static extern int GetSocketOption(SafeSocketHandle handle, int level, int option, out PeerCredentials value, ref uint size);

    /// <summary>Looks up a named account using Linux NSS.</summary>
    /// <param name="name">The local account name.</param>
    /// <param name="user">The returned account structure.</param>
    /// <param name="buffer">Scratch space for the account strings.</param>
    /// <param name="size">The size of the scratch buffer.</param>
    /// <param name="result">A nonzero pointer when the account exists.</param>
    /// <returns>Zero when lookup completes without error.</returns>
    [DllImport("libc", EntryPoint = "getpwnam_r")]
    private static extern int GetUserByName(string name, out LinuxUser user, byte[] buffer, nuint size, out nint result);

    /// <summary>Looks up a named group using Linux NSS.</summary>
    /// <param name="name">The local group name.</param>
    /// <param name="group">The returned group structure.</param>
    /// <param name="buffer">Scratch space for the group strings.</param>
    /// <param name="size">The size of the scratch buffer.</param>
    /// <param name="result">A nonzero pointer when the group exists.</param>
    /// <returns>Zero when lookup completes without error.</returns>
    [DllImport("libc", EntryPoint = "getgrnam_r")]
    private static extern int GetGroupByName(string name, out LinuxGroup group, byte[] buffer, nuint size, out nint result);

    /// <summary>Reads Linux statx data for a named path or open descriptor.</summary>
    /// <param name="descriptor">The directory or open file descriptor.</param>
    /// <param name="path">The path relative to the descriptor.</param>
    /// <param name="flags">Controls symlink and descriptor handling.</param>
    /// <param name="mask">The requested fields.</param>
    /// <param name="info">The returned metadata.</param>
    /// <returns>Zero on success.</returns>
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int GetFileInfo(int descriptor, string path, int flags, uint mask, out LinuxFileInfo info);

    /// <summary>Assigns owner and group IDs to a Linux path.</summary>
    /// <param name="path">The protected socket path.</param>
    /// <param name="uid">The numeric owner.</param>
    /// <param name="gid">The numeric group.</param>
    /// <returns>Zero on success.</returns>
    [DllImport("libc", EntryPoint = "chown")]
    private static extern int ChangeOwner(string path, uint uid, uint gid);
}
