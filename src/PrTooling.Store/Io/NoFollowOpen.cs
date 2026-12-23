using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PrTooling.Store.Io;

/// <summary>
/// Opens an existing file for reading with O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_CLOEXEC, as Cli's
/// SecureConfigFile does: a final-component link fails the open itself (ELOOP) instead of opening
/// its target, and a FIFO opens at once instead of blocking for ever. Returns null on any failure
/// or on an operating system without the flags (fail closed; M0 snapshot I/O is macOS and Linux).
/// </summary>
internal static class NoFollowOpen
{
    public static SafeFileHandle? ForRead(string path)
    {
        int? flags = FlagsForCurrentPlatform();
        if (flags is null || path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        int fd = NativeMethods.Open(System.Text.Encoding.UTF8.GetBytes(path + "\0"), flags.Value);
        return fd < 0 ? null : new SafeFileHandle((IntPtr)fd, ownsHandle: true);
    }

    private static int? FlagsForCurrentPlatform()
    {
        if (OperatingSystem.IsMacOS())
        {
            // <sys/fcntl.h>: O_RDONLY 0, O_NONBLOCK 0x4, O_NOFOLLOW 0x100, O_CLOEXEC 0x1000000.
            return 0x4 | 0x100 | 0x1000000;
        }

        if (OperatingSystem.IsLinux())
        {
            // asm-generic/fcntl.h: O_RDONLY 0, O_NONBLOCK 04000, O_CLOEXEC 02000000.
            // O_NOFOLLOW is 0400000 on x86/x64 and 0100000 on arm/arm64.
            int noFollow = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 or Architecture.X86 => 0x20000,
                Architecture.Arm64 or Architecture.Arm => 0x8000,
                _ => 0,
            };
            return noFollow == 0 ? null : 0x800 | noFollow | 0x80000;
        }

        return null;
    }

    private static class NativeMethods
    {
        // open(2) is variadic; the mode argument is read only with O_CREAT, which is never passed.
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Open(byte[] nulTerminatedUtf8Path, int flags);
    }
}
