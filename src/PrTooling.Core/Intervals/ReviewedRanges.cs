using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PrTooling.Core.Model;

namespace PrTooling.Core.Intervals;

/// <summary>
/// Identifies one file whose lines are tracked: <see cref="Repo"/> and <see cref="Sha"/> are null for a file of the PR
/// itself (a touched file) and set (lower-case <c>owner/repo</c>, full hex SHA, side <c>head</c>) for a cached context file.
/// </summary>
public readonly record struct RangeKey(string Path, string Side, string? Repo, string? Sha);

/// <summary>
/// The reviewed line ranges of one reviewer on one PR: a canonical list per <see cref="RangeKey"/>, with the document's
/// strict reader and writer (the <c>reviewedRanges</c> member of the local review progress file). Independent of hunk
/// marks. A key with no ranges is not kept. Not thread-safe; the caller serialises access.
/// </summary>
public sealed partial class ReviewedRanges
{
    private readonly Dictionary<RangeKey, IReadOnlyList<LineSpan>> _entries = [];

    public int Files => _entries.Count;

    public int RangeCount => _entries.Values.Sum(r => r.Count);

    public long Lines => _entries.Values.Sum(LineRanges.Coverage);

    public IReadOnlyList<LineSpan> Get(RangeKey key) => _entries.TryGetValue(key, out IReadOnlyList<LineSpan>? ranges) ? ranges : [];

    public IEnumerable<KeyValuePair<RangeKey, IReadOnlyList<LineSpan>>> Entries => _entries.OrderBy(e => e.Key.Path, StringComparer.Ordinal)
        .ThenBy(e => e.Key.Side, StringComparer.Ordinal)
        .ThenBy(e => e.Key.Repo, StringComparer.Ordinal)
        .ThenBy(e => e.Key.Sha, StringComparer.Ordinal);

    /// <summary>
    /// Adds <paramref name="range"/> for <paramref name="key"/>. False (and nothing changed) when that would pass a cap
    /// (<see cref="LineRanges.MaxFiles"/>, <see cref="LineRanges.MaxRangesPerFile"/>, <see cref="LineRanges.MaxRangesTotal"/>).
    /// </summary>
    public bool TryMark(RangeKey key, LineSpan range)
    {
        IReadOnlyList<LineSpan> before = Get(key);
        IReadOnlyList<LineSpan> after = LineRanges.Mark(before, range);
        if (after.Count > LineRanges.MaxRangesPerFile
            || (before.Count == 0 && _entries.Count >= LineRanges.MaxFiles)
            || RangeCount - before.Count + after.Count > LineRanges.MaxRangesTotal)
        {
            return false;
        }

        _entries[key] = after;
        return true;
    }

    /// <summary>Removes <paramref name="range"/>; the entry disappears when nothing is left. Unmarking can split a range, so it can pass a cap: false and unchanged then.</summary>
    public bool TryUnmark(RangeKey key, LineSpan range)
    {
        IReadOnlyList<LineSpan> before = Get(key);
        if (before.Count == 0)
        {
            return true;
        }

        IReadOnlyList<LineSpan> after = LineRanges.Unmark(before, range);
        if (after.Count > LineRanges.MaxRangesPerFile || RangeCount - before.Count + after.Count > LineRanges.MaxRangesTotal)
        {
            return false;
        }

        if (after.Count == 0)
        {
            _entries.Remove(key);
        }
        else
        {
            _entries[key] = after;
        }

        return true;
    }

    public JsonArray ToJson()
    {
        var array = new JsonArray();
        foreach (KeyValuePair<RangeKey, IReadOnlyList<LineSpan>> entry in Entries)
        {
            array.Add(new JsonObject
            {
                ["path"] = entry.Key.Path,
                ["side"] = entry.Key.Side,
                ["repo"] = entry.Key.Repo,
                ["sha"] = entry.Key.Sha,
                ["ranges"] = RangesJson(entry.Value),
            });
        }

        return array;
    }

    public static JsonArray RangesJson(IReadOnlyList<LineSpan> ranges) =>
        new([.. ranges.Select(r => (JsonNode)new JsonArray(JsonValue.Create(r.From), JsonValue.Create(r.To)))]);

    /// <summary>
    /// The strict reader. A null node (the member is absent: a file from before ranges) is the empty set. Anything else must be
    /// an array of <c>{path, side, repo?, sha?, ranges}</c> objects with no other member, a valid path, side <c>head</c>/<c>base</c>,
    /// <c>repo</c> and <c>sha</c> both null or both set (lower-case <c>owner/repo</c>; 40 or 64 lower-case hex; side head), unique keys,
    /// canonical non-empty ranges within <see cref="LineRanges.MaxLine"/>, and within the caps. The error names the position, never content.
    /// </summary>
    public static bool TryParse(JsonNode? node, [NotNullWhen(true)] out ReviewedRanges? result, out string error)
    {
        try
        {
            return TryParseCore(node, out result, out error);
        }
        catch (ArgumentException)
        {
            // JsonNode objects parse lazily: a member name that appears twice throws when the member is read.
            result = null;
            error = "reviewedRanges has a repeated member name";
            return false;
        }
    }

    private static bool TryParseCore(JsonNode? node, [NotNullWhen(true)] out ReviewedRanges? result, out string error)
    {
        result = null;
        error = string.Empty;
        var parsed = new ReviewedRanges();
        if (node is null)
        {
            result = parsed;
            return true;
        }

        if (node is not JsonArray array)
        {
            error = "reviewedRanges is not an array";
            return false;
        }

        if (array.Count > LineRanges.MaxFiles)
        {
            error = "reviewedRanges has too many files";
            return false;
        }

        int total = 0;
        for (int i = 0; i < array.Count; i++)
        {
            if (!TryParseEntry(array[i], out RangeKey key, out IReadOnlyList<LineSpan>? ranges, out string problem))
            {
                error = $"reviewedRanges/{i} {problem}";
                return false;
            }

            total += ranges.Count;
            if (total > LineRanges.MaxRangesTotal || !parsed._entries.TryAdd(key, ranges))
            {
                error = total > LineRanges.MaxRangesTotal ? "reviewedRanges has too many ranges" : $"reviewedRanges/{i} repeats an earlier entry";
                return false;
            }
        }

        result = parsed;
        return true;
    }

    /// <summary>The key rules shared by the reader and the API: false when the combination is not allowed.</summary>
    public static bool IsValidKey(RangeKey key) =>
        (RepoPath.IsValid(key.Path) || ContextPath.Check(key.Path) is null)
        && key.Side is "head" or "base"
        && ((key.Repo is null && key.Sha is null)
            || (key.Repo is not null && key.Sha is not null && key.Side == "head" && RepoPattern().IsMatch(key.Repo) && ShaPattern().IsMatch(key.Sha)));

    private static bool TryParseEntry(JsonNode? node, out RangeKey key, [NotNullWhen(true)] out IReadOnlyList<LineSpan>? ranges, out string problem)
    {
        key = default;
        ranges = null;
        problem = "is not an object";
        if (node is not JsonObject o)
        {
            return false;
        }

        problem = "has a member that is not allowed";
        if (o.Any(m => m.Key is not ("path" or "side" or "repo" or "sha" or "ranges")))
        {
            return false;
        }

        problem = "has an invalid path, side, repo or sha";
        string? path = StringOf(o["path"]);
        string? side = StringOf(o["side"]);
        if (path is null || side is null || !TryOptionalString(o, "repo", out string? repo) || !TryOptionalString(o, "sha", out string? sha))
        {
            return false;
        }

        key = new RangeKey(path, side, repo, sha);
        if (!IsValidKey(key))
        {
            return false;
        }

        problem = "has invalid ranges";
        if (o["ranges"] is not JsonArray list || list.Count is 0 or > LineRanges.MaxRangesPerFile)
        {
            return false;
        }

        var parsed = new List<LineSpan>(list.Count);
        foreach (JsonNode? item in list)
        {
            if (item is not JsonArray pair || pair.Count != 2 || !IntOf(pair[0], out int from) || !IntOf(pair[1], out int to))
            {
                return false;
            }

            parsed.Add(new LineSpan(from, to));
        }

        if (!LineRanges.IsCanonical(parsed, out _))
        {
            problem = "has ranges that are not sorted, within bounds, non-overlapping and non-adjacent";
            return false;
        }

        ranges = parsed;
        return true;
    }

    private static string? StringOf(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool TryOptionalString(JsonObject o, string name, out string? value)
    {
        value = null;
        return o[name] is null || (value = StringOf(o[name])) is not null;
    }

    private static bool IntOf(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value);
    }

    [GeneratedRegex(@"\A[a-z0-9](?:[a-z0-9-]{0,38})/(?!\.{1,2}\z)[a-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RepoPattern();

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShaPattern();
}
