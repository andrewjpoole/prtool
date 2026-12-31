using System.Text.Json.Nodes;
using PrTooling.Cli.Authoring;
using PrTooling.Core.Intervals;

namespace PrTooling.Cli.Stories;

/// <summary>
/// The JSON the viewer app reads: one story over its snapshot's author-visible diff, plus the reviewer's
/// local progress. Every string that came from the PR, the diff or the story passes through
/// <see cref="ShowCommand.Clean"/> (control and bidirectional-override characters replaced), so the app
/// never receives text that could reorder what a reviewer sees. Only the author-visible partition is used.
/// Pure: it reads nothing and writes nothing.
/// </summary>
internal static class StoryApi
{
    public static string StoryJson(StoryRenderCommand.Prepared p, IEnumerable<string> reviewed, ReviewedRanges ranges, IEnumerable<Bookmark> bookmarks, bool stale)
    {
        JsonNode prRef = p.Story["prRef"]!;
        var units = new JsonArray();
        foreach (HunkInfo u in p.Units)
        {
            units.Add(new JsonObject
            {
                ["id"] = u.Id,
                ["unit"] = u.Unit,
                ["fileId"] = u.FileId,
                ["path"] = ShowCommand.Clean(u.Path),
                ["oldPath"] = u.OldPath is null ? null : ShowCommand.Clean(u.OldPath),
                ["newPath"] = u.NewPath is null ? null : ShowCommand.Clean(u.NewPath),
                ["kind"] = u.Kind,
                ["old"] = Range(u.Old),
                ["new"] = Range(u.New),
                ["added"] = u.Added,
                ["removed"] = u.Removed,
                ["text"] = ShowCommand.Clean(HunkCatalog.Text(u, p.Lines)),
            });
        }

        var commits = new JsonArray();
        foreach (ShowCommand.CommitView c in p.Commits)
        {
            commits.Add(new JsonObject { ["sha"] = ShowCommand.Clean(c.Sha), ["message"] = ShowCommand.Clean(c.Message), ["date"] = ShowCommand.Clean(c.AuthorDate) });
        }

        var root = new JsonObject
        {
            ["pr"] = new JsonObject
            {
                ["owner"] = prRef["owner"]!.GetValue<string>(),
                ["repo"] = prRef["repo"]!.GetValue<string>(),
                ["number"] = prRef["number"]!.GetValue<int>(),
                ["title"] = ShowCommand.Clean(p.Title),
                ["body"] = p.Body is null ? null : ShowCommand.Clean(p.Body),
                ["commits"] = commits,
            },
            ["producer"] = Cleaned(p.Story["producer"]),
            ["fingerprint"] = p.Fingerprint,
            ["units"] = units,
            ["groups"] = Cleaned(p.Story["groups"]),
            ["changes"] = Cleaned(p.Story["changes"]),
            ["tours"] = Cleaned(p.Story["tours"]),
            ["reviewed"] = new JsonArray([.. reviewed.Order(StringComparer.Ordinal).Select(id => (JsonNode)JsonValue.Create(id)!)]),
            ["reviewedRanges"] = RangesJson(ranges),
            ["bookmarks"] = BookmarksJson(bookmarks),
            ["stale"] = stale,
        };
        return root.ToJsonString();
    }

    public static string ReviewedJson(IEnumerable<string> reviewed, int total) =>
        new JsonObject
        {
            ["reviewed"] = new JsonArray([.. reviewed.Order(StringComparer.Ordinal).Select(id => (JsonNode)JsonValue.Create(id)!)]),
            ["total"] = total,
        }.ToJsonString();

    /// <summary>The <c>reviewedRanges</c> member: <c>[{path, side, repo, sha, ranges: [[from, to], ...]}, ...]</c>, paths cleaned like every other string.</summary>
    public static JsonArray RangesJson(ReviewedRanges ranges)
    {
        var array = new JsonArray();
        foreach (KeyValuePair<RangeKey, IReadOnlyList<LineSpan>> entry in ranges.Entries)
        {
            array.Add(new JsonObject
            {
                ["path"] = ShowCommand.Clean(entry.Key.Path),
                ["side"] = entry.Key.Side,
                ["repo"] = entry.Key.Repo,
                ["sha"] = entry.Key.Sha,
                ["ranges"] = ReviewedRanges.RangesJson(entry.Value),
            });
        }

        return array;
    }

    /// <summary>Bookmarks, newest first (then by id), paths cleaned like every other string.</summary>
    public static JsonArray BookmarksJson(IEnumerable<Bookmark> bookmarks)
    {
        var array = new JsonArray();
        foreach (Bookmark b in bookmarks.OrderByDescending(x => x.CreatedAt, StringComparer.Ordinal).ThenBy(x => x.Id, StringComparer.Ordinal))
        {
            JsonObject o = b.ToJson();
            o["path"] = ShowCommand.Clean(b.Key.Path);
            array.Add(o);
        }

        return array;
    }

    public static string ErrorJson(string error, IEnumerable<string>? violations = null, string? message = null)
    {
        var o = new JsonObject { ["error"] = error };
        if (message is not null)
        {
            o["message"] = ShowCommand.Clean(message);
        }

        if (violations is not null)
        {
            o["violations"] = new JsonArray([.. violations.Take(200).Select(v => (JsonNode)JsonValue.Create(ShowCommand.Clean(v))!)]);
        }

        return o.ToJsonString();
    }

    private static JsonObject? Range(HunkRange? r) => r is null ? null : new JsonObject { ["start"] = r.Start, ["count"] = r.Count };

    /// <summary>A deep copy with every string value cleaned. Property names are schema-defined and kept.</summary>
    private static JsonNode? Cleaned(JsonNode? node) => node switch
    {
        null => null,
        JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, Cleaned(kv.Value)))),
        JsonArray a => new JsonArray([.. a.Select(Cleaned)]),
        JsonValue v when v.TryGetValue(out string? s) => JsonValue.Create(ShowCommand.Clean(s)),
        _ => node.DeepClone(),
    };
}
