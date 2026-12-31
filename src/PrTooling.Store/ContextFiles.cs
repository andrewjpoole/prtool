using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PrTooling.Core.Model;
using PrTooling.Store.Io;
using PrTooling.Store.Json;

namespace PrTooling.Store;

/// <summary>One cached context file, as <c>context/index.json</c> lists it. <see cref="Owner"/> and <see cref="Repo"/> are lower case.</summary>
public sealed record ContextFileEntry(string Owner, string Repo, string Sha, string Path, long Size, string Sha256, DateTimeOffset FetchedAt);

/// <summary>
/// Read access to the context partition of one snapshot. The shape of <see cref="TryRead"/> matches the
/// validator's context-file lookup <c>(owner, repo, sha, path) -&gt; bytes?</c>. A read never reaches the
/// other two partitions, and no member returns a filesystem path.
/// </summary>
public interface IContextFileReader
{
    /// <summary>
    /// The cached bytes of the file, or <c>null</c> when it is not cached (or the arguments cannot name a cached
    /// file). Owner and repository are matched case-insensitively, as on GitHub; the path is exact.
    /// </summary>
    /// <exception cref="SnapshotException">The index or the stored file is tampered with, linked or does not match its recorded size or SHA-256.</exception>
    byte[]? TryRead(string owner, string repo, string sha, string path);

    /// <summary>Every entry of the index, in index order. Reads no file content.</summary>
    /// <exception cref="SnapshotException">The index is refused.</exception>
    IReadOnlyList<ContextFileEntry> List();
}

/// <summary>What <see cref="ContextFiles.Add"/> did with a file.</summary>
public enum ContextAddOutcome
{
    Added,
    AlreadyCached,
    Refused,
}

/// <summary>The result of <see cref="ContextFiles.Add"/>. <see cref="Reason"/> is set only for <see cref="ContextAddOutcome.Refused"/>.</summary>
public sealed record ContextAddResult(ContextAddOutcome Outcome, string? Reason);

/// <summary>
/// The context partition of one snapshot: files fetched on demand from GitHub that the PR did not change,
/// at <c>context/&lt;owner&gt;/&lt;repo&gt;/&lt;sha&gt;/&lt;path&gt;</c> with <c>context/index.json</c>. It is separate from
/// the two snapshot partitions the manifest lists and is not listed in <c>manifest.json</c>. This is the only code
/// that touches <c>context/</c> (an architecture test pins it), and it reaches nothing else but
/// <c>manifest.json</c>, which it only checks for existence.
/// <list type="bullet">
/// <item>Every access goes through <see cref="SafeDirectory"/>: relative path rule, no links on the path, real
/// path of the opened handle checked, files 0600, directories 0700, no overwrite.</item>
/// <item>Every read is checked against the index entry's size and SHA-256; a mismatch, a missing file or a
/// malformed index throws <see cref="SnapshotException"/>.</item>
/// <item>The index is replaced atomically (a 0600 temporary file, then a rename).</item>
/// <item>Caps per snapshot: <see cref="MaxFiles"/> files, <see cref="MaxTotalBytes"/> bytes, <see cref="MaxFileBytes"/> per file.
/// Only text is stored (no NUL, valid UTF-8). The bytes are stored exactly as given.</item>
/// <item>Owner and repository are stored in lower case (GitHub ignores case there); the path keeps its case.</item>
/// </list>
/// </summary>
public sealed class ContextFiles : IContextFileReader
{
    public const int MaxFileBytes = 1024 * 1024;
    public const int MaxFiles = 200;
    public const long MaxTotalBytes = 20L * 1024 * 1024;
    public const int IndexVersion = 1;

    private const string IndexPath = SnapshotLayout.Context + "/index.json";
    private const long MaxIndexBytes = 4L * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly SafeDirectory _directory;

    private readonly TimeSpan _lockTimeout = DefaultLockTimeout;

    private ContextFiles(SafeDirectory directory) => _directory = directory;

    private ContextFiles(SafeDirectory directory, TimeSpan lockTimeout)
    {
        _directory = directory;
        _lockTimeout = lockTimeout;
    }

    /// <summary>For tests: the same as <see cref="Open(string)"/> with a shorter lock wait.</summary>
    internal static ContextFiles Open(string snapshotDirectory, TimeSpan lockTimeout) => new(SafeDirectory.Open(snapshotDirectory), lockTimeout);

    /// <summary>Opens the context partition of the snapshot in <paramref name="snapshotDirectory"/> (fixtures/raw/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;). Reads and creates nothing yet.</summary>
    /// <exception cref="SnapshotException">The directory is refused.</exception>
    public static ContextFiles Open(string snapshotDirectory) => new(SafeDirectory.Open(snapshotDirectory));

    /// <summary>True for text that may be stored: no NUL byte and valid UTF-8.</summary>
    public static bool IsText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Contains((byte)0))
        {
            return false;
        }

        try
        {
            _ = StrictUtf8.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    public byte[]? TryRead(string owner, string repo, string sha, string path)
    {
        if (!TryKey(owner, repo, sha, path, out string? key, out _))
        {
            return null;
        }

        return LoadIndex().TryGetValue(key, out ContextFileEntry? entry) ? ReadVerified(entry) : null;
    }

    public IReadOnlyList<ContextFileEntry> List() => [.. LoadIndex().Values];

    /// <summary>
    /// Stores one fetched file. Already cached (and verified) is not an error and writes nothing. A file the caps or
    /// the text rule refuse comes back as <see cref="ContextAddOutcome.Refused"/> with a reason; a tampered index or
    /// file, a link on the path, or a path that is already taken (including a case-only alias on a case-insensitive
    /// disk) throws.
    /// </summary>
    /// <exception cref="ArgumentException">Owner, repository or commit is not well formed.</exception>
    /// <exception cref="SnapshotException">See above.</exception>
    public ContextAddResult Add(string owner, string repo, string sha, string path, ReadOnlySpan<byte> content, DateTimeOffset fetchedAt)
    {
        if (!TryKey(owner, repo, sha, path, out string? key, out string? pathReason))
        {
            return pathReason is null
                ? throw new ArgumentException("The owner, repository or commit is not well formed.", nameof(owner))
                : Refuse(pathReason);
        }

        if (content.Length > MaxFileBytes)
        {
            return Refuse($"the file is larger than {MaxFileBytes} bytes");
        }

        if (!IsText(content))
        {
            return Refuse("the file is not text (it has a NUL byte or is not valid UTF-8)");
        }

        if (!_directory.FileExists(SnapshotLayout.Manifest))
        {
            throw new SnapshotException("refused: the directory is not a snapshot (no manifest.json), so no context file is stored there.");
        }

        // The whole read-modify-write runs under an exclusive OS lock, so two threads or two prtool processes
        // cannot lose each other's index entries or leave an unlisted file.
        using FileStream writeLock = AcquireLock();
        SortedDictionary<string, ContextFileEntry> index = LoadIndex();
        if (index.TryGetValue(key, out ContextFileEntry? existing))
        {
            _ = ReadVerified(existing);
            return new ContextAddResult(ContextAddOutcome.AlreadyCached, null);
        }

        if (index.Count >= MaxFiles)
        {
            return Refuse($"the snapshot already holds the maximum of {MaxFiles} context files");
        }

        long total = index.Values.Sum(e => e.Size);
        if (total + content.Length > MaxTotalBytes)
        {
            return Refuse($"the context files of this snapshot would exceed {MaxTotalBytes} bytes");
        }

        string lowerOwner = owner.ToLowerInvariant();
        string lowerRepo = repo.ToLowerInvariant();
        var entry = new ContextFileEntry(
            lowerOwner,
            lowerRepo,
            sha,
            path,
            content.Length,
            Convert.ToHexStringLower(SHA256.HashData(content)),
            fetchedAt);

        string relative = FileRelative(entry);
        _directory.CreateFile(relative, content);
        try
        {
            index[key] = entry;
            WriteIndex(index);
        }
        catch
        {
            // Our own just-created file (CreateNew succeeded, so it is not an alias of anything): remove it so
            // an unlisted file is not left behind.
            TryDelete(relative);
            throw;
        }

        return new ContextAddResult(ContextAddOutcome.Added, null);
    }

    /// <summary>
    /// Runs <paramref name="action"/> while holding the same exclusive write lock <see cref="Add"/> takes, so no context
    /// write is in flight, then (when <paramref name="removeLockFile"/>) deletes the lock file beside the snapshot. Used by
    /// the viewer to remove a whole PR; the snapshot directory itself is the caller's to delete inside the action.
    /// </summary>
    public void RunExclusive(Action action, bool removeLockFile)
    {
        ArgumentNullException.ThrowIfNull(action);
        string path = Path.GetDirectoryName(_directory.Root)! + "/." + Path.GetFileName(_directory.Root) + ".context.lock";
        using (AcquireLock())
        {
            action();
        }

        if (removeLockFile && new FileInfo(path).LinkTarget is null)
        {
            File.Delete(path);
        }
    }

    private static readonly TimeSpan DefaultLockTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Takes the exclusive write lock: an OS lock (FileShare.None, flock on Unix) on <c>.&lt;n&gt;.context.lock</c>
    /// beside the snapshot directory (0600, never a link, never read or served). The
    /// lock is held by the open handle only: the file may stay on disk, and a crash releases the lock, so a stale
    /// file never blocks. Waits up to 15 seconds by default, then fails with a clear error.
    /// </summary>
    private FileStream AcquireLock()
    {
        // Beside the snapshot directory, like the writer's staging directories, so the snapshot's own tree (and
        // fetch --force replacing it) is untouched and the lock outlives a replaced snapshot.
        string root = _directory.Root;
        string path = Path.GetDirectoryName(root)! + "/." + Path.GetFileName(root) + ".context.lock";
        const string LockName = ".<n>.context.lock";
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new SnapshotException($"refused: '{LockName}' is a symbolic link.");
        }

        var options = new FileStreamOptions
        {
            Mode = System.IO.FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = SafeDirectory.FileMode;
        }

        long deadline = Environment.TickCount64 + (long)_lockTimeout.TotalMilliseconds;
        while (true)
        {
            try
            {
                var stream = new FileStream(path, options);
                string? real = CanonicalPath.OfHandle(stream.SafeFileHandle);
                if (!string.Equals(real, path, StringComparison.Ordinal))
                {
                    stream.Dispose();
                    throw new SnapshotException($"refused: the real path of '{LockName}' is not the expected location in the snapshot directory.");
                }

                return stream;
            }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(25);
            }
            catch (IOException ex)
            {
                throw new SnapshotException("another prtool process is writing this snapshot's context files and did not finish in time; try again.", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new SnapshotException($"the lock file '{LockName}' cannot be opened.", ex);
            }
        }
    }

    private static ContextAddResult Refuse(string reason) => new(ContextAddOutcome.Refused, reason);

    private static string FileRelative(ContextFileEntry e) => $"{SnapshotLayout.Context}/{e.Owner}/{e.Repo}/{e.Sha}/{e.Path}";

    /// <summary>
    /// Builds the lookup key. False with a null reason: owner, repository or commit malformed. False with a
    /// reason: the path is refused.
    /// </summary>
    private static bool TryKey(string? owner, string? repo, string? sha, string? path, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? key, out string? pathReason)
    {
        key = null;
        pathReason = null;
        if (owner is null || repo is null || sha is null || path is null
            || !ValueRules.Owner().IsMatch(owner) || !ValueRules.Repo().IsMatch(repo) || repo is "." or ".." || !ValueRules.Sha().IsMatch(sha))
        {
            return false;
        }

        pathReason = ContextPath.Check(path);
        if (pathReason is not null)
        {
            return false;
        }

        key = $"{owner.ToLowerInvariant()}/{repo.ToLowerInvariant()}/{sha}/{path}";
        return true;
    }

    private byte[] ReadVerified(ContextFileEntry entry)
    {
        byte[] bytes = _directory.ReadFile(FileRelative(entry), MaxFileBytes);
        if (bytes.Length != entry.Size)
        {
            throw new SnapshotException($"refused: the context file '{FileRelative(entry)}' does not match the size in context/index.json.");
        }

        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), entry.Sha256, StringComparison.Ordinal))
        {
            throw new SnapshotException($"refused: the context file '{FileRelative(entry)}' does not match its SHA-256 in context/index.json.");
        }

        return bytes;
    }

    private SortedDictionary<string, ContextFileEntry> LoadIndex()
    {
        var entries = new SortedDictionary<string, ContextFileEntry>(StringComparer.Ordinal);
        if (!_directory.FileExists(IndexPath))
        {
            return entries;
        }

        byte[] bytes = _directory.ReadFile(IndexPath, MaxIndexBytes);
        using JsonDocument document = StoreJson.Parse(bytes, IndexPath);
        JsonElement root = document.RootElement;
        RequireIndex(root.ValueKind == JsonValueKind.Object && root.EnumerateObject().Count() == 2, "$");
        RequireIndex(
            root.TryGetProperty("version", out JsonElement version) && version.ValueKind == JsonValueKind.Number
                && version.TryGetInt32(out int versionNumber) && versionNumber == IndexVersion,
            "$.version");
        RequireIndex(root.TryGetProperty("entries", out JsonElement list) && list.ValueKind == JsonValueKind.Array, "$.entries");

        foreach (JsonElement item in list.EnumerateArray())
        {
            RequireIndex(item.ValueKind == JsonValueKind.Object && item.EnumerateObject().Count() == 7, "$.entries[]");
            string? owner = Text(item, "owner");
            string? repo = Text(item, "repo");
            string? sha = Text(item, "sha");
            string? path = Text(item, "path");
            string? sha256 = Text(item, "sha256");
            DateTimeOffset? fetchedAt = StoreJson.ParseTimestamp(Text(item, "fetchedAt"));
            long size = -1;
            RequireIndex(
                item.TryGetProperty("size", out JsonElement sizeElement) && sizeElement.ValueKind == JsonValueKind.Number
                    && sizeElement.TryGetInt64(out size) && size is >= 0 and <= MaxFileBytes,
                "$.entries[].size");
            RequireIndex(
                owner is not null && ValueRules.Owner().IsMatch(owner) && !owner.Any(char.IsAsciiLetterUpper)
                    && repo is not null && ValueRules.Repo().IsMatch(repo) && repo is not "." and not ".." && !repo.Any(char.IsAsciiLetterUpper)
                    && sha is not null && ValueRules.Sha().IsMatch(sha)
                    && path is not null && ContextPath.IsValid(path)
                    && sha256 is not null && ValueRules.Sha256().IsMatch(sha256)
                    && fetchedAt is not null,
                "$.entries[]");
            var entry = new ContextFileEntry(owner!, repo!, sha!, path!, size, sha256!, fetchedAt!.Value);
            RequireIndex(entries.TryAdd($"{owner}/{repo}/{sha}/{path}", entry), "$.entries[] (listed twice)");
        }

        return entries;
    }

    private void WriteIndex(SortedDictionary<string, ContextFileEntry> index)
    {
        byte[] bytes = StoreJson.Write(w =>
        {
            w.WriteStartObject();
            w.WriteNumber("version", IndexVersion);
            w.WriteStartArray("entries");
            foreach (ContextFileEntry e in index.Values)
            {
                w.WriteStartObject();
                w.WriteString("owner", e.Owner);
                w.WriteString("repo", e.Repo);
                w.WriteString("sha", e.Sha);
                w.WriteString("path", e.Path);
                w.WriteNumber("size", e.Size);
                w.WriteString("sha256", e.Sha256);
                w.WriteString("fetchedAt", StoreJson.FormatTimestamp(e.FetchedAt));
                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
        });

        // Link check on the final name first (a link there is refused, not replaced), then a 0600 temporary
        // file beside it, then a rename: a reader sees the old index or the new one, never a partial one.
        _ = _directory.FileExists(IndexPath);
        string temporary = $"{SnapshotLayout.Context}/.index.json.tmp-{Guid.NewGuid():N}";
        _directory.CreateFile(temporary, bytes);
        try
        {
            File.Move(_directory.FullPath(temporary), _directory.FullPath(IndexPath), overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    private void TryDelete(string relative)
    {
        try
        {
            File.Delete(_directory.FullPath(relative));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the next fetch reports the file that is in the way.
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void RequireIndex(bool condition, string at)
    {
        if (!condition)
        {
            throw new SnapshotException($"refused: {IndexPath} {at} is missing or does not match its rule.");
        }
    }
}
