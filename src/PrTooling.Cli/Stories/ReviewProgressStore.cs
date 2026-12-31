using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Cli.Comments;
using PrTooling.Core.Intervals;

namespace PrTooling.Cli.Stories;

/// <summary>
/// One reviewer's local progress on one PR: which diff units they have marked as reviewed, kept in
/// <c>reviews/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;/progress.json</c> under the solution root (gitignored, owner-only).
/// It holds unit ids and the PR identity, never code. The ids are bound to the diff by
/// <c>diffFingerprint</c>: progress saved for a different diff is not applied (it would mark the wrong
/// hunks) and is moved aside on the next save. A file whose content cannot be read is treated the same
/// way. Directories and the file are never followed through links. Writes are atomic (temp file, rename).
/// It also holds <c>reviewedRanges</c>: line ranges the reviewer marked in a file, independent of the unit marks
/// (docs/design/range-review.md); an invalid or over-cap <c>reviewedRanges</c> makes the whole file unreadable, as any other tampering.
/// Every read-modify-write goes through <see cref="Update"/>, which holds a lock, so parallel marks all land.
/// Unit-level on purpose: whole-file units (renames, binaries) have no lines, so the line-level
/// ReviewState cannot hold them; a line-level export is derived later (Exp 3).
/// </summary>
internal sealed class ReviewProgressStore(string reviewsRoot)
{
    internal const string FileName = "progress.json";
    private const long MaxBytes = 4L * 1024 * 1024;
    private const UnixFileMode OwnerDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>The applied progress; <see cref="Stale"/> is true when a saved file exists but was not applied.</summary>
    internal sealed record State(HashSet<string> Reviewed, ReviewedRanges Ranges, bool Stale);

    private readonly object _gate = new();

    internal const string BookmarksFileName = "bookmarks.json";

    /// <summary>The bookmarks of a PR; <see cref="Damaged"/> is true when a file exists but could not be read (nothing is applied).</summary>
    internal sealed record BookmarkState(List<Bookmark> Bookmarks, bool Damaged);

    /// <summary>Reads the bookmarks. Not bound to any diff: they survive story edits and re-fetches.</summary>
    public BookmarkState LoadBookmarks(string owner, string repo, string number)
    {
        lock (_gate)
        {
            return ReadBookmarks(owner, repo, number);
        }
    }

    /// <summary>
    /// Reads, lets <paramref name="mutate"/> change the list (true = save), and saves it atomically, all under the store lock. A damaged file is moved
    /// aside before the save. Null when <paramref name="isPresent"/> says the PR is gone (nothing written).
    /// </summary>
    public BookmarkState? UpdateBookmarks(string owner, string repo, string number, JsonNode prRef, Func<List<Bookmark>, bool> mutate, DateTimeOffset now, Func<bool> isPresent)
    {
        lock (_gate)
        {
            if (!isPresent())
            {
                return null;
            }

            BookmarkState state = ReadBookmarks(owner, repo, number);
            if (!mutate(state.Bookmarks))
            {
                return state;
            }

            string directory = EnsureDirectories(owner, repo, number);
            string file = Path.Combine(directory, BookmarksFileName);
            if (state.Damaged && File.Exists(file))
            {
                File.Move(file, Path.Combine(directory, "bookmarks.stale-" + now.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".json"), overwrite: true);
            }

            WriteAtomic(directory, BookmarksFileName, Bookmarks.ToDocument(state.Bookmarks, prRef));
            return new BookmarkState(state.Bookmarks, false);
        }
    }

    internal const string CommentsFileName = "comments.cache.json";
    private const long MaxCommentsBytes = 16L * 1024 * 1024;

    /// <summary>The cached GitHub comments of a PR; <see cref="Damaged"/> is true when a file exists but could not be read (nothing is applied).</summary>
    internal sealed record CommentsState(JsonObject? Document, bool Damaged);

    /// <summary>Reads the comments cache (docs/design/github-comments.md). Separate from progress, snapshots and stories on purpose.</summary>
    public CommentsState LoadComments(string owner, string repo, string number)
    {
        lock (_gate)
        {
            return ReadComments(owner, repo, number);
        }
    }

    /// <summary>Saves the comments cache atomically under the store lock (0600). A damaged file is moved aside first. False when <paramref name="isPresent"/> says the PR is gone.</summary>
    public bool SaveComments(string owner, string repo, string number, JsonObject document, DateTimeOffset now, Func<bool> isPresent)
    {
        lock (_gate)
        {
            if (!isPresent())
            {
                return false;
            }

            string json = document.ToJsonString();
            if (Encoding.UTF8.GetByteCount(json) > MaxCommentsBytes)
            {
                return false;
            }

            CommentsState state = ReadComments(owner, repo, number);
            string directory = EnsureDirectories(owner, repo, number);
            string file = Path.Combine(directory, CommentsFileName);
            if (state.Damaged && File.Exists(file))
            {
                File.Move(file, Path.Combine(directory, "comments.stale-" + now.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".json"), overwrite: true);
            }

            WriteAtomic(directory, CommentsFileName, json);
            return true;
        }
    }

    private CommentsState ReadComments(string owner, string repo, string number)
    {
        string file = Path.Combine(reviewsRoot, owner, repo, number, CommentsFileName);
        if (!File.Exists(file) && new FileInfo(file).LinkTarget is null)
        {
            return new CommentsState(null, false);
        }

        try
        {
            FileInfo info = new(file);
            if (info.LinkTarget is not null || info.Length > MaxCommentsBytes || !DirectoriesAreReal(owner, repo, number)
                || !CommentsDocument.TryRead(File.ReadAllBytes(file), out JsonObject document))
            {
                return new CommentsState(null, true);
            }

            return new CommentsState(document, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new CommentsState(null, true);
        }
    }

    private BookmarkState ReadBookmarks(string owner, string repo, string number)
    {
        string file = Path.Combine(reviewsRoot, owner, repo, number, BookmarksFileName);
        if (!File.Exists(file) && new FileInfo(file).LinkTarget is null)
        {
            return new BookmarkState([], false);
        }

        try
        {
            FileInfo info = new(file);
            if (info.LinkTarget is not null || info.Length > MaxBytes || !DirectoriesAreReal(owner, repo, number)
                || !Bookmarks.TryRead(File.ReadAllBytes(file), out List<Bookmark> list))
            {
                return new BookmarkState([], true);
            }

            return new BookmarkState(list, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new BookmarkState([], true);
        }
    }

    private static void WriteAtomic(string directory, string name, string json)
    {
        string file = Path.Combine(directory, name);
        string temp = Path.Combine(directory, name + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = OwnerFile;
            }

            using (var stream = new FileStream(temp, options))
            {
                stream.Write(Encoding.UTF8.GetBytes(json));
            }

            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    /// <summary>Runs <paramref name="action"/> under the store's lock, so no mark is being written meanwhile (removing a PR).</summary>
    public T Exclusive<T>(Func<T> action)
    {
        lock (_gate)
        {
            return action();
        }
    }

    /// <summary>Loads, lets <paramref name="mutate"/> change the state, and saves it, all under one lock. Returns the saved state.</summary>
    public State? Update(string owner, string repo, string number, JsonNode prRef, string fingerprint, Func<string, bool> isKnownUnit, Func<State, bool> mutate, DateTimeOffset now, Func<bool> isPresent)
    {
        lock (_gate)
        {
            if (!isPresent())
            {
                // The PR was removed while this request was in flight: nothing is written.
                return null;
            }

            State state = Load(owner, repo, number, fingerprint, isKnownUnit);
            if (mutate(state))
            {
                Save(owner, repo, number, prRef, fingerprint, state.Reviewed, state.Ranges, now);
            }

            return state;
        }
    }

    public State Load(string owner, string repo, string number, string fingerprint, Func<string, bool> isKnownUnit)
    {
        string file = FilePath(owner, repo, number);
        if (!File.Exists(file))
        {
            return new State([], new ReviewedRanges(), Stale: false);
        }

        try
        {
            FileInfo info = new(file);
            if (info.LinkTarget is not null || info.Length > MaxBytes || !DirectoriesAreReal(owner, repo, number))
            {
                return new State([], new ReviewedRanges(), Stale: true);
            }

            if (!TryRead(file, fingerprint, out JsonNode? node, out JsonArray? array, out ReviewedRanges? ranges))
            {
                return new State([], new ReviewedRanges(), Stale: true);
            }

            HashSet<string> reviewed = [];
            foreach (JsonNode? id in array)
            {
                if (id?.GetValue<string>() is string value && isKnownUnit(value))
                {
                    reviewed.Add(value);
                }
            }

            return new State(reviewed, ranges, Stale: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return new State([], new ReviewedRanges(), Stale: true);
        }
    }

    private void Save(string owner, string repo, string number, JsonNode prRef, string fingerprint, IEnumerable<string> reviewed, ReviewedRanges ranges, DateTimeOffset now)
    {
        string directory = EnsureDirectories(owner, repo, number);
        string file = Path.Combine(directory, FileName);

        if (File.Exists(file) && IsStale(file, fingerprint))
        {
            File.Move(file, Path.Combine(directory, "progress.stale-" + now.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".json"), overwrite: true);
        }

        var document = new JsonObject
        {
            ["schemaVersion"] = "1.1",
            ["kind"] = "prtool-review-progress",
            ["prRef"] = prRef.DeepClone(),
            ["diffFingerprint"] = fingerprint,
            ["reviewedUnits"] = new JsonArray([.. reviewed.Order(StringComparer.Ordinal).Select(id => (JsonNode)JsonValue.Create(id)!)]),
            ["reviewedRanges"] = ranges.ToJson(),
            ["updatedAt"] = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        };

        string temp = Path.Combine(directory, FileName + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = OwnerFile;
            }

            using (var stream = new FileStream(temp, options))
            {
                stream.Write(Encoding.UTF8.GetBytes(document.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
            }

            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static bool IsStale(string file, string fingerprint) => !TryRead(file, fingerprint, out _, out _, out _);

    /// <summary>
    /// The one validity check for a saved file (Load and IsStale both use it): parses with repeated member names refused, and needs
    /// the matching fingerprint, a <c>reviewedUnits</c> array of strings and a valid <c>reviewedRanges</c>. Any failure, including a
    /// read error, is false.
    /// </summary>
    private static bool TryRead(string file, string fingerprint, [NotNullWhen(true)] out JsonNode? node, [NotNullWhen(true)] out JsonArray? units, [NotNullWhen(true)] out ReviewedRanges? ranges)
    {
        node = null;
        units = null;
        ranges = null;
        try
        {
            node = JsonNode.Parse(File.ReadAllBytes(file), documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false });
            if (node is not JsonObject
                || node["diffFingerprint"] is not JsonValue fp || !fp.TryGetValue(out string? actual) || actual != fingerprint
                || node["reviewedUnits"] is not JsonArray array
                || array.Any(id => id is not JsonValue v || !v.TryGetValue(out string? _))
                || !ReviewedRanges.TryParse(node["reviewedRanges"], out ranges, out _))
            {
                return false;
            }

            units = array;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    private string FilePath(string owner, string repo, string number) => Path.Combine(reviewsRoot, owner, repo, number, FileName);

    private bool DirectoriesAreReal(string owner, string repo, string number)
    {
        foreach (string dir in Chain(owner, repo, number))
        {
            if (!Directory.Exists(dir) || new DirectoryInfo(dir).LinkTarget is not null)
            {
                return false;
            }
        }

        return true;
    }

    private string EnsureDirectories(string owner, string repo, string number)
    {
        string last = reviewsRoot;
        foreach (string dir in Chain(owner, repo, number))
        {
            if (File.Exists(dir) || Directory.Exists(dir))
            {
                if (!Directory.Exists(dir) || new DirectoryInfo(dir).LinkTarget is not null)
                {
                    throw new IOException("refused: a reviews directory is a link or a file.");
                }
            }
            else if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(dir);
            }
            else
            {
                Directory.CreateDirectory(dir, OwnerDirectory);
            }

            last = dir;
        }

        return last;
    }

    private IEnumerable<string> Chain(string owner, string repo, string number)
    {
        string current = reviewsRoot;
        yield return current;
        foreach (string segment in new[] { owner, repo, number })
        {
            current = Path.Combine(current, segment);
            yield return current;
        }
    }
}
