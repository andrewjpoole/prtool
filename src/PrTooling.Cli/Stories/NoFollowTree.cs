using System.Runtime.InteropServices;
using System.Text;

namespace PrTooling.Cli.Stories;

/// <summary>
/// Directory-handle based tree operations for removing a PR (macOS and Linux). Every step is relative to a directory handle that was
/// opened with O_NOFOLLOW | O_DIRECTORY, so a link swapped in at any time is either refused (the open fails) or removed as a link
/// (<c>unlinkat</c> never follows its last component); it is never followed, and no path is ever re-resolved. Names come from reading the
/// directory through its own handle. Not for any other use: it deletes.
/// </summary>
internal static class NoFollowTree
{
    internal const int MaxDepth = 64;

    private const int ReadOnly = 0;

    // d_type values (both platforms).
    private const byte TypeRegular = 8;

    /// <summary>The errno of a failed open: 0 means success.</summary>
    internal readonly record struct Opened(int Fd, int Errno)
    {
        public bool Ok => Fd >= 0;

        public bool Missing => Errno == 2;
    }

    public static bool Supported => OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    /// <summary>Opens the directory at an absolute <paramref name="path"/>; its last component must not be a link.</summary>
    public static Opened OpenRoot(string path)
    {
        if (!Supported || path.Contains('\0', StringComparison.Ordinal))
        {
            return new Opened(-1, -1);
        }

        int fd = Native.Open(Utf8(path), DirectoryFlags());
        return fd < 0 ? new Opened(-1, Marshal.GetLastPInvokeError()) : new Opened(fd, 0);
    }

    /// <summary>Opens the child directory <paramref name="name"/> of <paramref name="directory"/> without following a link.</summary>
    public static Opened OpenChild(int directory, string name)
    {
        int fd = Native.OpenAt(directory, Utf8(name), DirectoryFlags());
        return fd < 0 ? new Opened(-1, Marshal.GetLastPInvokeError()) : new Opened(fd, 0);
    }

    public static void Close(int fd)
    {
        if (fd >= 0)
        {
            _ = Native.Close(fd);
        }
    }

    /// <summary>Removes the empty directory <paramref name="name"/> of <paramref name="directory"/>; false when it is not empty or gone.</summary>
    public static bool RemoveEmptyDirectory(int directory, string name) => Native.UnlinkAt(directory, Utf8(name), RemoveDirectoryFlag()) == 0;

    /// <summary>Removes a file or a link (never a directory, never a link's target) named <paramref name="name"/> in <paramref name="directory"/>.</summary>
    public static bool RemoveFile(int directory, string name) => Native.UnlinkAt(directory, Utf8(name), 0) == 0;

    /// <summary>
    /// Deletes everything inside the directory <paramref name="directory"/> (not the directory itself). Returns the number of regular files
    /// whose names end in <paramref name="countSuffix"/> found at its top level, or -1 when something could not be deleted.
    /// </summary>
    public static int DeleteContents(int directory, string countSuffix) => DeleteContents(directory, 0, countSuffix);

    private static int DeleteContents(int directory, int depth, string? countSuffix)
    {
        if (depth >= MaxDepth)
        {
            return -1;
        }

        List<(string Name, byte Type)>? entries = List(directory);
        if (entries is null)
        {
            return -1;
        }

        int counted = 0;
        foreach ((string name, byte type) in entries)
        {
            if (countSuffix is not null && type == TypeRegular && name.EndsWith(countSuffix, StringComparison.Ordinal))
            {
                counted++;
            }

            Opened child = OpenChild(directory, name);
            if (child.Ok)
            {
                // A real directory, held by handle: empty it, then remove it from its parent by name.
                bool emptied;
                try
                {
                    emptied = DeleteContents(child.Fd, depth + 1, null) >= 0;
                }
                finally
                {
                    Close(child.Fd);
                }

                if (!emptied || !RemoveEmptyDirectory(directory, name))
                {
                    return -1;
                }

                continue;
            }

            // Not a directory we may open: a file, or a link (to anything, even a directory). unlinkat removes it as it is.
            if (!RemoveFile(directory, name))
            {
                return -1;
            }
        }

        return counted;
    }

    private static List<(string Name, byte Type)>? List(int directory)
    {
        int duplicate = Native.Dup(directory);
        if (duplicate < 0)
        {
            return null;
        }

        IntPtr stream = Native.FdOpenDir(duplicate);
        if (stream == IntPtr.Zero)
        {
            Close(duplicate);
            return null;
        }

        var result = new List<(string, byte)>();
        try
        {
            while (true)
            {
                IntPtr entry = Native.ReadDir(stream);
                if (entry == IntPtr.Zero)
                {
                    return result;
                }

                // struct dirent: d_type and d_name sit at different offsets on macOS and Linux.
                int typeOffset = OperatingSystem.IsMacOS() ? 20 : 18;
                int nameOffset = OperatingSystem.IsMacOS() ? 21 : 19;
                byte type = Marshal.ReadByte(entry, typeOffset);
                string? name = Marshal.PtrToStringUTF8(entry + nameOffset);
                if (!string.IsNullOrEmpty(name) && name is not ("." or ".."))
                {
                    result.Add((name, type));
                }
            }
        }
        finally
        {
            _ = Native.CloseDir(stream);
        }
    }

    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value + "\0");

    private static int DirectoryFlags()
    {
        if (OperatingSystem.IsMacOS())
        {
            // O_RDONLY | O_NOFOLLOW 0x100 | O_DIRECTORY 0x100000 | O_CLOEXEC 0x1000000.
            return ReadOnly | 0x100 | 0x100000 | 0x1000000;
        }

        // Linux: O_CLOEXEC 02000000; O_NOFOLLOW and O_DIRECTORY differ by architecture (x86: 0x20000 and 0x10000; arm: 0x8000 and 0x4000).
        bool arm = RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm;
        return ReadOnly | (arm ? 0x8000 : 0x20000) | (arm ? 0x4000 : 0x10000) | 0x80000;
    }

    private static int RemoveDirectoryFlag() => OperatingSystem.IsMacOS() ? 0x80 : 0x200;

    private static class Native
    {
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Open(byte[] path, int flags);

        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int OpenAt(int directory, byte[] path, int flags);

        [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int UnlinkAt(int directory, byte[] path, int flags);

        [DllImport("libc", EntryPoint = "close")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Close(int fd);

        [DllImport("libc", EntryPoint = "dup", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Dup(int fd);

        [DllImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern IntPtr FdOpenDir(int fd);

        [DllImport("libc", EntryPoint = "readdir")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern IntPtr ReadDir(IntPtr stream);

        [DllImport("libc", EntryPoint = "closedir")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int CloseDir(IntPtr stream);
    }
}
