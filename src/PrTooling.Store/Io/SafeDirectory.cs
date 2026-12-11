using Microsoft.Win32.SafeHandles;
using PrTooling.Core.Model;
using PrTooling.Store.Json;

namespace PrTooling.Store.Io;

/// <summary>
/// A directory addressed by its canonical path, with reads and writes of '/'-separated relative
/// paths that cannot leave it (M0-plan WI-06 "Also" path safety, acceptance (b), (c); RA-4).
/// <list type="number">
/// <item>A relative path must satisfy the schema path rule (<see cref="RepoPath.IsValid"/>, plus no trailing '/'): no
/// leading '/', no '.', '..' or empty segment, no '\', no NUL or other control character.</item>
/// <item>No component below the root may be a symbolic link (checked before each step, for a
/// readable error).</item>
/// <item>The authoritative check: after a file is opened or created, its real path is read from
/// the handle and must equal the canonical root joined with the relative path, ordinal. A link
/// anywhere, a case-folded or Unicode-folded alias, or a rename race all fail this check.</item>
/// <item>Writes create directories with mode 0700 and files with mode 0600 at creation (no window
/// with wider permissions) and never overwrite: a file that exists is an error (T-PII-4).</item>
/// </list>
/// </summary>
internal sealed class SafeDirectory
{
    public const UnixFileMode DirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    public const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private SafeDirectory(string root) => Root = root;

    /// <summary>The canonical path of the directory.</summary>
    public string Root { get; }

    /// <summary>Opens an existing directory by its canonical path.</summary>
    public static SafeDirectory Open(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
        {
            throw new SnapshotException("refused: a snapshot directory must be an absolute path.");
        }

        string canonical = CanonicalPath.OfDirectory(path)
            ?? throw new SnapshotException($"refused: '{path}' is not a directory whose real path can be read.");
        return new SafeDirectory(canonical);
    }

    /// <summary>
    /// Checks that a directory prtool created (or will reuse) is owner-only and not a link. Used for
    /// existing directories on the way down to a snapshot (fixtures/raw/&lt;owner&gt;/&lt;repo&gt;).
    /// </summary>
    public static void RequireOwnerOnlyDirectory(string path)
    {
        var info = new DirectoryInfo(path);
        if (info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw new SnapshotException($"refused: '{path}' is a symbolic link; snapshot directories must be real directories.");
        }

        if (!info.Exists)
        {
            throw new SnapshotException($"refused: '{path}' is not a directory.");
        }

        if (!OperatingSystem.IsWindows() && (info.UnixFileMode & ~DirectoryMode) != 0)
        {
            throw new SnapshotException($"refused: '{path}' is accessible by group or other users; run chmod 700 on it.");
        }
    }

    /// <summary>Creates a directory with mode 0700, or checks an existing one with <see cref="RequireOwnerOnlyDirectory"/>.</summary>
    public static void CreateOrRequireOwnerOnly(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists && info.LinkTarget is null && !File.Exists(path))
        {
            CreateDirectory(path);
            return;
        }

        RequireOwnerOnlyDirectory(path);
    }

    /// <summary>The validated relative path joined to the canonical root.</summary>
    public string FullPath(string relative)
    {
        if (!ValueRules.IsPath(relative))
        {
            throw new SnapshotException("refused: a snapshot path must be relative and '/'-separated, with no '.', '..' or empty segment, no '\\' and no control character.");
        }

        return Root + "/" + relative;
    }

    /// <summary>True if a regular file exists at the relative path (links are refused, not followed).</summary>
    public bool FileExists(string relative)
    {
        string full = FullPath(relative);
        RefuseLinks(relative);
        return File.Exists(full);
    }

    /// <summary>Reads a whole regular file. Throws if it is missing, a link or larger than <paramref name="maxBytes"/>.</summary>
    public byte[] ReadFile(string relative, long maxBytes)
    {
        string full = FullPath(relative);
        RefuseLinks(relative);

        // O_NOFOLLOW | O_NONBLOCK: a link swapped in after the pre-check fails the open, and a FIFO
        // planted in a snapshot opens without blocking and is then refused as not a regular file.
        SafeFileHandle handle = NoFollowOpen.ForRead(full)
            ?? throw new SnapshotException($"the snapshot file '{relative}' cannot be opened (missing, a symbolic link, or not readable).");

        using (handle)
        {
            RequireCanonical(handle, full, relative);
            long length;
            try
            {
                length = RandomAccess.GetLength(handle);
            }
            catch (NotSupportedException ex)
            {
                throw new SnapshotException($"refused: the snapshot file '{relative}' is not a regular file.", ex);
            }

            if (length > maxBytes)
            {
                throw new SnapshotException($"refused: the snapshot file '{relative}' is larger than {maxBytes} bytes.");
            }

            byte[] buffer = new byte[length];
            int total = 0;
            while (total < buffer.Length)
            {
                int read = RandomAccess.Read(handle, buffer.AsSpan(total), total);
                if (read == 0)
                {
                    throw new SnapshotException($"the snapshot file '{relative}' changed while it was read.");
                }

                total += read;
            }

            return buffer;
        }
    }

    /// <summary>
    /// Creates a new file (mode 0600 at creation) and any missing parent directories (mode 0700),
    /// then checks the canonical path of the created file. Never overwrites.
    /// </summary>
    public void CreateFile(string relative, ReadOnlySpan<byte> content)
    {
        string full = FullPath(relative);
        string[] segments = relative.Split('/');
        string current = Root;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            current += "/" + segments[i];
            CreateOrRequireRealDirectory(current, relative);
        }

        var options = new FileStreamOptions
        {
            Mode = System.IO.FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = FileMode;
        }

        FileStream stream;
        try
        {
            stream = new FileStream(full, options);
        }
        catch (IOException ex)
        {
            // CreateNew is O_CREAT|O_EXCL: an existing file, link or case/Unicode alias fails here.
            throw new SnapshotException($"refused: the snapshot file '{relative}' already exists (or an alias of it does).", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new SnapshotException($"the snapshot file '{relative}' cannot be created.", ex);
        }

        using (stream)
        {
            RequireCanonical(stream.SafeFileHandle, full, relative);
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
    }

    internal static void CreateDirectory(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        Directory.CreateDirectory(path, DirectoryMode);
    }

    private static void CreateOrRequireRealDirectory(string path, string relative)
    {
        var info = new DirectoryInfo(path);
        if (info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw new SnapshotException($"refused: a component of '{relative}' is a symbolic link.");
        }

        if (info.Exists)
        {
            return;
        }

        if (File.Exists(path))
        {
            throw new SnapshotException($"refused: a component of '{relative}' is a file, not a directory.");
        }

        CreateDirectory(path);
    }

    private void RefuseLinks(string relative)
    {
        string current = Root;
        foreach (string segment in relative.Split('/'))
        {
            current += "/" + segment;
            var info = new FileInfo(current);
            if (info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            {
                throw new SnapshotException($"refused: a component of '{relative}' is a symbolic link.");
            }
        }
    }

    private static void RequireCanonical(SafeFileHandle handle, string expected, string relative)
    {
        string? real = CanonicalPath.OfHandle(handle);
        if (real is null || !string.Equals(real, expected, StringComparison.Ordinal))
        {
            throw new SnapshotException($"refused: the real path of '{relative}' is not the expected location under the snapshot directory.");
        }

        if (File.GetAttributes(handle).HasFlag(FileAttributes.Directory))
        {
            throw new SnapshotException($"refused: '{relative}' is a directory, not a file.");
        }
    }
}
