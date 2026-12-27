using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrTooling.Core.Model;

// C# mirror of docs/schema/prstory.v1.schema.json. Properties are declared in schema order, which is
// the order the canonical writer emits (PrToolJson). Shape rules the schema owns (patterns, ranges,
// dependentRequired, the per-kind producer fields) are checked by the validator's schema step, not
// by these types. The types do enforce what C# needs to be safe: required members, non-null values
// and list elements, string enums with exactly the schema values, one variant per tour step, and no
// unknown or duplicate properties.

/// <summary>Root of a PrStory v1 document.</summary>
public sealed record PrStory : IJsonOnDeserialized
{
    /// <summary>Optional editor pointer to the schema. Ignored by the validator.</summary>
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }

    public required string SchemaVersion { get; init; }

    public required PrRef PrRef { get; init; }

    public required string DiffFingerprint { get; init; }

    public required Producer Producer { get; init; }

    public DateTimeOffset? GeneratedAt { get; init; }

    public required IReadOnlyList<Change> Changes { get; init; }

    public required IReadOnlyList<Group> Groups { get; init; }

    public required IReadOnlyList<string> UngroupedChangeIds { get; init; }

    public required IReadOnlyList<Comment> Comments { get; init; }

    public required IReadOnlyList<Tour> Tours { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        DocumentGuard.NoNullElements(Changes, "changes");
        DocumentGuard.NoNullElements(Groups, "groups");
        DocumentGuard.NoNullElements(UngroupedChangeIds, "ungroupedChangeIds");
        DocumentGuard.NoNullElements(Comments, "comments");
        DocumentGuard.NoNullElements(Tours, "tours");
    }
}

/// <summary>Schema <c>$defs/prRef</c>. <see cref="BaseSha"/> is the merge base, not the base branch tip.</summary>
public sealed record PrRef
{
    public required string Owner { get; init; }

    public required string Repo { get; init; }

    public required int Number { get; init; }

    public required string BaseSha { get; init; }

    public required string HeadSha { get; init; }
}

/// <summary>
/// Schema <c>$defs/anchor</c>: a location in the PR, relative to the document's prRef. Without
/// lines it addresses the whole file. Lines are 1-based and inclusive. Textual form: <c>pr://</c>
/// (<see cref="Links.PrLink"/>); <see cref="Symbol"/> is not part of the URI.
/// </summary>
public sealed record Anchor
{
    public required string Path { get; init; }

    public required Side Side { get; init; }

    public int? StartLine { get; init; }

    public int? EndLine { get; init; }

    public string? Symbol { get; init; }

    /// <summary>Schema 1.2: a file in another repository at a pinned commit. Only a tour origin or step anchor may carry it (INV-ANC-4).</summary>
    public AnchorSource? Source { get; init; }
}

/// <summary>Schema <c>$defs/anchorSource</c>: the repository and commit an anchor's path is read from.</summary>
public sealed record AnchorSource
{
    public required string Owner { get; init; }

    public required string Repo { get; init; }

    public required string Sha { get; init; }
}

/// <summary>Schema <c>$defs/lineRange</c>: an inclusive line range on one side.</summary>
public sealed record LineRange
{
    public required Side Side { get; init; }

    public required int StartLine { get; init; }

    public required int EndLine { get; init; }
}

/// <summary>Schema <c>$defs/change</c>: one atomic unit of change.</summary>
public sealed record Change : IJsonOnDeserialized
{
    public required string Id { get; init; }

    /// <summary><c>h1-</c> addresses a hunk, <c>f1-</c> a file unit (README §4).</summary>
    public required string HunkRef { get; init; }

    /// <summary>Absent means every changed line of the hunk (README §5).</summary>
    public IReadOnlyList<LineRange>? Selection { get; init; }

    public required ChangeKind Kind { get; init; }

    /// <summary>Absent means unclassified, which consumers treat as significant.</summary>
    public ChangeClass? Class { get; init; }

    /// <summary>Schema <c>$defs/tag</c> values: an enum value or an <c>x-</c> experimental tag.</summary>
    public required IReadOnlyList<string> Tags { get; init; }

    public string? Reason { get; init; }

    public required Anchor Anchor { get; init; }

    public string? MoveCounterpartId { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Selection is not null)
        {
            DocumentGuard.NoNullElements(Selection, "selection");
        }

        DocumentGuard.NoNullElements(Tags, "tags");
    }
}

/// <summary>Schema <c>$defs/group</c>: a chapter. Hierarchical through <see cref="ParentId"/>.</summary>
public sealed record Group : IJsonOnDeserialized
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public string? Summary { get; init; }

    public string? Rationale { get; init; }

    public required int Order { get; init; }

    /// <summary>Absent means a top-level group.</summary>
    public string? ParentId { get; init; }

    public required IReadOnlyList<string> ChangeIds { get; init; }

    void IJsonOnDeserialized.OnDeserialized() => DocumentGuard.NoNullElements(ChangeIds, "changeIds");
}

/// <summary>Schema <c>$defs/actor</c>. The name is a login or tool name, never an email address.</summary>
public sealed record Actor
{
    public required ActorKind Kind { get; init; }

    public required string Name { get; init; }
}

/// <summary>Schema <c>$defs/comment</c>.</summary>
public sealed record Comment : IJsonOnDeserialized
{
    public required string Id { get; init; }

    public required Actor Author { get; init; }

    public required string BodyMarkdown { get; init; }

    public Anchor? Anchor { get; init; }

    /// <summary>Declared links (schema <c>$defs/link</c>). Every link in the body must be listed (INV-LNK-2).</summary>
    public required IReadOnlyList<string> Links { get; init; }

    public string? InReplyToId { get; init; }

    public DateTimeOffset? CreatedAt { get; init; }

    void IJsonOnDeserialized.OnDeserialized() => DocumentGuard.NoNullElements(Links, "links");
}

/// <summary>
/// Schema <c>$defs/tourStep</c>: exactly one of <see cref="CommentId"/>, <see cref="GroupId"/> or
/// <see cref="Anchor"/> (the schema's <c>oneOf</c>). Reading a step with none or several throws.
/// </summary>
public sealed record TourStep : IJsonOnDeserialized
{
    public string? CommentId { get; init; }

    public string? GroupId { get; init; }

    public Anchor? Anchor { get; init; }

    /// <summary>Schema 1.2: the stack level of this stop, 0 to 32; absent means 0 (INV-TOUR-2).</summary>
    public int? Depth { get; init; }

    /// <summary>Schema 1.2: markdown text for this stop.</summary>
    public string? Note { get; init; }

    public static TourStep ForComment(string commentId) => new() { CommentId = commentId };

    public static TourStep ForGroup(string groupId) => new() { GroupId = groupId };

    public static TourStep ForAnchor(Anchor anchor) => new() { Anchor = anchor };

    void IJsonOnDeserialized.OnDeserialized()
    {
        int set = (CommentId is null ? 0 : 1) + (GroupId is null ? 0 : 1) + (Anchor is null ? 0 : 1);
        if (set != 1)
        {
            throw new JsonException("A tour step must have exactly one of commentId, groupId or anchor.");
        }
    }
}

/// <summary>Schema <c>$defs/tour</c>.</summary>
public sealed record Tour : IJsonOnDeserialized
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    /// <summary>Schema 1.2: what the trail shows (markdown).</summary>
    public string? Summary { get; init; }

    /// <summary>Schema 1.2: the story group this trail shows under (INV-TOUR-3).</summary>
    public string? GroupId { get; init; }

    /// <summary>Schema 1.2: where the reader starts and returns to (INV-TOUR-4).</summary>
    public Anchor? Origin { get; init; }

    public required IReadOnlyList<TourStep> Steps { get; init; }

    void IJsonOnDeserialized.OnDeserialized() => DocumentGuard.NoNullElements(Steps, "steps");
}

/// <summary>
/// Schema <c>$defs/producer</c>. <see cref="RedactionPolicyVersion"/> records the policy version
/// applied to every model input (optional since schema 1.1; the schema enforces the per-kind
/// requirements).
/// </summary>
public sealed record Producer
{
    public required ProducerKind Kind { get; init; }

    public string? Model { get; init; }

    public string? PromptVersion { get; init; }

    public string? ToolVersion { get; init; }

    public string? RedactionPolicyVersion { get; init; }
}
