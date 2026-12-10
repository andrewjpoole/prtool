using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PrTooling.Cli.Configuration;

/// <summary>
/// Opens the configuration file once and reads its bytes from that one handle (threat model
/// T-CR-8; Faramir WI-00 advisories A1-A3):
/// <list type="number">
/// <item>The directory part is resolved through every symbolic link (and, on Windows, junction
/// or other reparse point), so the <c>fixtures</c>/<c>.prtool</c> check sees the real location.</item>
/// <item>A <c>fixtures</c> or <c>.prtool</c> directory in the given or the resolved path is refused,
/// compared case-insensitively on every OS (stricter than needed on Linux).</item>
/// <item>On Unix the parent directory must not be group- or other-writable (sticky bit or not),
/// because a writable parent lets someone else replace the file by rename.</item>
/// <item>On Unix the file is opened with O_NOFOLLOW, so a symbolic link fails the open itself
/// (no check-then-open gap); the type and mode are checked on the open handle; the same bytes
/// are then hashed and parsed by the caller.</item>
/// <item>After the open, the real path is read from the handle (macOS F_GETPATH, Linux
/// /proc/self/fd, Windows GetFinalPathNameByHandle) and the <c>fixtures</c>/<c>.prtool</c> check
/// runs again on it, because the filesystem may treat other spellings as the same name (Unicode
/// folding on APFS, 8.3 short names on Windows). That path is the one returned and printed. If it
/// cannot be read, the file is refused (Faramir WI-15 B1).</item>
/// </list>
/// On Windows the link check is made on the path before opening, and the mode check is skipped
/// (recorded residual, T-CR-8).
/// </summary>
internal static class SecureConfigFile
{
    public const int MaxBytes = 64 * 1024;

    private static readonly string[] ForbiddenDirectories = ["fixtures", ".prtool"];

    /// <summary>The file's real path and its exact bytes.</summary>
    public sealed record Content(string ResolvedPath, byte[] Bytes);

    /// <exception cref="LocalConfigException">The file is missing, refused or unreadable.</exception>
    public static Content Read(string absolutePath)
    {
        if (absolutePath.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(absolutePath))
        {
            throw new LocalConfigException(LocalConfigException.Format(absolutePath, null, "the path must be absolute"));
        }

        string fullPath = Path.GetFullPath(absolutePath);
        string? directory = Path.GetDirectoryName(fullPath);
        string fileName = Path.GetFileName(fullPath);
        if (directory is null || fileName.Length == 0)
        {
            throw new LocalConfigException(LocalConfigException.Format(fullPath, null, "the path does not name a file"));
        }

        RefuseForbiddenDirectory(fullPath, directory);
        if (!Directory.Exists(directory))
        {
            throw new LocalConfigException(LocalConfigException.Format(fullPath, null, "the file does not exist"));
        }

        string resolvedDirectory = ResolveDirectory(directory, fullPath);
        string resolvedPath = Path.Combine(resolvedDirectory, fileName);
        RefuseForbiddenDirectory(fullPath, resolvedDirectory);

        // Early, readable errors. The authoritative link check is the O_NOFOLLOW open below.
        var info = new FileInfo(resolvedPath);
        if (info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw Refused(resolvedPath, "it is a symbolic link or reparse point; point --config at the real file");
        }

        if (Directory.Exists(resolvedPath))
        {
            throw Refused(resolvedPath, "it is a directory, not a file");
        }

        if (!info.Exists)
        {
            throw new LocalConfigException(LocalConfigException.Format(resolvedPath, null, "the file does not exist"));
        }

        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode parentMode = File.GetUnixFileMode(resolvedDirectory);
            if ((parentMode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            {
                throw Refused(resolvedPath, "its directory is writable by group or other users; run chmod go-w on the directory");
            }
        }

        using SafeFileHandle handle = Open(resolvedPath);

        // The checks above compare spellings. The filesystem may treat other spellings as the
        // same name (APFS folds "\uFB01xtures" and "fixture\u017F" to "fixtures"; Windows has 8.3
        // short names), so the authoritative check runs on the path the open file really has.
        string realPath = RealPath(handle, resolvedPath);
        if (File.GetAttributes(handle).HasFlag(FileAttributes.Directory))
        {
            throw Refused(realPath, "it is a directory, not a file");
        }

        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode mode = File.GetUnixFileMode(handle);
            if ((mode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            {
                throw Refused(realPath, "it is writable by group or other users; run chmod 600 on it");
            }
        }

        return new Content(realPath, ReadAll(handle, realPath));
    }

    /// <summary>
    /// The real path of an open file, taken from the handle rather than from any spelling of its
    /// path (Faramir WI-15 B1), with the <c>fixtures</c>/<c>.prtool</c> refusal applied to it.
    /// Fails closed: if the path cannot be read from the handle, the file is refused.
    /// </summary>
    /// <param name="handle">The open file.</param>
    /// <param name="openedPath">The path it was opened by, for the message when the real path is unavailable.</param>
    internal static string RealPath(SafeFileHandle handle, string openedPath)
    {
        string? realPath = HandlePath.Of(handle);
        string? realDirectory = realPath is null ? null : Path.GetDirectoryName(realPath);
        if (realPath is null || realDirectory is null)
        {
            throw Refused(openedPath, "its real path cannot be read from the open file");
        }

        RefuseForbiddenDirectory(realPath, realDirectory);
        return realPath;
    }

    private static byte[] ReadAll(SafeFileHandle handle, string path)
    {
        byte[] buffer = new byte[MaxBytes + 1];
        int total = 0;
        try
        {
            while (total < buffer.Length)
            {
                int read = RandomAccess.Read(handle, buffer.AsSpan(total), total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }
        }
        catch (NotSupportedException)
        {
            // Pipes, sockets and other unseekable handles.
            throw Refused(path, "it is not a regular file");
        }
        catch (IOException)
        {
            throw new LocalConfigException(LocalConfigException.Format(path, null, "the file cannot be read"));
        }
        catch (UnauthorizedAccessException)
        {
            throw new LocalConfigException(LocalConfigException.Format(path, null, "the file cannot be read (permission denied)"));
        }

        if (total > MaxBytes)
        {
            throw Refused(path, $"it is larger than {MaxBytes} bytes");
        }

        return buffer[..total];
    }

    private static void RefuseForbiddenDirectory(string fullPath, string directory)
    {
        foreach (string segment in directory.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (string forbidden in ForbiddenDirectories)
            {
                if (string.Equals(segment, forbidden, StringComparison.OrdinalIgnoreCase))
                {
                    throw Refused(fullPath, $"it is under a '{forbidden}' directory, where snapshots and benchmark checkouts live");
                }
            }
        }
    }

    /// <summary>Resolves every link in an existing directory path (realpath). Depth-limited.</summary>
    private static string ResolveDirectory(string directory, string fullPath)
    {
        string full = Path.GetFullPath(directory);
        string root = Path.GetPathRoot(full) ?? throw Refused(fullPath, "the path has no root");
        var pending = new List<string>(Split(full[root.Length..]));
        string current = root;
        int links = 0;

        while (pending.Count > 0)
        {
            string segment = pending[0];
            pending.RemoveAt(0);
            string next = Path.Combine(current, segment);
            var info = new DirectoryInfo(next);
            bool isLink = info.LinkTarget is not null
                || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint));
            if (!isLink)
            {
                current = next;
                continue;
            }

            if (++links > 40 || info.LinkTarget is null)
            {
                throw Refused(fullPath, "its directory path has a link that cannot be resolved");
            }

            string target = Path.GetFullPath(Path.Combine(current, info.LinkTarget));
            string targetRoot = Path.GetPathRoot(target) ?? throw Refused(fullPath, "a link in its directory path has no root");
            pending.InsertRange(0, Split(target[targetRoot.Length..]));
            current = targetRoot;
        }

        return current;
    }

    private static string[] Split(string relative) =>
        relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

    private static LocalConfigException Refused(string path, string reason) =>
        new(LocalConfigException.Format(path, null, "refused: " + reason));

    /// <summary>
    /// Opens without following a final symbolic link (Unix: O_NOFOLLOW, so the open itself fails
    /// on a link). Internal so tests can prove the open refuses a link on its own, without the
    /// earlier path checks.
    /// </summary>
    internal static SafeFileHandle Open(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                return File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new LocalConfigException(LocalConfigException.Format(path, null, "the file cannot be opened"));
            }
        }

        UnixOpenFlags flags = UnixOpenFlags.ForCurrentPlatform()
            ?? throw Refused(path, "this operating system has no supported no-follow open");

        int fd = NativeMethods.Open(System.Text.Encoding.UTF8.GetBytes(path + "\0"), flags.ReadOnlyNoFollow);
        if (fd < 0)
        {
            int errno = Marshal.GetLastPInvokeError();
            string reason = errno == flags.ELoop
                ? "refused: it is a symbolic link; point --config at the real file"
                : errno == ENoEnt ? "the file does not exist" : "the file cannot be opened";
            throw new LocalConfigException(LocalConfigException.Format(path, null, reason));
        }

        return new SafeFileHandle((IntPtr)fd, ownsHandle: true);
    }

    private const int ENoEnt = 2;

    /// <summary>Reads the path of an open file from its handle. Null when the OS cannot say.</summary>
    private static class HandlePath
    {
        // <sys/fcntl.h> F_GETPATH; <sys/param.h> MAXPATHLEN.
        private const int MacGetPath = 50;
        private const int MacMaxPathLength = 1024;

        // FILE_NAME_NORMALIZED | VOLUME_NAME_DOS.
        private const uint WindowsNormalizedDosName = 0;

        public static string? Of(SafeFileHandle handle)
        {
            if (handle.IsInvalid || handle.IsClosed)
            {
                return null;
            }

            bool added = false;
            try
            {
                handle.DangerousAddRef(ref added);
                string? path = OperatingSystem.IsMacOS() ? MacOS(handle)
                    : OperatingSystem.IsLinux() ? Linux(handle)
                    : OperatingSystem.IsWindows() ? Windows(handle)
                    : null;
                return path is not null && !path.Contains('\0', StringComparison.Ordinal) && Path.IsPathFullyQualified(path)
                    ? path
                    : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return null;
            }
            finally
            {
                if (added)
                {
                    handle.DangerousRelease();
                }
            }
        }

        private static string? MacOS(SafeFileHandle handle)
        {
            int fd = checked((int)handle.DangerousGetHandle());
            byte[] buffer = new byte[MacMaxPathLength];

            // fcntl(2) is variadic. On Apple arm64 a variadic argument is passed on the stack, not
            // in a register, so the buffer is declared after six padding arguments that fill
            // x2-x7 and push it into the first stack slot. x64 passes it in a register as usual.
            int result = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => NativeMethods.FcntlArm64Variadic(fd, MacGetPath, 0, 0, 0, 0, 0, 0, buffer),
                Architecture.X64 => NativeMethods.Fcntl(fd, MacGetPath, buffer),
                _ => -1,
            };
            if (result == -1)
            {
                return null;
            }

            int length = Array.IndexOf(buffer, (byte)0);
            return length <= 0 ? null : System.Text.Encoding.UTF8.GetString(buffer, 0, length);
        }

        private static string? Linux(SafeFileHandle handle)
        {
            // readlink(2) on the descriptor's /proc entry gives the path of the open file.
            long fd = handle.DangerousGetHandle();
            return new FileInfo("/proc/self/fd/" + fd.ToString(System.Globalization.CultureInfo.InvariantCulture)).LinkTarget;
        }

        private static string? Windows(SafeFileHandle handle)
        {
            char[] buffer = new char[512];
            while (true)
            {
                uint length = NativeMethods.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, WindowsNormalizedDosName);
                if (length == 0)
                {
                    return null;
                }

                if (length < buffer.Length)
                {
                    return StripWin32Prefix(new string(buffer, 0, (int)length));
                }

                if (length > short.MaxValue)
                {
                    return null;
                }

                buffer = new char[length];
            }
        }

        private static string StripWin32Prefix(string path) =>
            path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
            : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
            : path;
    }

    /// <summary>open(2) flag values for O_RDONLY | O_NOFOLLOW | O_CLOEXEC | O_NONBLOCK, and ELOOP.</summary>
    private sealed record UnixOpenFlags(int ReadOnlyNoFollow, int ELoop)
    {
        public static UnixOpenFlags? ForCurrentPlatform()
        {
            if (OperatingSystem.IsMacOS())
            {
                // <sys/fcntl.h>: O_NONBLOCK 0x4, O_NOFOLLOW 0x100, O_CLOEXEC 0x1000000; ELOOP 62.
                return new UnixOpenFlags(0x4 | 0x100 | 0x1000000, 62);
            }

            if (OperatingSystem.IsLinux())
            {
                // asm-generic/fcntl.h: O_NONBLOCK 04000, O_CLOEXEC 02000000; ELOOP 40.
                // O_NOFOLLOW is 0400000 on x86/x64 and 0100000 on arm/arm64.
                int noFollow = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X64 or Architecture.X86 => 0x20000,
                    Architecture.Arm64 or Architecture.Arm => 0x8000,
                    _ => 0,
                };
                return noFollow == 0 ? null : new UnixOpenFlags(0x800 | noFollow | 0x80000, 40);
            }

            return null;
        }
    }

    private static class NativeMethods
    {
        // DllImport rather than LibraryImport, so the project needs no AllowUnsafeBlocks.
        // open(2) is variadic; the optional mode argument is read only with O_CREAT, which is never passed.
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Open(byte[] nulTerminatedUtf8Path, int flags);

        // fcntl(fd, F_GETPATH, buf) on macOS x64.
        [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Fcntl(int fd, int command, byte[] buffer);

        // fcntl(fd, F_GETPATH, buf) on macOS arm64: six padding arguments fill x2-x7 so that the
        // buffer lands in the first stack slot, where the callee reads its variadic argument.
        [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int FcntlArm64Variadic(int fd, int command, nint x2, nint x3, nint x4, nint x5, nint x6, nint x7, byte[] buffer);

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] buffer, uint bufferLength, uint flags);
    }
}
