using CsCheck;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests;

/// <summary>CsCheck generators for synthetic documents, anchors and links. No real data.</summary>
internal static class Generators
{
    // Atoms, not chars, so surrogate pairs stay whole. Covers unreserved, reserved and non-ASCII text.
    private static readonly string[] PathAtoms =
    [
        "a", "Z", "0", "9", "-", ".", "_", "~", " ", "%", "#", "?", "@", "+", "&", "=", ":", ";", ",", "!",
        "(", ")", "[", "]", "'", "\"", "é", "中", "😀", "src", "Widget.cs",
    ];

    // Text atoms include everything JSON must escape and the characters a relaxed encoder keeps.
    private static readonly string[] TextAtoms =
    [
        "a", "Z", " ", "\"", "\\", "\n", "\r", "\t", "\u0001", "\u001f", "\u007f", "é", "中", "😀", "<", ">", "&",
        "'", "+", "`", "\u2028", "/", "pr://x", "word",
    ];

    public static readonly Gen<string> PathSegment =
        Gen.OneOf(PathAtoms).Array[1, 6].Select(a => string.Concat(a)).Where(s => s is not ("." or ".."));

    public static readonly Gen<string> RepoPathGen =
        PathSegment.Array[1, 4].Select(s => string.Join('/', s)).Where(RepoPath.IsValid);

    public static readonly Gen<Side> SideGen = Gen.OneOf(Side.Base, Side.Head);

    public static readonly Gen<(int? Start, int? End)> LinesGen =
        Gen.Bool.SelectMany(hasLines => hasLines
            ? Gen.Select(Gen.Int[1, 1_000_000], Gen.Int[0, 500], (s, len) => ((int?)s, (int?)(s + len)))
            : Gen.Const(((int?)null, (int?)null)));

    public static readonly Gen<string> Text = Gen.OneOf(TextAtoms).Array[1, 8].Select(a => string.Concat(a));

    public static readonly Gen<string?> OptionalText = Gen.Bool.SelectMany(b => b ? Text.Select(t => (string?)t) : Gen.Const((string?)null));

    public static readonly Gen<Anchor> AnchorGen =
        Gen.Select(RepoPathGen, SideGen, LinesGen, OptionalText, (path, side, lines, symbol) => new Anchor
        {
            Path = path,
            Side = side,
            StartLine = lines.Start,
            EndLine = lines.End,
            Symbol = symbol,
        });

    public static readonly Gen<string> Owner =
        Gen.Select(Gen.Char["abcXYZ019"], Gen.Char["abcXYZ019-"].Array[0, 38], (first, rest) => first + new string(rest));

    public static readonly Gen<string> Repo = Gen.Char["abcXYZ019._-"].Array[1, 100].Select(c => new string(c));

    public static readonly Gen<string> Sha = Gen.Char["0123456789abcdef"].Array[40].Select(c => new string(c));

    public static readonly Gen<PrRef> PrRefGen =
        Gen.Select(Owner, Repo, Gen.Int[1, int.MaxValue], Sha, Sha, (owner, repo, number, baseSha, headSha) => new PrRef
        {
            Owner = owner,
            Repo = repo,
            Number = number,
            BaseSha = baseSha,
            HeadSha = headSha,
        });

    public static readonly Gen<string> Id =
        Gen.Select(Gen.Char["abcXYZ"], Gen.Char["abcXYZ019_-"].Array[0, 10], (first, rest) => first + new string(rest));

    public static readonly Gen<DateTimeOffset> Timestamp =
        Gen.Select(
            Gen.Long[new DateTime(1970, 1, 1).Ticks, new DateTime(2100, 1, 1).Ticks],
            Gen.Int[-14 * 60, 14 * 60],
            (ticks, offsetMinutes) => new DateTimeOffset(ticks, TimeSpan.FromMinutes(offsetMinutes)));

    public static readonly Gen<DateTimeOffset?> OptionalTimestamp =
        Gen.Bool.SelectMany(b => b ? Timestamp.Select(t => (DateTimeOffset?)t) : Gen.Const((DateTimeOffset?)null));

    public static readonly Gen<Actor> ActorGen =
        Gen.Select(Gen.OneOf(ActorKind.Human, ActorKind.Agent), Id, (kind, name) => new Actor { Kind = kind, Name = name });

    public static readonly Gen<LineRange> LineRangeGen =
        Gen.Select(SideGen, Gen.Int[1, 10_000], Gen.Int[0, 50], (side, s, len) => new LineRange { Side = side, StartLine = s, EndLine = s + len });

    public static readonly Gen<Change> ChangeGen =
        Gen.Select(
            Id,
            Gen.Select(Gen.OneOf("h1-", "f1-"), Gen.Char["0123456789abcdef"].Array[16], (prefix, hex) => prefix + new string(hex)),
            Gen.Bool.SelectMany(b => b ? LineRangeGen.Array[1, 3].Select(a => (IReadOnlyList<LineRange>?)a) : Gen.Const((IReadOnlyList<LineRange>?)null)),
            Gen.Enum<ChangeKind>(),
            Gen.Int[-1, 2].Select(i => i < 0 ? (ChangeClass?)null : (ChangeClass)i),
            Gen.OneOf("rename", "docs", "x-experimental-tag").Array[0, 3].Select(a => (IReadOnlyList<string>)a.Distinct().ToArray()),
            Gen.Select(OptionalText, AnchorGen, Gen.Bool.SelectMany(b => b ? Id.Select(i => (string?)i) : Gen.Const((string?)null)), (r, a, m) => (r, a, m)),
            (id, hunkRef, selection, kind, cls, tags, rest) => new Change
            {
                Id = id,
                HunkRef = hunkRef,
                Selection = selection,
                Kind = kind,
                Class = cls,
                Tags = tags,
                Reason = rest.r,
                Anchor = rest.a,
                MoveCounterpartId = rest.m,
            });

    public static readonly Gen<Group> GroupGen =
        Gen.Select(Id, Text, OptionalText, OptionalText, Gen.Int[0, 100], Gen.Bool.SelectMany(b => b ? Id.Select(i => (string?)i) : Gen.Const((string?)null)), Id.Array[0, 4],
            (id, title, summary, rationale, order, parent, changeIds) => new Group
            {
                Id = id,
                Title = title,
                Summary = summary,
                Rationale = rationale,
                Order = order,
                ParentId = parent,
                ChangeIds = changeIds,
            });

    public static readonly Gen<Comment> CommentGen =
        Gen.Select(Id, ActorGen, Text, Gen.Bool.SelectMany(b => b ? AnchorGen.Select(a => (Anchor?)a) : Gen.Const((Anchor?)null)), Text.Array[0, 3], OptionalTimestamp,
            (id, author, body, anchor, links, createdAt) => new Comment
            {
                Id = id,
                Author = author,
                BodyMarkdown = body,
                Anchor = anchor,
                Links = links,
                CreatedAt = createdAt,
            });

    public static readonly Gen<TourStep> TourStepGen =
        Gen.OneOf(Id.Select(TourStep.ForComment), Id.Select(TourStep.ForGroup), AnchorGen.Select(TourStep.ForAnchor));

    public static readonly Gen<Tour> TourGen =
        Gen.Select(Id, Text, TourStepGen.Array[1, 4], (id, title, steps) => new Tour { Id = id, Title = title, Steps = steps });

    public static readonly Gen<Producer> ProducerGen =
        Gen.Select(Gen.Enum<ProducerKind>(), OptionalText, OptionalText, OptionalText, OptionalText,
            (kind, model, prompt, tool, policy) => new Producer
            {
                Kind = kind,
                Model = model,
                PromptVersion = prompt,
                ToolVersion = tool,
                RedactionPolicyVersion = policy,
            });

    public static readonly Gen<PrStory> PrStoryGen =
        Gen.Select(
            Gen.Select(PrRefGen, ProducerGen, OptionalTimestamp, Gen.Bool, (r, p, t, s) => (r, p, t, s)),
            ChangeGen.Array[0, 4],
            GroupGen.Array[0, 3],
            Id.Array[0, 3],
            CommentGen.Array[0, 3],
            TourGen.Array[0, 2],
            (head, changes, groups, ungrouped, comments, tours) => new PrStory
            {
                Schema = head.s ? "../prstory.v1.schema.json" : null,
                SchemaVersion = "1.0",
                PrRef = head.r,
                DiffFingerprint = "dfp1-" + new string('a', 64),
                Producer = head.p,
                GeneratedAt = head.t,
                Changes = changes,
                Groups = groups,
                UngroupedChangeIds = ungrouped,
                Comments = comments,
                Tours = tours,
            });

    public static readonly Gen<ReviewState> ReviewStateGen =
        Gen.Select(
            PrRefGen,
            ActorGen,
            Gen.Select(RepoPathGen, SideGen, Gen.Select(Gen.Int[1, 500], Gen.Int[0, 20], (s, l) => new Interval(s, s + l)).Array[1, 5],
                (path, side, intervals) => new FileIntervals { Path = path, Side = side, Intervals = intervals }).Array[0, 3],
            OptionalText,
            Timestamp,
            (prRef, reviewer, ranges, notes, updatedAt) => new ReviewState
            {
                SchemaVersion = "1.0",
                PrRef = prRef,
                Reviewer = reviewer,
                ReviewedRanges = ranges,
                Notes = notes,
                UpdatedAt = updatedAt,
            });
}
