using System.Globalization;
using PrTooling.Core.Diff;
using PrTooling.Core.Links;
using PrTooling.Core.Model;

namespace PrTooling.Core.Validation;

/// <summary>
/// Stage 4 of PrStory validation (README §5 to §7, reporting rules §9.3). Runs only on a document
/// that passed stages 1 to 3, so the diff parsed and matches the story's fingerprint.
/// <para>
/// No cascades (§9.3): a change whose hunkRef fails INV-COV-4 has no units and is skipped by
/// INV-COV-3, INV-COV-5, INV-ANC-3 and INV-KIND-1/2; an <c>f1-</c> change with a selection reports
/// INV-COV-6 only for it; an anchor that fails INV-ANC-1 gets no line-count or span check; a group
/// that fails INV-GRP-2 is out of the parent graph; INV-GRP-5 skips a group whose parent chain reaches
/// an INV-GRP-3 cycle. A reference to an id that appears more than once counts as resolved: INV-ID-1
/// reports that fault, and the rule following the reference does not. Nor is it followed: a group with a
/// duplicated parentId leaves the parent graph, and a duplicated inReplyToId ends the reply chain.
/// Schema 1.2 follows the same rule: INV-TOUR-2 compares each step with the previous step's declared
/// depth, whether or not that step is itself reported; a tour origin or step anchor that fails
/// resolution reports its INV-ANC-1/INV-ANC-2 finding plus the owning INV-TOUR-1 or INV-TOUR-4.
/// </para>
/// </summary>
internal sealed class StoryInvariants
{
    private readonly PrStory _story;
    private readonly ParsedDiff _diff;
    private readonly FileContentLookup? _files;
    private readonly List<Violation> _violations;
    private readonly Func<string, string, string, string, byte[]?>? _contextFiles;
    private readonly Dictionary<(string, string, string, string), long?> _contextLineCounts = [];

    private readonly IdIndex _changeIds;
    private readonly IdIndex _groupIds;
    private readonly IdIndex _commentIds;
    private readonly HashSet<string> _basePaths = new(StringComparer.Ordinal);
    private readonly HashSet<string> _headPaths = new(StringComparer.Ordinal);
    private readonly Dictionary<(Side, string), long?> _lineCounts = [];

    public StoryInvariants(PrStory story, ParsedDiff diff, FileContentLookup? files, List<Violation> violations, Func<string, string, string, string, byte[]?>? contextFiles = null)
    {
        _contextFiles = contextFiles;
        _story = story;
        _diff = diff;
        _files = files;
        _violations = violations;
        _changeIds = new IdIndex(story.Changes.Select(c => c.Id));
        _groupIds = new IdIndex(story.Groups.Select(g => g.Id));
        _commentIds = new IdIndex(story.Comments.Select(c => c.Id));
        foreach (DiffFileEntry file in diff.Files)
        {
            if (file.OldPath != DiffRefs.DevNull)
            {
                _basePaths.Add(file.OldPath);
            }

            if (file.NewPath != DiffRefs.DevNull)
            {
                _headPaths.Add(file.NewPath);
            }
        }
    }

    public void Run()
    {
        CheckIds();
        CheckChanges();
        CheckGroups();
        CheckComments();
        CheckTours();
    }

    private void Add(string code, string pointer, string message) => _violations.Add(new Violation(code, pointer, message));

    private static string At(string prefix, int index) => prefix + "/" + index.ToString(CultureInfo.InvariantCulture);

    // INV-ID-1: each later occurrence of an id within one collection.
    private void CheckIds()
    {
        ReportDuplicates("/changes", _story.Changes.Select(c => c.Id));
        ReportDuplicates("/groups", _story.Groups.Select(g => g.Id));
        ReportDuplicates("/comments", _story.Comments.Select(c => c.Id));
        ReportDuplicates("/tours", _story.Tours.Select(t => t.Id));
    }

    private void ReportDuplicates(string collection, IEnumerable<string> ids)
    {
        var first = new Dictionary<string, int>(StringComparer.Ordinal);
        int index = 0;
        foreach (string id in ids)
        {
            if (!first.TryAdd(id, index))
            {
                Add(ViolationCodes.Id1, At(collection, index) + "/id", string.Create(CultureInfo.InvariantCulture, $"repeats the id of {At(collection, first[id])}; ids are unique within a collection."));
            }

            index++;
        }
    }

    private void CheckChanges()
    {
        IReadOnlyList<Change> changes = _story.Changes;
        var coverage = new Dictionary<UnitKey, List<int>>();
        for (int i = 0; i < changes.Count; i++)
        {
            Change change = changes[i];
            string at = At("/changes", i);
            bool anchorInverted = IsInverted(change.Anchor);
            if (change.Anchor.Source is not null)
            {
                Add(ViolationCodes.Anc4, at + "/anchor/source", "is only allowed on a tour origin or tour step anchor.");
            }

            if (anchorInverted)
            {
                Add(ViolationCodes.Anc1, at + "/anchor", "has startLine greater than endLine.");
            }

            DiffFileEntry? file = null;
            DiffHunk? hunk = null;
            List<UnitKey>? units = null;
            if (change.HunkRef.StartsWith(DiffRefs.FileRefPrefix, StringComparison.Ordinal))
            {
                if (change.Selection is not null)
                {
                    Add(ViolationCodes.Cov6, at + "/selection", "must be absent: the hunkRef is an f1- file unit, which has no lines.");
                }

                if (_diff.TryGetFileUnit(change.HunkRef, out DiffFileEntry found))
                {
                    file = found;
                    units = [UnitKey.ForFile(change.HunkRef)];
                }
                else
                {
                    Add(ViolationCodes.Cov4, at + "/hunkRef", "names no file unit in the diff (an f1- ref names a file entry with no changed lines).");
                }
            }
            else
            {
                if (_diff.TryGetHunk(change.HunkRef, out DiffFileEntry foundFile, out DiffHunk foundHunk))
                {
                    file = foundFile;
                    hunk = foundHunk;
                }
                else
                {
                    Add(ViolationCodes.Cov4, at + "/hunkRef", "names no hunk in the diff.");
                }

                if (change.Selection is not null)
                {
                    CheckSelectionOverlap(change.Selection, at);
                    if (hunk is not null)
                    {
                        CheckSelectionSpans(change.Selection, hunk, at);
                    }
                }

                if (hunk is not null)
                {
                    units = HunkUnits(hunk, change.Selection);
                }
            }

            if (file is not null)
            {
                if (units!.Count == 0)
                {
                    Add(ViolationCodes.Cov3, at, "covers no diff unit: its selection holds no changed line of the hunk.");
                }

                foreach (UnitKey unit in units)
                {
                    if (!coverage.TryGetValue(unit, out List<int>? owners))
                    {
                        coverage[unit] = owners = [];
                    }

                    owners.Add(i);
                }

                CheckChangeAnchor(change, file, hunk, anchorInverted, at);
                CheckKind(change, file, units, at);
            }

            CheckMoveCounterpart(change, i, at);
        }

        CheckCoverage(coverage);
    }

    private static List<UnitKey> HunkUnits(DiffHunk hunk, IReadOnlyList<LineRange>? selection)
    {
        var units = new List<UnitKey>();
        foreach (DiffLine line in hunk.Lines)
        {
            Side side;
            int number;
            if (line.Kind == DiffLineKind.Deleted)
            {
                (side, number) = (Side.Base, line.BaseLine!.Value);
            }
            else if (line.Kind == DiffLineKind.Added)
            {
                (side, number) = (Side.Head, line.HeadLine!.Value);
            }
            else
            {
                continue; // context lines and the no-newline marker are not units
            }

            if (selection is null || selection.Any(r => r.Side == side && r.StartLine <= number && number <= r.EndLine))
            {
                units.Add(UnitKey.ForLine(hunk.Ref, side, number));
            }
        }

        return units;
    }

    // INV-COV-5: each range has startLine <= endLine and lies inside the hunk span on its side.
    private void CheckSelectionSpans(IReadOnlyList<LineRange> selection, DiffHunk hunk, string at)
    {
        for (int j = 0; j < selection.Count; j++)
        {
            LineRange range = selection[j];
            string pointer = At(at + "/selection", j);
            if (range.StartLine > range.EndLine)
            {
                Add(ViolationCodes.Cov5, pointer, "has startLine greater than endLine.");
            }
            else if (!hunk.TryGetSpan(range.Side, out int start, out int end))
            {
                Add(ViolationCodes.Cov5, pointer, $"is on the {SideName(range.Side)} side, where the hunk span is empty.");
            }
            else if (range.StartLine < start || range.EndLine > end)
            {
                Add(ViolationCodes.Cov5, pointer, string.Create(CultureInfo.InvariantCulture, $"is not inside the hunk span {start}-{end} on the {SideName(range.Side)} side."));
            }
        }
    }

    // INV-COV-7: no two ranges on the same side overlap. Reported at the later range.
    private void CheckSelectionOverlap(IReadOnlyList<LineRange> selection, string at)
    {
        for (int k = 1; k < selection.Count; k++)
        {
            for (int m = 0; m < k; m++)
            {
                LineRange a = selection[m];
                LineRange b = selection[k];
                if (a.Side == b.Side && Math.Max(a.StartLine, b.StartLine) <= Math.Min(a.EndLine, b.EndLine))
                {
                    Add(ViolationCodes.Cov7, At(at + "/selection", k), string.Create(CultureInfo.InvariantCulture, $"overlaps selection range {m} on the same side."));
                    break;
                }
            }
        }
    }

    // INV-COV-1 (pointer "") and INV-COV-2 (at each later change covering a unit).
    private void CheckCoverage(Dictionary<UnitKey, List<int>> coverage)
    {
        IEnumerable<UnitKey> all = _diff.LineUnits.Select(u => UnitKey.ForLine(u.HunkRef, u.Side, u.Line))
            .Concat(_diff.FileUnits.Select(u => UnitKey.ForFile(u.FileRef)));
        foreach (UnitKey unit in all)
        {
            if (!coverage.TryGetValue(unit, out List<int>? owners) || owners.Count == 0)
            {
                Add(ViolationCodes.Cov1, string.Empty, $"{unit} is covered by no change.");
                continue;
            }

            foreach (int later in owners.Distinct().Skip(1))
            {
                Add(ViolationCodes.Cov2, At("/changes", later), string.Create(CultureInfo.InvariantCulture, $"covers {unit}, which /changes/{owners[0]} also covers."));
            }
        }
    }

    // INV-ANC-3 for a resolved change.
    private void CheckChangeAnchor(Change change, DiffFileEntry file, DiffHunk? hunk, bool anchorInverted, string at)
    {
        Anchor anchor = change.Anchor;
        string expected = anchor.Side == Side.Base ? file.OldPath : file.NewPath;
        string pointer = at + "/anchor";
        if (expected == DiffRefs.DevNull || !string.Equals(anchor.Path, expected, StringComparison.Ordinal))
        {
            Add(ViolationCodes.Anc3, pointer, $"path is not the {SideName(anchor.Side)}-side path of the change's file entry.");
            return;
        }

        if (anchor.StartLine is not int startLine || anchor.EndLine is not int endLine)
        {
            return;
        }

        if (hunk is null)
        {
            Add(ViolationCodes.Anc3, pointer, "must have no lines: the change is an f1- file unit.");
        }
        else if (anchorInverted)
        {
            // INV-ANC-1 already reported it; no span check (README §9.3).
        }
        else if (!hunk.TryGetSpan(anchor.Side, out int start, out int end))
        {
            Add(ViolationCodes.Anc3, pointer, $"has lines on the {SideName(anchor.Side)} side, where the hunk span is empty.");
        }
        else if (startLine < start || endLine > end)
        {
            Add(ViolationCodes.Anc3, pointer, string.Create(CultureInfo.InvariantCulture, $"is not inside the hunk span {start}-{end} on the {SideName(anchor.Side)} side."));
        }
    }

    // INV-KIND-1 and INV-KIND-2. "Added" and "deleted" are the README §3 definitions (oldPath or
    // newPath is /dev/null), not the §4 status: a binary added file has status binary and is still added.
    private void CheckKind(Change change, DiffFileEntry file, List<UnitKey> units, string at)
    {
        string pointer = at + "/kind";
        switch (change.Kind)
        {
            case ChangeKind.Add when !units.All(u => u.IsFile ? file.OldPath == DiffRefs.DevNull : u.Side == Side.Head):
                Add(ViolationCodes.Kind1, pointer, "is add, but the change covers units other than head-side lines or the file unit of an added file.");
                break;
            case ChangeKind.Delete when !units.All(u => u.IsFile ? file.NewPath == DiffRefs.DevNull : u.Side == Side.Base):
                Add(ViolationCodes.Kind1, pointer, "is delete, but the change covers units other than base-side lines or the file unit of a deleted file.");
                break;
            case ChangeKind.Rename when file.OldPath == file.NewPath || file.OldPath == DiffRefs.DevNull || file.NewPath == DiffRefs.DevNull:
                Add(ViolationCodes.Kind2, pointer, "is rename, but the file entry's old and new paths are equal or one of them is /dev/null.");
                break;
            default:
                break;
        }
    }

    // INV-KIND-3.
    private void CheckMoveCounterpart(Change change, int index, string at)
    {
        if (change.MoveCounterpartId is not string target || _changeIds.IsDuplicated(target))
        {
            return;
        }

        string pointer = at + "/moveCounterpartId";
        if (!_changeIds.TryFirst(target, out int other))
        {
            Add(ViolationCodes.Kind3, pointer, "names no change.");
        }
        else if (other == index)
        {
            Add(ViolationCodes.Kind3, pointer, "names the change itself.");
        }
        else if (_story.Changes[other].Kind != ChangeKind.Move)
        {
            Add(ViolationCodes.Kind3, pointer, string.Create(CultureInfo.InvariantCulture, $"names /changes/{other}, which is not kind move."));
        }
        else if (!string.Equals(_story.Changes[other].MoveCounterpartId, change.Id, StringComparison.Ordinal))
        {
            Add(ViolationCodes.Kind3, pointer, string.Create(CultureInfo.InvariantCulture, $"names /changes/{other}, whose moveCounterpartId does not point back."));
        }
    }

    private void CheckGroups()
    {
        IReadOnlyList<Group> groups = _story.Groups;
        int n = groups.Count;
        var parent = new int?[n];
        var excluded = new bool[n];
        var grouped = new HashSet<string>(StringComparer.Ordinal);
        for (int g = 0; g < n; g++)
        {
            Group group = groups[g];
            string at = At("/groups", g);
            for (int k = 0; k < group.ChangeIds.Count; k++)
            {
                grouped.Add(group.ChangeIds[k]);
                if (!_changeIds.Exists(group.ChangeIds[k]))
                {
                    Add(ViolationCodes.Grp1, At(at + "/changeIds", k), "names no change.");
                }
            }

            if (group.ParentId is not string parentId)
            {
                continue;
            }

            if (_groupIds.IsDuplicated(parentId))
            {
                // README §9.3 converse: resolved (INV-ID-1 reports it) but not followed. The group leaves
                // the parent graph as for INV-GRP-2: no INV-GRP-3, nobody's sibling, no ancestors.
                excluded[g] = true;
            }
            else if (!_groupIds.TryFirst(parentId, out int p))
            {
                Add(ViolationCodes.Grp2, at + "/parentId", "names no group.");
                excluded[g] = true;
            }
            else if (p == g)
            {
                Add(ViolationCodes.Grp2, at + "/parentId", "names the group itself.");
                excluded[g] = true;
            }
            else
            {
                parent[g] = p;
            }
        }

        bool[] onCycle = FindCycles(parent, out bool[] reachesCycle);
        for (int g = 0; g < n; g++)
        {
            if (onCycle[g])
            {
                Add(ViolationCodes.Grp3, At("/groups", g) + "/parentId", "is part of a parent cycle.");
            }
        }

        // INV-GRP-4: order unique among siblings (same parentId; top-level groups are siblings).
        foreach (IGrouping<string, int> siblings in Enumerable.Range(0, n).Where(g => !excluded[g]).GroupBy(g => groups[g].ParentId ?? string.Empty, StringComparer.Ordinal))
        {
            var orders = new Dictionary<int, int>();
            foreach (int g in siblings)
            {
                if (!orders.TryAdd(groups[g].Order, g))
                {
                    Add(ViolationCodes.Grp4, At("/groups", g) + "/order", string.Create(CultureInfo.InvariantCulture, $"equals the order of its sibling /groups/{orders[groups[g].Order]}."));
                }
            }
        }

        // INV-GRP-5: a direct change is not also direct in an ancestor.
        for (int g = 0; g < n; g++)
        {
            if (excluded[g] || reachesCycle[g])
            {
                continue;
            }

            for (int k = 0; k < groups[g].ChangeIds.Count; k++)
            {
                string id = groups[g].ChangeIds[k];
                for (int? a = parent[g]; a is int ancestor; a = parent[ancestor])
                {
                    if (groups[ancestor].ChangeIds.Contains(id, StringComparer.Ordinal))
                    {
                        Add(ViolationCodes.Grp5, At(At("/groups", g) + "/changeIds", k), string.Create(CultureInfo.InvariantCulture, $"is also a direct change of the ancestor /groups/{ancestor}."));
                        break;
                    }
                }
            }
        }

        // INV-GRP-6: at least one direct change or one child.
        for (int g = 0; g < n; g++)
        {
            string id = groups[g].Id;
            bool hasChild = Enumerable.Range(0, n).Any(h => h != g && string.Equals(groups[h].ParentId, id, StringComparison.Ordinal));
            if (groups[g].ChangeIds.Count == 0 && !hasChild)
            {
                Add(ViolationCodes.Grp6, At("/groups", g), "has no direct change and no child group.");
            }
        }

        // INV-GRP-7.
        IReadOnlyList<string> ungrouped = _story.UngroupedChangeIds;
        for (int k = 0; k < ungrouped.Count; k++)
        {
            string pointer = At("/ungroupedChangeIds", k);
            if (!_changeIds.Exists(ungrouped[k]))
            {
                Add(ViolationCodes.Grp7, pointer, "names no change.");
            }
            else if (grouped.Contains(ungrouped[k]))
            {
                Add(ViolationCodes.Grp7, pointer, "names a change that is also in a group.");
            }
        }

        // INV-GRP-8.
        var placed = new HashSet<string>(grouped, StringComparer.Ordinal);
        placed.UnionWith(ungrouped);
        for (int i = 0; i < _story.Changes.Count; i++)
        {
            if (!placed.Contains(_story.Changes[i].Id))
            {
                Add(ViolationCodes.Grp8, At("/changes", i), "is in no group and not in ungroupedChangeIds.");
            }
        }
    }

    /// <summary>Marks nodes on a cycle of the functional graph <paramref name="next"/>, and nodes whose chain reaches one.</summary>
    internal static bool[] FindCycles(int?[] next, out bool[] reachesCycle)
    {
        int n = next.Length;
        var onCycle = new bool[n];
        reachesCycle = new bool[n];
        var state = new int[n]; // 0 new, 1 on the current walk, 2 done
        for (int start = 0; start < n; start++)
        {
            if (state[start] != 0)
            {
                continue;
            }

            var path = new List<int>();
            int? node = start;
            while (node is int v && state[v] == 0)
            {
                state[v] = 1;
                path.Add(v);
                node = next[v];
            }

            bool hitsCycle = false;
            if (node is int w)
            {
                if (state[w] == 1)
                {
                    // w is on the current walk: w .. end of path is a cycle.
                    for (int i = path.IndexOf(w); i < path.Count; i++)
                    {
                        onCycle[path[i]] = true;
                    }

                    hitsCycle = true;
                }
                else
                {
                    hitsCycle = reachesCycle[w];
                }
            }

            foreach (int v in path)
            {
                state[v] = 2;
                reachesCycle[v] = hitsCycle;
            }
        }

        return onCycle;
    }

    private void CheckComments()
    {
        IReadOnlyList<Comment> comments = _story.Comments;
        var replyTo = new int?[comments.Count];
        for (int i = 0; i < comments.Count; i++)
        {
            Comment comment = comments[i];
            string at = At("/comments", i);
            if (comment.Anchor?.Source is not null)
            {
                Add(ViolationCodes.Anc4, at + "/anchor/source", "is only allowed on a tour origin or tour step anchor.");
            }

            if (comment.Anchor is not null && GeneralAnchorFails(comment.Anchor, at + "/anchor"))
            {
                Add(ViolationCodes.Lnk4, at + "/anchor", "does not resolve (INV-ANC-1 or INV-ANC-2).");
            }

            var declared = new HashSet<string>(comment.Links, StringComparer.Ordinal);
            for (int j = 0; j < comment.Links.Count; j++)
            {
                if (LinkFailure(comment.Links[j]) is string why)
                {
                    Add(ViolationCodes.Lnk1, At(at + "/links", j), why);
                }
            }

            int position = 0;
            foreach (string link in LinkExtractor.Extract(comment.BodyMarkdown))
            {
                position++;
                if (declared.Contains(link))
                {
                    continue; // checked as a declared link
                }

                Add(ViolationCodes.Lnk2, at + "/bodyMarkdown", string.Create(CultureInfo.InvariantCulture, $"has a link (link {position} of the body) that links does not declare."));
                if (LinkFailure(link) is string why)
                {
                    Add(ViolationCodes.Lnk1, at + "/bodyMarkdown", string.Create(CultureInfo.InvariantCulture, $"link {position} of the body: {why}"));
                }
            }

            // README §9.3 converse: a duplicated inReplyToId is resolved (INV-ID-1 reports it) but not
            // followed, so the comment's reply chain ends here for the cycle check.
            if (comment.InReplyToId is not string parent || _commentIds.IsDuplicated(parent))
            {
                continue;
            }

            if (!_commentIds.TryFirst(parent, out int p))
            {
                Add(ViolationCodes.Lnk3, at + "/inReplyToId", "names no comment.");
            }
            else if (p == i)
            {
                Add(ViolationCodes.Lnk3, at + "/inReplyToId", "names the comment itself.");
            }
            else
            {
                replyTo[i] = p;
            }
        }

        bool[] onCycle = FindCycles(replyTo, out _);
        for (int i = 0; i < comments.Count; i++)
        {
            if (onCycle[i])
            {
                Add(ViolationCodes.Lnk3, At("/comments", i) + "/inReplyToId", "is part of a reply cycle.");
            }
        }
    }

    private void CheckTours()
    {
        for (int t = 0; t < _story.Tours.Count; t++)
        {
            Tour tour = _story.Tours[t];
            string tourAt = At("/tours", t);
            if (tour.GroupId is string tourGroupId && !_groupIds.Exists(tourGroupId))
            {
                Add(ViolationCodes.Tour3, tourAt + "/groupId", "names no group.");
            }

            if (tour.Origin is not null && TourAnchorFails(tour.Origin, tourAt + "/origin"))
            {
                Add(ViolationCodes.Tour4, tourAt + "/origin", "does not resolve (INV-ANC-1 or INV-ANC-2).");
            }

            IReadOnlyList<TourStep> steps = tour.Steps;
            int previousDepth = 0;
            for (int s = 0; s < steps.Count; s++)
            {
                TourStep step = steps[s];
                string at = At(tourAt + "/steps", s);
                if (step.CommentId is string commentId && !_commentIds.Exists(commentId))
                {
                    Add(ViolationCodes.Tour1, at + "/commentId", "names no comment.");
                }

                if (step.GroupId is string groupId && !_groupIds.Exists(groupId))
                {
                    Add(ViolationCodes.Tour1, at + "/groupId", "names no group.");
                }

                if (step.Anchor is not null && TourAnchorFails(step.Anchor, at + "/anchor"))
                {
                    Add(ViolationCodes.Tour1, at + "/anchor", "does not resolve (INV-ANC-1 or INV-ANC-2).");
                }

                int depth = step.Depth ?? 0;
                if (s == 0 && depth != 0)
                {
                    Add(ViolationCodes.Tour2, at + "/depth", "must be 0 or absent on the first step.");
                }
                else if (s > 0 && depth > previousDepth + 1)
                {
                    Add(ViolationCodes.Tour2, at + "/depth", string.Create(CultureInfo.InvariantCulture, $"is {depth}, more than one level deeper than the previous step ({previousDepth})."));
                }

                previousDepth = depth;
            }
        }
    }

    /// <summary>
    /// Anchor resolution for a tour origin or step anchor (INV-ANC-1, INV-ANC-2 with context files).
    /// Without <c>source</c>, a path in the diff on that side resolves as for any anchor; otherwise it
    /// is a context file of the PR's repository at prRef.headSha. With <c>source</c> it resolves only
    /// as a context file of that repository and commit. A context-file anchor must be on the head side
    /// and must have startLine and endLine; the lines are checked against the cached text.
    /// Reports at <paramref name="pointer"/>. Returns true on any failure.
    /// </summary>
    private bool TourAnchorFails(Anchor anchor, string pointer)
    {
        if (anchor.Source is null && (anchor.Side == Side.Base ? _basePaths : _headPaths).Contains(anchor.Path))
        {
            return GeneralAnchorFails(anchor, pointer);
        }

        bool failed = false;
        if (IsInverted(anchor))
        {
            failed = true;
            Add(ViolationCodes.Anc1, pointer, "has startLine greater than endLine.");
        }

        if (anchor.Side != Side.Head)
        {
            Add(ViolationCodes.Anc2, pointer, anchor.Source is null
                ? "path is not the base-side path of any file entry in the diff, and a context-file anchor must have side head."
                : "is a context-file anchor with a source, which must have side head.");
            return true;
        }

        string owner = anchor.Source?.Owner ?? _story.PrRef.Owner;
        string repo = anchor.Source?.Repo ?? _story.PrRef.Repo;
        string sha = anchor.Source?.Sha ?? _story.PrRef.HeadSha;
        if (ContextLineCount(owner, repo, sha, anchor.Path) is not long lines)
        {
            Add(ViolationCodes.Anc2, pointer, anchor.Source is null
                ? "path is not a head-side file entry of the diff and is not a cached context file."
                : "path is not a cached context file of its source repository and commit.");
            return true;
        }

        if (anchor.StartLine is null)
        {
            Add(ViolationCodes.Anc2, pointer, "is a context-file anchor and must have startLine and endLine.");
            return true;
        }

        if (!failed && anchor.EndLine is int endLine && endLine > lines)
        {
            Add(ViolationCodes.Anc2, pointer, string.Create(CultureInfo.InvariantCulture, $"ends at line {endLine}, after the last line ({lines}) of the context file."));
            return true;
        }

        return failed;
    }

    private long? ContextLineCount(string owner, string repo, string sha, string path)
    {
        if (_contextFiles is null)
        {
            return null;
        }

        var key = (owner, repo, sha, path);
        if (!_contextLineCounts.TryGetValue(key, out long? count))
        {
            byte[]? content = _contextFiles(owner, repo, sha, path);
            count = content is null ? null : DocumentStages.LineCount(content);
            _contextLineCounts[key] = count;
        }

        return count;
    }

    /// <summary>
    /// INV-ANC-1 and INV-ANC-2 for a comment or tour-step anchor. Reports at <paramref name="pointer"/>
    /// when it is not null (a link reports INV-LNK-1 only, so it passes null). Returns true on any failure.
    /// </summary>
    private bool GeneralAnchorFails(Anchor anchor, string? pointer)
    {
        bool failed = false;
        bool inverted = IsInverted(anchor);
        if (inverted)
        {
            failed = true;
            if (pointer is not null)
            {
                Add(ViolationCodes.Anc1, pointer, "has startLine greater than endLine.");
            }
        }

        HashSet<string> paths = anchor.Side == Side.Base ? _basePaths : _headPaths;
        if (!paths.Contains(anchor.Path))
        {
            if (pointer is not null)
            {
                Add(ViolationCodes.Anc2, pointer, $"path is not the {SideName(anchor.Side)}-side path of any file entry in the diff.");
            }

            return true;
        }

        if (!inverted && anchor.EndLine is int endLine && LineCount(anchor.Side, anchor.Path) is long lines && endLine > lines)
        {
            if (pointer is not null)
            {
                Add(ViolationCodes.Anc2, pointer, string.Create(CultureInfo.InvariantCulture, $"ends at line {endLine}, after the last line ({lines}) of the file on the {SideName(anchor.Side)} side."));
            }

            return true;
        }

        return failed;
    }

    // Why a link fails INV-LNK-1, or null when it parses and resolves.
    private string? LinkFailure(string text)
    {
        if (!Link.TryParse(text, out Link? link, out _))
        {
            return "does not parse as a pr://, comment:// or group:// link (README §7.1, §7.2).";
        }

        switch (link)
        {
            case CommentLink comment:
                return _commentIds.Exists(comment.CommentId) ? null : "is a comment:// link to no comment.";
            case GroupLink group:
                return _groupIds.Exists(group.GroupId) ? null : "is a group:// link to no group.";
            case PrLink pr:
                PrRef prRef = _story.PrRef;
                if (!string.Equals(pr.Owner, prRef.Owner, StringComparison.Ordinal) || !string.Equals(pr.Repo, prRef.Repo, StringComparison.Ordinal) ||
                    pr.Number != prRef.Number || !string.Equals(pr.HeadSha, prRef.HeadSha, StringComparison.Ordinal))
                {
                    return "is a pr:// link to another PR or head (cross-PR links are not allowed in v1).";
                }

                return GeneralAnchorFails(pr.Anchor, pointer: null) ? "is a pr:// link whose anchor does not resolve (INV-ANC-1 or INV-ANC-2 conditions)." : null;
            default:
                return "is not a known link kind.";
        }
    }

    private long? LineCount(Side side, string path)
    {
        if (_files is null)
        {
            return null;
        }

        if (!_lineCounts.TryGetValue((side, path), out long? count))
        {
            byte[]? content = _files(side, path);
            count = content is null ? null : DocumentStages.LineCount(content);
            _lineCounts[(side, path)] = count;
        }

        return count;
    }

    private static bool IsInverted(Anchor anchor) =>
        anchor.StartLine is int start && anchor.EndLine is int end && start > end;

    internal static string SideName(Side side) => side == Side.Base ? "base" : "head";

    /// <summary>A diff unit as a dictionary key: a line unit or a file unit.</summary>
    private readonly record struct UnitKey(string Ref, Side Side, int Line, bool IsFile)
    {
        public static UnitKey ForLine(string hunkRef, Side side, int line) => new(hunkRef, side, line, false);

        public static UnitKey ForFile(string fileRef) => new(fileRef, Side.Base, 0, true);

        public override string ToString() => IsFile
            ? $"file unit {Ref}"
            : string.Create(CultureInfo.InvariantCulture, $"line unit ({Ref}, {SideName(Side)}, {Line})");
    }
}

/// <summary>First index and duplicate set of the ids in one collection.</summary>
internal sealed class IdIndex
{
    private readonly Dictionary<string, List<int>> _indexes = new(StringComparer.Ordinal);

    public IdIndex(IEnumerable<string> ids)
    {
        int i = 0;
        foreach (string id in ids)
        {
            if (!_indexes.TryGetValue(id, out List<int>? list))
            {
                _indexes[id] = list = [];
            }

            list.Add(i++);
        }
    }

    public bool Exists(string id) => _indexes.ContainsKey(id);

    public bool IsDuplicated(string id) => _indexes.TryGetValue(id, out List<int>? list) && list.Count > 1;

    public bool TryFirst(string id, out int index)
    {
        if (_indexes.TryGetValue(id, out List<int>? list))
        {
            index = list[0];
            return true;
        }

        index = -1;
        return false;
    }
}
