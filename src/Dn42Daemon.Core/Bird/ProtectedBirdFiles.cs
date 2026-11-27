using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace Dn42Daemon.Core.Bird;

/// <summary>Protects the filesystem boundary used for BIRD inputs and installed files.</summary>
internal static class ProtectedBirdFiles
{
    /// <summary>Requests Linux inode type, mode, hard-link count and ownership.</summary>
    private const uint StatFields = 0x001f;

    /// <summary>Prevents statx from following the final link.</summary>
    private const int NoFollow = 0x0100;

    /// <summary>Queries an already open file by descriptor.</summary>
    private const int EmptyPath = 0x1000;

    /// <summary>Opens a Linux file without following the final link, blocking on special files or inheriting the descriptor.</summary>
    private static readonly int s_safeOpenFlags = 0x00800 | 0x80000 |
        (RuntimeInformation.ProcessArchitecture is Architecture.Arm or Architecture.Arm64 ? 0x8000 : 0x20000);

    /// <summary>Specifies the Linux mode bits for the regular file type.</summary>
    private const ushort RegularFile = 0x8000;

    /// <summary>Specifies the Linux mode bits for the directory type.</summary>
    private const ushort DirectoryType = 0x4000;

    /// <summary>Determines the expected Linux file owner for the current process.</summary>
    private static readonly uint s_owner = OperatingSystem.IsLinux() ? GetEffectiveUserId() : 0;

    /// <summary>Verifies a directory and all its ancestors on Linux.</summary>
    /// <param name="path">Absolute path to inspect.</param>
    /// <param name="allowMissing">Whether missing directories may be created after verification.</param>
    /// <exception cref="BirdConfigurationException">A directory cannot be trusted.</exception>
    internal static void VerifyDirectory(string path, bool allowMissing = false)
    {
        var current = new DirectoryInfo(path);
        var leaf = true;
        do
        {
            var kind = Inspect(current.FullName, isAncestor: !leaf);
            if (kind != ProtectedEntry.Directory && (kind != ProtectedEntry.Missing || !allowMissing))
            {
                throw new BirdConfigurationException($"BIRD directory '{current.FullName}' is unavailable or unsafe.");
            }

            if (!OperatingSystem.IsLinux())
            {
                return;
            }

            current = current.Parent;
            leaf = false;
        }
        while (current is not null);
    }

    /// <summary>Returns the type of a protected inode without following the final link.</summary>
    /// <param name="path">Path to inspect.</param>
    /// <param name="isAncestor">Whether a root-owned sticky ancestor or system directory may be used.</param>
    /// <returns>The verified type or the indication that the path does not exist.</returns>
    /// <exception cref="BirdConfigurationException">The path is a link, ambiguous, or writable by another user.</exception>
    internal static ProtectedEntry Inspect(string path, bool isAncestor = false)
    {
        if (!OperatingSystem.IsLinux())
        {
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new BirdConfigurationException($"BIRD path '{path}' is a symbolic link.");
                }

                return (attributes & FileAttributes.Directory) != 0
                    ? ProtectedEntry.Directory
                    : ProtectedEntry.Regular;
            }
            catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                return ProtectedEntry.Missing;
            }
        }

        if (GetStat(-100, path, NoFollow, StatFields, out var info) != 0)
        {
            if (Marshal.GetLastPInvokeError() == 2)
            {
                return ProtectedEntry.Missing;
            }

            throw new BirdConfigurationException($"Cannot inspect protected BIRD path '{path}'.");
        }

        var type = info._mode & 0xf000;
        var nonOwnerWrite = (info._mode & 0x0012) != 0;
        var stickyRootAncestor = isAncestor && info._owner == 0 && (info._mode & 0x0200) != 0;
        if ((info._mask & StatFields) != StatFields ||
            (info._owner != s_owner && (!isAncestor || info._owner != 0)) ||
            (nonOwnerWrite && !stickyRootAncestor) ||
            (type != RegularFile && type != DirectoryType) ||
            (type == RegularFile && info._linkCount != 1))
        {
            throw new BirdConfigurationException($"BIRD path '{path}' has unsafe ownership, permissions or inode type.");
        }

        return type == DirectoryType ? ProtectedEntry.Directory : ProtectedEntry.Regular;
    }

    /// <summary>Opens an existing protected regular file without following links.</summary>
    /// <param name="path">Absolute root-managed path.</param>
    /// <returns>An open stream owned by the caller.</returns>
    /// <exception cref="BirdConfigurationException">The path or opened inode is unsafe.</exception>
    internal static FileStream OpenRegularFile(string path)
    {
        VerifyDirectory(Path.GetDirectoryName(path)!);
        if (Inspect(path) != ProtectedEntry.Regular)
        {
            throw new BirdConfigurationException($"Protected BIRD file '{path}' does not exist.");
        }

        if (!OperatingSystem.IsLinux())
        {
            return File.OpenRead(path);
        }

        var descriptor = Open(path, s_safeOpenFlags);
        if (descriptor < 0)
        {
            throw new BirdConfigurationException($"Cannot open protected BIRD file '{path}'.");
        }

        var handle = new SafeFileHandle((nint)descriptor, ownsHandle: true);
        if (GetStat(descriptor, string.Empty, EmptyPath, StatFields, out var info) != 0 ||
            (info._mask & StatFields) != StatFields || (info._mode & 0xf000) != RegularFile ||
            info._owner != s_owner || (info._mode & 0x0012) != 0 || info._linkCount != 1)
        {
            handle.Dispose();
            throw new BirdConfigurationException($"BIRD file '{path}' changed or became unsafe while opening it.");
        }

        return new FileStream(handle, FileAccess.Read);
    }

    /// <summary>Resolves the configured local BIRD group when the daemon is running as root.</summary>
    /// <param name="name">Name of the group permitted to read installed files.</param>
    /// <returns>The group ID, or null for unprivileged tests and other platforms.</returns>
    /// <exception cref="BirdConfigurationException">A configured group cannot be found.</exception>
    internal static uint? ResolveReaderGroup(string? name)
    {
        if (!OperatingSystem.IsLinux() || s_owner != 0 || name is null)
        {
            return null;
        }

        var buffer = new byte[16_384];
        if (GetGroup(name, out var group, buffer, (nuint)buffer.Length, out var result) != 0 || result == 0)
        {
            throw new BirdConfigurationException($"The configured BIRD read group '{name}' does not exist.");
        }

        return group._id;
    }

    /// <summary>Assigns read access while preserving root ownership.</summary>
    /// <param name="path">A freshly created or verified inode.</param>
    /// <param name="groupId">Optional group permitted to read the inode.</param>
    /// <param name="isDirectory">Whether traversal permission is required.</param>
    /// <exception cref="BirdConfigurationException">Group ownership cannot be set.</exception>
    internal static void RestrictPermissions(string path, uint? groupId, bool isDirectory)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        if (groupId is { } gid && SetGroup(path, uint.MaxValue, gid) != 0)
        {
            throw new BirdConfigurationException($"Cannot set the BIRD read group on '{path}'.");
        }

        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        if (groupId.HasValue)
        {
            mode |= UnixFileMode.GroupRead;
        }

        if (isDirectory)
        {
            mode |= UnixFileMode.UserExecute;
            if (groupId.HasValue)
            {
                mode |= UnixFileMode.GroupExecute;
            }
        }

        File.SetUnixFileMode(path, mode);
    }

    /// <summary>Stores the Linux statx ABI fields used to validate trusted paths.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct FileStat
    {
        /// <summary>Contains the fields returned by statx.</summary>
        [FieldOffset(0)]
        internal uint _mask;

        /// <summary>Contains the number of hard links referencing the inode.</summary>
        [FieldOffset(16)]
        internal uint _linkCount;

        /// <summary>Contains the Linux file owner.</summary>
        [FieldOffset(20)]
        internal uint _owner;

        /// <summary>Contains Linux inode type and permission bits.</summary>
        [FieldOffset(28)]
        internal ushort _mode;
    }

    /// <summary>Stores the Linux group database entry.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GroupInfo
    {
        /// <summary>Pointer to the group name.</summary>
        private nint _name;

        /// <summary>Pointer to the legacy group password field.</summary>
        private nint _password;

        /// <summary>Contains the group ID.</summary>
        internal uint _id;

        /// <summary>Pointer to supplementary membership strings.</summary>
        private nint _members;
    }

    /// <summary>Gets the process owner used to validate files.</summary>
    /// <returns>The effective Linux UID.</returns>
    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();

    // Linux libc takes UTF-8 path and account-name strings.
#pragma warning disable CA2101
    /// <summary>Reads metadata without following links.</summary>
    /// <param name="descriptor">Base descriptor, or the current working directory sentinel.</param>
    /// <param name="path">Path or an empty descriptor-relative pathname.</param>
    /// <param name="flags">Linux statx lookup flags.</param>
    /// <param name="fields">Metadata fields to query.</param>
    /// <param name="result">The output buffer.</param>
    /// <returns>Zero when metadata was read.</returns>
    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int GetStat(int descriptor, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint fields, out FileStat result);

    /// <summary>Opens a protected path with Linux flags.</summary>
    /// <param name="path">File to open.</param>
    /// <param name="flags">Read-only open flags.</param>
    /// <returns>The descriptor or a negative error value.</returns>
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    /// <summary>Resolves a group using the Linux account database.</summary>
    /// <param name="name">Group to resolve.</param>
    /// <param name="group">Group returned by libc.</param>
    /// <param name="buffer">Storage for the group data.</param>
    /// <param name="length">Size of the scratch buffer.</param>
    /// <param name="result">A non-null result indicates the group exists.</param>
    /// <returns>Zero when lookup completed.</returns>
    [DllImport("libc", EntryPoint = "getgrnam_r")]
    private static extern int GetGroup([MarshalAs(UnmanagedType.LPUTF8Str)] string name, out GroupInfo group, byte[] buffer, nuint length, out nint result);

    /// <summary>Sets the group on a verified BIRD path.</summary>
    /// <param name="path">The protected file or directory.</param>
    /// <param name="uid">The owner, or the sentinel to preserve it.</param>
    /// <param name="gid">The requested group.</param>
    /// <returns>Zero when ownership was updated.</returns>
    [DllImport("libc", EntryPoint = "chown", SetLastError = true)]
    private static extern int SetGroup([MarshalAs(UnmanagedType.LPUTF8Str)] string path, uint uid, uint gid);
#pragma warning restore CA2101
}

/// <summary>Identifies the supported types of verified BIRD filesystem entries.</summary>
internal enum ProtectedEntry
{
    /// <summary>The entry does not exist.</summary>
    Missing,

    /// <summary>The entry is a single-linked regular file.</summary>
    Regular,

    /// <summary>The entry is a protected directory.</summary>
    Directory
}
