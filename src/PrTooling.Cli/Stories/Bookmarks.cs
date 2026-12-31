using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PrTooling.Core.Intervals;

namespace PrTooling.Cli.Stories;

/// <summary>One bookmark: a line or a range of lines in a file, with a label. Personal state; never code.</summary>
internal sealed record Bookmark(string Id, RangeKey Key, int From, int To, string Label, string? Note, string? Story, string CreatedAt)
{
    public JsonObject ToJson() => new()
    {
        ["id"] = Id,
        ["path"] = Key.Path,
        ["side"] = Key.Side,
        ["repo"] = Key.Repo,
        ["sha"] = Key.Sha,
        ["from"] = From,
        ["to"] = To,
        ["label"] = Label,
        ["note"] = Note,
        ["story"] = Story,
        ["createdAt"] = CreatedAt,
    };
}

/// <summary>
/// The bookmarks of one PR, kept in <c>reviews/o/r/n/bookmarks.json</c> (kind <c>prtool-bookmarks</c>, schemaVersion 1.0). The strict reader and the
/// field rules for the API and the file are the same. A key follows range review (<see cref="ReviewedRanges.IsValidKey"/>). Pure.
/// </summary>
internal static partial class Bookmarks
{
    public const int MaxPerPr = 200;
    public const int MaxLabel = 200;
    public const int MaxNote = 2000;
    public const string Kind = "prtool-bookmarks";

    public static string NewId() => "b_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6));

    public static bool IsValidId(string? id) => id is not null && IdPattern().IsMatch(id);

    public static bool IsValidLabel(string? label) => label is { Length: > 0 and <= MaxLabel } && !HasBadChars(label, allowLayout: false);

    public static bool IsValidNote(string? note) => note is null || (note.Length <= MaxNote && !HasBadChars(note, allowLayout: true));

    public static bool IsValidStory(string? story) => story is null || StoryPattern().IsMatch(story);

    public static bool IsValidDate(string? value) => value is not null && DatePattern().IsMatch(value);

    /// <summary>The document for <paramref name="bookmarks"/>.</summary>
    public static string ToDocument(IReadOnlyList<Bookmark> bookmarks, JsonNode? prRef = null) => new JsonObject
    {
        ["schemaVersion"] = "1.0",
        ["kind"] = Kind,
        ["prRef"] = prRef?.DeepClone(),
        ["bookmarks"] = new JsonArray([.. bookmarks.Select(b => (JsonNode)b.ToJson())]),
    }.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

    /// <summary>The strict reader: exact members, duplicate names refused, every field validated, ids unique, at most <see cref="MaxPerPr"/>. False on anything else.</summary>
    public static bool TryRead(byte[] bytes, out List<Bookmark> result)
    {
        result = [];
        try
        {
            JsonNode? node = JsonNode.Parse(bytes, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false });
            if (node is not JsonObject root
                || root.Any(m => m.Key is not ("schemaVersion" or "kind" or "prRef" or "bookmarks"))
                || root["kind"]?.GetValue<string>() != Kind
                || root["schemaVersion"]?.GetValue<string>() != "1.0"
                || root["bookmarks"] is not JsonArray array
                || array.Count > MaxPerPr)
            {
                return false;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var list = new List<Bookmark>();
            foreach (JsonNode? item in array)
            {
                if (item is not JsonObject o
                    || o.Any(m => m.Key is not ("id" or "path" or "side" or "repo" or "sha" or "from" or "to" or "label" or "note" or "story" or "createdAt"))
                    || !TryFields(o, out Bookmark? b, requireId: true)
                    || !seen.Add(b.Id))
                {
                    return false;
                }

                list.Add(b);
            }

            result = list;
            return true;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    /// <summary>Reads and validates the fields of a bookmark object (the members are already known). <c>requireId</c>: a stored bookmark has an id and a date.</summary>
    public static bool TryFields(JsonObject o, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Bookmark? bookmark, bool requireId)
    {
        bookmark = null;
        string? path = Str(o["path"]);
        string? side = Str(o["side"]);
        if (path is null || side is null || !OptionalString(o, "repo", out string? repo) || !OptionalString(o, "sha", out string? sha)
            || !OptionalString(o, "note", out string? note) || !OptionalString(o, "story", out string? story)
            || !Int(o["from"], out int from) || !Int(o["to"], out int to)
            || from < 1 || to < from || to > LineRanges.MaxLine)
        {
            return false;
        }

        var key = new RangeKey(path, side, repo, sha);
        string? label = Str(o["label"]);
        string? id = Str(o["id"]);
        string? created = Str(o["createdAt"]);
        if (!ReviewedRanges.IsValidKey(key) || !IsValidLabel(label) || !IsValidNote(note) || !IsValidStory(story)
            || (requireId && (!IsValidId(id) || !IsValidDate(created))))
        {
            return false;
        }

        bookmark = new Bookmark(id ?? string.Empty, key, from, to, label!, note, story, created ?? string.Empty);
        return true;
    }

    public static string Now(DateTimeOffset now) => now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    private static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool OptionalString(JsonObject o, string name, out string? value)
    {
        value = null;
        return o[name] is null || (value = Str(o[name])) is not null;
    }

    private static bool Int(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value);
    }

    private static bool HasBadChars(string text, bool allowLayout)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }

            bool layout = allowLayout && c is '\n' or '\t';
            bool control = char.IsControl(c) && !layout;
            bool bidi = c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u061C' or '\u2028' or '\u2029';
            if (control || bidi || char.IsSurrogate(c))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"\Ab_[0-9a-f]{12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json\z", RegexOptions.CultureInvariant)]
    private static partial Regex StoryPattern();

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();
}
