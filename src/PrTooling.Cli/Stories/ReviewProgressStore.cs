using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PrTooling.Cli.Stories;

/// <summary>
/// One reviewer's local progress on one PR: which diff units they have marked as reviewed, kept in
/// <c>reviews/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;/progress.json</c> under the solution root (gitignored, owner-only).
/// It holds unit ids and the PR identity, never code. The ids are bound to the diff by
/// <c>diffFingerprint</c>: progress saved for a different diff is not applied (it would mark the wrong
/// hunks) and is moved aside on the next save. A file whose content cannot be read is treated the same
/// way. Directories and the file are never followed through links. Writes are atomic (temp file, rename).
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
    internal sealed record State(HashSet<string> Reviewed, bool Stale);

    public State Load(string owner, string repo, string number, string fingerprint, Func<string, bool> isKnownUnit)
    {
        string file = FilePath(owner, repo, number);
        if (!File.Exists(file))
        {
            return new State([], Stale: false);
        }

        try
        {
            FileInfo info = new(file);
            if (info.LinkTarget is not null || info.Length > MaxBytes || !DirectoriesAreReal(owner, repo, number))
            {
                return new State([], Stale: true);
            }

            JsonNode? node = JsonNode.Parse(File.ReadAllBytes(file));
            if (node?["diffFingerprint"]?.GetValue<string>() != fingerprint || node["reviewedUnits"] is not JsonArray array)
            {
                return new State([], Stale: true);
            }

            HashSet<string> reviewed = [];
            foreach (JsonNode? id in array)
            {
                if (id?.GetValue<string>() is string value && isKnownUnit(value))
                {
                    reviewed.Add(value);
                }
            }

            return new State(reviewed, Stale: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return new State([], Stale: true);
        }
    }

    public void Save(string owner, string repo, string number, JsonNode prRef, string fingerprint, IEnumerable<string> reviewed, DateTimeOffset now)
    {
        string directory = EnsureDirectories(owner, repo, number);
        string file = Path.Combine(directory, FileName);

        if (File.Exists(file) && IsStale(file, fingerprint))
        {
            File.Move(file, Path.Combine(directory, "progress.stale-" + now.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".json"), overwrite: true);
        }

        var document = new JsonObject
        {
            ["schemaVersion"] = "1.0",
            ["kind"] = "prtool-review-progress",
            ["prRef"] = prRef.DeepClone(),
            ["diffFingerprint"] = fingerprint,
            ["reviewedUnits"] = new JsonArray([.. reviewed.Order(StringComparer.Ordinal).Select(id => (JsonNode)JsonValue.Create(id)!)]),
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

    private static bool IsStale(string file, string fingerprint)
    {
        try
        {
            JsonNode? node = JsonNode.Parse(File.ReadAllBytes(file));
            return node?["diffFingerprint"]?.GetValue<string>() != fingerprint;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException)
        {
            return true;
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
