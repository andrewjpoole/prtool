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
        if (File.GetAttributes(handle).HasFlag(FileAttributes.Directory))
        {
            throw Refused(resolvedPath, "it is a directory, not a file");
        }

        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode mode = File.GetUnixFileMode(handle);
            if ((mode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            {
                throw Refused(resolvedPath, "it is writable by group or other users; run chmod 600 on it");
            }
        }

        return new Content(resolvedPath, ReadAll(handle, resolvedPath));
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
    }
}
