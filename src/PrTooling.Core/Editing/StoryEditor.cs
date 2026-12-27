using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Editing;

/// <summary>
/// Pure edit operations over a <see cref="PrStory"/>'s groups and change metadata. A list of operations is
/// applied in order to an in-memory copy and either all succeed (a new story) or none do (an error naming the
/// operation). The input story is never modified.
/// <para>
/// Coverage is preserved by construction: an operation moves changes between groups, it never creates, deletes or
/// rewrites a change's <c>hunkRef</c>, <c>selection</c>, <c>anchor</c> or <c>kind</c>, so what the story covers
/// of the diff cannot change. Only metadata that does not feed coverage can be edited on a change
/// (<c>class</c>, <c>reason</c>, <c>tags</c>). A change is in exactly one place (one group's direct list, or
/// ungrouped); moving it removes it from where it was.
/// </para>
/// <para>
/// After the last operation the group structure is checked (no empty leaf group, no change directly in a group
/// and an ancestor) and sibling orders are renumbered 0..n-1 keeping their relative order. The caller still runs
/// the full validator, which also checks things only it can see (tags, <c>group://</c> links in comments).
/// </para>
/// </summary>
public static partial class StoryEditor
{
    /// <summary>Maximum operations in one edit, a guard against a runaway producer.</summary>
    public const int MaxOperations = 500;

    private static readonly string[] CommonKeys = ["op"];

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^(rename|move|format|generated|lockfile|test-only|config|infra|docs|mechanical-refactor|imports-only|whitespace-only|x-[a-z0-9]+(-[a-z0-9]+)*)$")]
    private static partial Regex TagPattern();

    /// <summary>The result of <see cref="Apply"/>: <see cref="Story"/> on success, otherwise <see cref="Error"/>.</summary>
    public sealed record Result(PrStory? Story, string? Error)
    {
        public bool Ok => Story is not null;
    }

    /// <summary>Applies the operations in the JSON array to <paramref name="story"/>.</summary>
    public static Result Apply(PrStory story, JsonNode? operations)
    {
        if (operations is not JsonArray array)
        {
            return Fail("the operations must be a JSON array.");
        }

        if (array.Count == 0)
        {
            return Fail("the operations array is empty.");
        }

        if (array.Count > MaxOperations)
        {
            return Fail($"too many operations (max {MaxOperations}).");
        }

        var state = new State(story);
        for (int i = 0; i < array.Count; i++)
        {
            try
            {
                if (array[i] is not JsonObject op)
                {
                    throw new EditException("is not an object.");
                }

                Run(state, op);
            }
            catch (EditException ex)
            {
                return Fail($"operation {i}: {ex.Message}");
            }
        }

        try
        {
            return new Result(state.Finish(), null);
        }
        catch (EditException ex)
        {
            return Fail($"after the last operation: {ex.Message}");
        }
    }

    private static Result Fail(string message) => new(null, "error: " + message);

    private static void Run(State s, JsonObject op)
    {
        string name = Str(op, "op") ?? throw new EditException("has no \"op\".");
        switch (name)
        {
            case "createGroup":
                Known(op, "title", "id", "summary", "rationale", "parentId", "changeIds");
                s.CreateGroup(Str(op, "id"), Req(op, "title"), Str(op, "summary"), Str(op, "rationale"), Str(op, "parentId"), Ids(op, "changeIds", required: false));
                break;
            case "updateGroup":
                Known(op, "id", "title", "summary", "rationale");
                s.UpdateGroup(Req(op, "id"), op.ContainsKey("title") ? Req(op, "title") : null, op, "summary", "rationale");
                break;
            case "moveChanges":
                Known(op, "changeIds", "to");
                s.MoveChanges(Ids(op, "changeIds", required: true), Str(op, "to"));
                break;
            case "moveGroup":
                Known(op, "id", "parentId");
                s.MoveGroup(Req(op, "id"), Str(op, "parentId"));
                break;
            case "reorderGroups":
                Known(op, "ids", "parentId");
                s.Reorder(Str(op, "parentId"), Ids(op, "ids", required: true));
                break;
            case "mergeGroups":
                Known(op, "from", "into");
                s.Merge(Ids(op, "from", required: true), Req(op, "into"));
                break;
            case "splitGroup":
                Known(op, "id", "title", "changeIds", "newId", "summary", "rationale");
                s.Split(Req(op, "id"), Req(op, "title"), Ids(op, "changeIds", required: true), Str(op, "newId"), Str(op, "summary"), Str(op, "rationale"));
                break;
            case "deleteGroup":
                Known(op, "id", "into");
                s.Delete(Req(op, "id"), Str(op, "into"));
                break;
            case "reclassify":
                Known(op, "changeIds", "class");
                s.Reclassify(Ids(op, "changeIds", required: true), ParseClass(Req(op, "class")));
                break;
            case "updateChange":
                Known(op, "id", "reason", "tags");
                s.UpdateChange(Req(op, "id"), op, "reason", op["tags"] as JsonArray, op.ContainsKey("tags"));
                break;
            case "addTour":
                Known(op, "tour");
                s.AddTour(op["tour"]);
                break;
            case "removeTour":
                Known(op, "id");
                s.RemoveTour(Req(op, "id"));
                break;
            default:
                throw new EditException($"unknown op \"{Printable(name)}\".");
        }
    }

    private static ChangeClass ParseClass(string value) => value switch
    {
        "significant" => ChangeClass.Significant,
        "supporting" => ChangeClass.Supporting,
        "trivial" => ChangeClass.Trivial,
        _ => throw new EditException("\"class\" must be significant, supporting or trivial."),
    };

    private static void Known(JsonObject op, params string[] allowed)
    {
        foreach (string key in op.Select(p => p.Key))
        {
            if (!CommonKeys.Contains(key, StringComparer.Ordinal) && !allowed.Contains(key, StringComparer.Ordinal))
            {
                throw new EditException($"has an unknown property \"{Printable(key)}\".");
            }
        }
    }

    private static string? Str(JsonObject op, string key)
    {
        if (!op.TryGetPropertyValue(key, out JsonNode? node) || node is null)
        {
            return null;
        }

        return node is JsonValue v && v.TryGetValue(out string? s) ? s : throw new EditException($"\"{key}\" must be a string.");
    }

    private static string Req(JsonObject op, string key) =>
        Str(op, key) is { Length: > 0 } s ? s : throw new EditException($"\"{key}\" is required and must be a non-empty string.");

    private static List<string> Ids(JsonObject op, string key, bool required)
    {
        if (!op.TryGetPropertyValue(key, out JsonNode? node) || node is null)
        {
            return required ? throw new EditException($"\"{key}\" is required.") : [];
        }

        if (node is not JsonArray array)
        {
            throw new EditException($"\"{key}\" must be an array of ids.");
        }

        var result = new List<string>();
        foreach (JsonNode? item in array)
        {
            string id = item is JsonValue v && v.TryGetValue(out string? s) ? s : throw new EditException($"\"{key}\" must hold only strings.");
            if (!IdPattern().IsMatch(id))
            {
                throw new EditException($"\"{key}\" holds an invalid id \"{Printable(id)}\".");
            }

            if (result.Contains(id, StringComparer.Ordinal))
            {
                throw new EditException($"\"{key}\" lists \"{id}\" twice.");
            }

            result.Add(id);
        }

        return required && result.Count == 0 ? throw new EditException($"\"{key}\" must not be empty.") : result;
    }

    // Echoes untrusted text into an error line: bounded, and control characters replaced.
    private static string Printable(string value)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in value.Length > 60 ? value[..60] : value)
        {
            sb.Append(char.IsControl(c) || char.IsSurrogate(c) ? '?' : c);
        }

        return sb.ToString();
    }

    private sealed class EditException(string message) : Exception(message);

    private sealed class G
    {
        public required string Id { get; init; }

        public required string Title { get; set; }

        public string? Summary { get; set; }

        public string? Rationale { get; set; }

        public int Order { get; set; }

        public string? ParentId { get; set; }

        public required List<string> Changes { get; init; }
    }

    private sealed class State
    {
        private readonly PrStory _story;
        private readonly List<G> _groups;
        private readonly List<string> _ungrouped;
        private readonly Dictionary<string, Change> _changes;
        private readonly List<string> _changeOrder;
        private readonly List<(string Tour, int Step, string Group)> _tourGroupRefs = [];
        private readonly Dictionary<string, string> _tourRemap = new(StringComparer.Ordinal);
        private readonly HashSet<string> _tourDeleted = new(StringComparer.Ordinal);
        private readonly List<Tour> _tours;
        private bool _tourAdded;
        private int _nextSequence;

        public State(PrStory story)
        {
            _story = story;
            _groups = [.. story.Groups.Select(g => new G
            {
                Id = g.Id,
                Title = g.Title,
                Summary = g.Summary,
                Rationale = g.Rationale,
                Order = g.Order,
                ParentId = g.ParentId,
                Changes = [.. g.ChangeIds],
            })];
            _ungrouped = [.. story.UngroupedChangeIds];
            _changes = story.Changes.ToDictionary(c => c.Id, StringComparer.Ordinal);
            _changeOrder = [.. story.Changes.Select(c => c.Id)];
            _tours = [.. story.Tours];
        }

        public void AddTour(JsonNode? node)
        {
            if (node is not JsonObject)
            {
                throw new EditException("\"tour\" is required and must be a tour object.");
            }

            Tour tour;
            try
            {
                tour = PrToolJson.ReadTour(node.ToJsonString());
            }
            catch (System.Text.Json.JsonException)
            {
                // The serializer's message can quote document text; give the rule instead.
                throw new EditException("\"tour\" is not a valid tour object (unknown or missing property, wrong type, or a step that is not exactly one of commentId, groupId or anchor).");
            }

            if (!IdPattern().IsMatch(tour.Id))
            {
                throw new EditException($"tour id \"{Printable(tour.Id)}\" is not a valid id.");
            }

            if (_tours.Exists(t => string.Equals(t.Id, tour.Id, StringComparison.Ordinal)))
            {
                throw new EditException($"tour \"{tour.Id}\" already exists.");
            }

            _tours.Add(tour with
            {
                Origin = NormaliseSource(tour.Origin),
                Steps = [.. tour.Steps.Select(st => st.Anchor is null ? st : st with { Anchor = NormaliseSource(st.Anchor) })],
            });
            _tourAdded = true;
        }

        public void RemoveTour(string id)
        {
            int index = _tours.FindIndex(t => string.Equals(t.Id, id, StringComparison.Ordinal));
            if (index < 0)
            {
                throw new EditException($"tour \"{Printable(id)}\" does not exist.");
            }

            _tours.RemoveAt(index);
        }

        // The one place an anchor source is normalised: owner and repository are stored in lower case
        // (GitHub ignores their case), which is also the context cache key.
        private static Anchor? NormaliseSource(Anchor? anchor) =>
            anchor?.Source is { } source
                ? anchor with { Source = source with { Owner = source.Owner.ToLowerInvariant(), Repo = source.Repo.ToLowerInvariant() } }
                : anchor;

        private G Group(string id) =>
            _groups.Find(g => string.Equals(g.Id, id, StringComparison.Ordinal)) ?? throw new EditException($"group \"{Printable(id)}\" does not exist.");

        private bool HasGroup(string id) => _groups.Exists(g => string.Equals(g.Id, id, StringComparison.Ordinal));

        private void RequireChange(string id)
        {
            if (!_changes.ContainsKey(id))
            {
                throw new EditException($"change \"{Printable(id)}\" does not exist.");
            }
        }

        private string NewGroupId(string? requested)
        {
            if (requested is not null)
            {
                if (!IdPattern().IsMatch(requested))
                {
                    throw new EditException($"\"{Printable(requested)}\" is not a valid id.");
                }

                return HasGroup(requested) ? throw new EditException($"group \"{requested}\" already exists.") : requested;
            }

            string id;
            do
            {
                id = "g" + (++_nextSequence).ToString(CultureInfo.InvariantCulture);
            }
            while (HasGroup(id));
            return id;
        }

        private int NextOrder(string? parentId) =>
            _groups.Where(g => string.Equals(g.ParentId, parentId, StringComparison.Ordinal)).Select(g => g.Order + 1).DefaultIfEmpty(0).Max();

        private void Detach(string changeId)
        {
            foreach (G g in _groups)
            {
                g.Changes.RemoveAll(c => string.Equals(c, changeId, StringComparison.Ordinal));
            }

            _ungrouped.RemoveAll(c => string.Equals(c, changeId, StringComparison.Ordinal));
        }

        private void Place(string changeId, string? groupId)
        {
            Detach(changeId);
            if (groupId is null)
            {
                _ungrouped.Add(changeId);
            }
            else
            {
                Group(groupId).Changes.Add(changeId);
            }
        }

        private bool IsDescendantOrSelf(string candidate, string ancestor)
        {
            int guard = 0;
            for (string? current = candidate; current is not null && guard++ <= _groups.Count; current = Group(current).ParentId)
            {
                if (string.Equals(current, ancestor, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public void CreateGroup(string? id, string title, string? summary, string? rationale, string? parentId, List<string> changeIds)
        {
            if (parentId is not null)
            {
                _ = Group(parentId);
            }

            foreach (string c in changeIds)
            {
                RequireChange(c);
            }

            string newId = NewGroupId(id);
            _groups.Add(new G { Id = newId, Title = title, Summary = summary, Rationale = rationale, Order = NextOrder(parentId), ParentId = parentId, Changes = [] });
            foreach (string c in changeIds)
            {
                Place(c, newId);
            }
        }

        public void UpdateGroup(string id, string? title, JsonObject op, string summaryKey, string rationaleKey)
        {
            G g = Group(id);
            if (title is not null)
            {
                g.Title = title;
            }

            if (op.ContainsKey(summaryKey))
            {
                g.Summary = Str(op, summaryKey);
            }

            if (op.ContainsKey(rationaleKey))
            {
                g.Rationale = Str(op, rationaleKey);
            }
        }

        public void MoveChanges(List<string> changeIds, string? to)
        {
            if (to is not null)
            {
                _ = Group(to);
            }

            foreach (string c in changeIds)
            {
                RequireChange(c);
            }

            foreach (string c in changeIds)
            {
                Place(c, to);
            }
        }

        public void MoveGroup(string id, string? parentId)
        {
            G g = Group(id);
            if (parentId is not null)
            {
                _ = Group(parentId);
                if (IsDescendantOrSelf(parentId, id))
                {
                    throw new EditException($"cannot move group \"{id}\" into itself or its own descendant.");
                }
            }

            g.ParentId = parentId;
            g.Order = NextOrder(parentId);
        }

        public void Reorder(string? parentId, List<string> ids)
        {
            if (parentId is not null)
            {
                _ = Group(parentId);
            }

            List<G> siblings = [.. _groups.Where(g => string.Equals(g.ParentId, parentId, StringComparison.Ordinal))];
            if (siblings.Count != ids.Count || !siblings.All(g => ids.Contains(g.Id, StringComparer.Ordinal)))
            {
                throw new EditException("\"ids\" must list exactly the sibling groups under that parent, each once.");
            }

            for (int i = 0; i < ids.Count; i++)
            {
                Group(ids[i]).Order = i;
            }
        }

        public void Merge(List<string> from, string into)
        {
            _ = Group(into);
            if (from.Contains(into, StringComparer.Ordinal))
            {
                throw new EditException("\"into\" must not be one of \"from\".");
            }

            foreach (string id in from)
            {
                _ = Group(id);
                if (IsDescendantOrSelf(into, id))
                {
                    throw new EditException($"cannot merge \"{id}\" into its own descendant \"{into}\"; merge the other way round or move it first.");
                }
            }

            foreach (string id in from)
            {
                G source = Group(id);
                foreach (string c in source.Changes.ToList())
                {
                    Place(c, into);
                }

                foreach (G child in _groups.Where(g => string.Equals(g.ParentId, id, StringComparison.Ordinal)).ToList())
                {
                    child.ParentId = into;
                    child.Order = NextOrder(into);
                }

                _tourRemap[id] = into;
                _groups.Remove(source);
            }

        }

        public void Split(string id, string title, List<string> changeIds, string? newId, string? summary, string? rationale)
        {
            G source = Group(id);
            foreach (string c in changeIds)
            {
                RequireChange(c);
                if (!source.Changes.Contains(c, StringComparer.Ordinal))
                {
                    throw new EditException($"change \"{Printable(c)}\" is not a direct member of group \"{id}\".");
                }
            }

            string created = NewGroupId(newId);
            // Placed right after the source: orders are renumbered at the end keeping relative order.
            _groups.Add(new G { Id = created, Title = title, Summary = summary, Rationale = rationale, Order = source.Order, ParentId = source.ParentId, Changes = [], });
            _splitAfter[created] = id;
            foreach (string c in changeIds)
            {
                Place(c, created);
            }
        }

        private readonly Dictionary<string, string> _splitAfter = new(StringComparer.Ordinal);

        public void Delete(string id, string? into)
        {
            G g = Group(id);
            if (into is not null)
            {
                _ = Group(into);
                if (string.Equals(into, id, StringComparison.Ordinal) || IsDescendantOrSelf(into, id))
                {
                    throw new EditException("\"into\" must not be the group itself or one of its descendants.");
                }
            }

            string? changeTarget = into ?? g.ParentId;
            string? childTarget = into ?? g.ParentId;
            foreach (string c in g.Changes.ToList())
            {
                Place(c, changeTarget);
            }

            foreach (G child in _groups.Where(x => string.Equals(x.ParentId, id, StringComparison.Ordinal)).ToList())
            {
                child.ParentId = childTarget;
                child.Order = NextOrder(childTarget);
            }

            if (changeTarget is not null)
            {
                _tourRemap[id] = changeTarget;
            }
            else
            {
                _tourDeleted.Add(id);
            }

            _groups.Remove(g);
        }

        public void Reclassify(List<string> changeIds, ChangeClass cls)
        {
            foreach (string c in changeIds)
            {
                RequireChange(c);
            }

            foreach (string c in changeIds)
            {
                _changes[c] = _changes[c] with { Class = cls };
            }
        }

        public void UpdateChange(string id, JsonObject op, string reasonKey, JsonArray? tags, bool hasTags)
        {
            RequireChange(id);
            Change change = _changes[id];
            if (op.ContainsKey(reasonKey))
            {
                string? reason = Str(op, reasonKey);
                if (reason is { Length: > 4000 })
                {
                    throw new EditException("\"reason\" is too long (max 4000).");
                }

                change = change with { Reason = reason };
            }

            if (hasTags)
            {
                if (tags is null)
                {
                    throw new EditException("\"tags\" must be an array of strings.");
                }

                var list = new List<string>();
                foreach (JsonNode? t in tags)
                {
                    string tag = t is JsonValue v && v.TryGetValue(out string? s) ? s : throw new EditException("\"tags\" must hold only strings.");
                    if (!TagPattern().IsMatch(tag) || list.Contains(tag, StringComparer.Ordinal))
                    {
                        throw new EditException($"tag \"{Printable(tag)}\" is not a schema tag (an enum value or x-<kebab>), or is repeated.");
                    }

                    list.Add(tag);
                }

                change = change with { Tags = list };
            }

            _changes[id] = change;
        }

        public PrStory Finish()
        {
            // Sibling order: relative order kept (a split group sorts right after its source), renumbered 0..n-1.
            foreach (IGrouping<string, G> siblings in _groups.GroupBy(g => g.ParentId ?? string.Empty, StringComparer.Ordinal).ToList())
            {
                List<G> sorted = [.. siblings.OrderBy(g => g.Order).ThenBy(g => _splitAfter.ContainsKey(g.Id) ? 1 : 0)];
                // Move each split-created group directly after its source.
                foreach (G created in sorted.Where(g => _splitAfter.ContainsKey(g.Id)).ToList())
                {
                    G? source = sorted.Find(g => string.Equals(g.Id, _splitAfter[created.Id], StringComparison.Ordinal));
                    if (source is not null)
                    {
                        sorted.Remove(created);
                        sorted.Insert(sorted.IndexOf(source) + 1, created);
                    }
                }

                for (int i = 0; i < sorted.Count; i++)
                {
                    sorted[i].Order = i;
                }
            }

            foreach (G g in _groups)
            {
                if (g.Changes.Count == 0 && !_groups.Exists(h => string.Equals(h.ParentId, g.Id, StringComparison.Ordinal)))
                {
                    throw new EditException($"group \"{g.Id}\" would have no change and no child group; move changes into it or delete it.");
                }

                for (string? a = g.ParentId; a is not null; a = Group(a).ParentId)
                {
                    string? dup = g.Changes.Find(c => Group(a).Changes.Contains(c, StringComparer.Ordinal));
                    if (dup is not null)
                    {
                        throw new EditException($"change \"{dup}\" would be a direct member of both \"{g.Id}\" and its ancestor \"{a}\".");
                    }
                }
            }

            List<Tour> tours = [];
            foreach (Tour tour in _tours)
            {
                var steps = new List<TourStep>();
                foreach (TourStep step in tour.Steps)
                {
                    if (step.GroupId is string gid)
                    {
                        if (_tourDeleted.Contains(gid))
                        {
                            throw new EditException($"group \"{gid}\" is used by tour \"{tour.Id}\" and has no group to move its tour steps to; give \"into\".");
                        }

                        string current = gid;
                        for (int guard = 0; _tourRemap.TryGetValue(current, out string? next) && guard < 64; guard++)
                        {
                            current = next;
                        }

                        steps.Add(string.Equals(current, gid, StringComparison.Ordinal) ? step : TourStep.ForGroup(current));
                    }
                    else
                    {
                        steps.Add(step);
                    }
                }

                tours.Add(tour with { Steps = steps });
            }

            return _story with
            {
                SchemaVersion = _tourAdded ? SchemaVersionPolicy.Current : _story.SchemaVersion,
                Changes = [.. _changeOrder.Select(id => _changes[id])],
                Groups = [.. _groups.Select(g => new PrTooling.Core.Model.Group
                {
                    Id = g.Id,
                    Title = g.Title,
                    Summary = g.Summary,
                    Rationale = g.Rationale,
                    Order = g.Order,
                    ParentId = g.ParentId,
                    ChangeIds = g.Changes,
                })],
                UngroupedChangeIds = _ungrouped,
                Tours = tours,
            };
        }
    }
}
