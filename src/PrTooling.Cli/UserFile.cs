using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PrTooling.Cli;

/// <summary>
/// The one reader for a file the user names on the command line (a story, an operations file, a spec). It never blocks:
/// on macOS and Linux the file is opened with O_RDONLY | O_NONBLOCK | O_CLOEXEC, so a FIFO opens at once (and is then refused
/// because it cannot seek) instead of waiting for a writer for ever. Only a regular file within <c>maxBytes</c> is read; a directory,
/// FIFO, socket, device or oversized file gives <c>null</c>. A symbolic link to a regular file is followed, as before.
/// </summary>
internal static class UserFile
{
    /// <summary>The bytes of a regular file of at most <paramref name="maxBytes"/>, or <c>null</c> if it is not one or cannot be read.</summary>
    public static byte[]? TryRead(string path, long maxBytes)
    {
        try
        {
            if (path.Contains('\0', StringComparison.Ordinal))
            {
                return null;
            }

            using FileStream? stream = Open(path);
            if (stream is null || !stream.CanSeek || stream.Length > maxBytes)
            {
                return null;
            }

            byte[] bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            return stream.ReadByte() >= 0 ? null : bytes;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static FileStream? Open(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        int? flags = Flags();
        if (flags is null)
        {
            return null;
        }

        int fd = NativeMethods.Open(System.Text.Encoding.UTF8.GetBytes(path + "\0"), flags.Value);
        if (fd < 0)
        {
            return null;
        }

        return new FileStream(new SafeFileHandle((IntPtr)fd, ownsHandle: true), FileAccess.Read, bufferSize: 1);
    }

    private static int? Flags()
    {
        if (OperatingSystem.IsMacOS())
        {
            return 0x4 | 0x1000000; // O_NONBLOCK, O_CLOEXEC
        }

        return OperatingSystem.IsLinux() ? 0x800 | 0x80000 : null; // O_NONBLOCK, O_CLOEXEC
    }

    private static class NativeMethods
    {
        // open(2) is variadic; the mode argument is read only with O_CREAT, which is never passed.
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Open(byte[] nulTerminatedUtf8Path, int flags);
    }
}
