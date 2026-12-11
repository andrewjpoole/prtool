using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PrTooling.Store.Io;

/// <summary>
/// Canonical (real) paths, read from the filesystem rather than from a spelling of the path
/// (retro RA-4: path security decisions run on the canonical path from the opened handle).
/// Directories: realpath(3). Open files: macOS F_GETPATH, Linux /proc/self/fd. Both return
/// null when the operating system cannot say; callers treat null as a refusal (fail closed).
/// Windows is not supported for snapshot storage in M0 (ADR-0001: macOS and Linux).
/// </summary>
internal static class CanonicalPath
{
    // <sys/fcntl.h> F_GETPATH; <sys/param.h> MAXPATHLEN.
    private const int MacGetPath = 50;
    private const int MacMaxPathLength = 1024;

    /// <summary>The real path of an existing directory (every link resolved, on-disk case), or null.</summary>
    public static string? OfDirectory(string path)
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux())
        {
            return null;
        }

        if (path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        IntPtr resolved = NativeMethods.RealPath(System.Text.Encoding.UTF8.GetBytes(path + "\0"), IntPtr.Zero);
        if (resolved == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            string? text = Marshal.PtrToStringUTF8(resolved);
            return text is not null && Path.IsPathFullyQualified(text) && Directory.Exists(text) ? text : null;
        }
        finally
        {
            NativeMethods.Free(resolved);
        }
    }

    /// <summary>The real path of an open file, taken from its handle, or null.</summary>
    public static string? OfHandle(SafeFileHandle handle)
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

        // fcntl(2) is variadic. On Apple arm64 a variadic argument is passed on the stack, so six
        // padding arguments fill x2-x7 and push the buffer into the first stack slot.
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
        long fd = handle.DangerousGetHandle();
        return new FileInfo("/proc/self/fd/" + fd.ToString(System.Globalization.CultureInfo.InvariantCulture)).LinkTarget;
    }

    private static class NativeMethods
    {
        // realpath(path, NULL) returns a malloc'd buffer that the caller frees.
        [DllImport("libc", EntryPoint = "realpath", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern IntPtr RealPath(byte[] nulTerminatedUtf8Path, IntPtr resolved);

        [DllImport("libc", EntryPoint = "free")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern void Free(IntPtr pointer);

        [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Fcntl(int fd, int command, byte[] buffer);

        [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int FcntlArm64Variadic(int fd, int command, nint x2, nint x3, nint x4, nint x5, nint x6, nint x7, byte[] buffer);
    }
}
