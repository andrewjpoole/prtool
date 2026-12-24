using System.Text.Json.Nodes;
using PrTooling.Cli.Authoring;

namespace PrTooling.Cli.Stories;

/// <summary>
/// Which diff units a "mark as reviewed" scope means: one hunk, a file, a story group (with its child
/// groups), a change class, or everything. The server resolves a scope itself from the validated story and
/// the diff, so a client never supplies a list of ids. A unit belongs to its most significant class: when
/// one unit has changes of several classes, marking "trivial" does not mark it. Pure.
/// </summary>
internal sealed class ReviewScopes
{
    internal static readonly string[] ClassNames = ["trivial", "supporting", "significant"];

    private readonly List<string> _all;
    private readonly HashSet<string> _known;
    private readonly Dictionary<string, List<string>> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _classes = new(StringComparer.Ordinal);

    public ReviewScopes(JsonNode story, IReadOnlyList<HunkInfo> units)
    {
        _all = [.. units.Select(u => u.Id)];
        _known = [.. _all];

        foreach (HunkInfo u in units)
        {
            if (!_files.TryGetValue(u.FileId, out List<string>? list))
            {
                list = [];
                _files[u.FileId] = list;
            }

            list.Add(u.Id);
        }

        var changes = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        var unitRank = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (JsonNode? c in story["changes"]!.AsArray())
        {
            changes[c!["id"]!.GetValue<string>()] = c;
            string unit = c["hunkRef"]!.GetValue<string>();
            unitRank[unit] = Math.Max(unitRank.GetValueOrDefault(unit, -1), ClassRank(c, out _));
        }

        foreach (string name in ClassNames)
        {
            _classes[name] = [];
        }

        foreach (string id in _all)
        {
            // A unit no change refers to cannot occur in a valid story; treat it as significant.
            _classes[ClassNames[unitRank.GetValueOrDefault(id, 2)]].Add(id);
        }

        List<JsonNode> groups = [.. story["groups"]!.AsArray().Select(g => g!)];
        ILookup<string?, JsonNode> children = groups.ToLookup(g => g["parentId"]?.GetValue<string>(), StringComparer.Ordinal);

        List<string> Collect(JsonNode group, HashSet<string> seen)
        {
            var result = new List<string>();
            foreach (JsonNode? changeId in group["changeIds"]!.AsArray())
            {
                if (changes.TryGetValue(changeId!.GetValue<string>(), out JsonNode? change))
                {
                    string unit = change["hunkRef"]!.GetValue<string>();
                    if (_known.Contains(unit) && seen.Add(unit))
                    {
                        result.Add(unit);
                    }
                }
            }

            foreach (JsonNode child in children[group["id"]!.GetValue<string>()])
            {
                result.AddRange(Collect(child, seen));
            }

            return result;
        }

        foreach (JsonNode g in groups)
        {
            _groups[g["id"]!.GetValue<string>()] = Collect(g, []);
        }
    }

    public IReadOnlyList<string> All => _all;

    public IReadOnlyList<string> Group(string id) => _groups.TryGetValue(id, out List<string>? ids) ? ids : [];

    public IReadOnlyList<string> File(string fileId) => _files.TryGetValue(fileId, out List<string>? ids) ? ids : [];

    public IReadOnlyList<string> Class(string name) => _classes.TryGetValue(name, out List<string>? ids) ? ids : [];

    /// <summary>The unit ids a scope means, or null when the scope or key is unknown.</summary>
    public IReadOnlyList<string>? Resolve(string scope, string key) => scope switch
    {
        "all" => _all,
        "hunk" => _known.Contains(key) ? [key] : null,
        "file" => _files.TryGetValue(key, out List<string>? f) ? f : null,
        "group" => _groups.TryGetValue(key, out List<string>? g) ? g : null,
        "class" => _classes.TryGetValue(key, out List<string>? c) ? c : null,
        _ => null,
    };

    public bool Contains(string unitId) => _known.Contains(unitId);

    /// <summary>0 trivial, 1 supporting, 2 significant. No class counts as significant (schema README consumer rule).</summary>
    internal static int ClassRank(JsonNode change, out bool unclassified)
    {
        string? name = change["class"]?.GetValue<string>();
        int rank = Array.IndexOf(ClassNames, name);
        unclassified = rank < 0;
        return rank < 0 ? 2 : rank;
    }
}
