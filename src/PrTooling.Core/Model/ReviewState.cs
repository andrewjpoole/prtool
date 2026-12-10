using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace PrTooling.Core.Model;

// C# mirror of docs/schema/reviewstate.v1.schema.json, in schema property order.

/// <summary>
/// Root of a ReviewState v1 document: one reviewer's progress at exactly one head SHA
/// (<c>prRef.headSha</c>, INV-RS-4).
/// </summary>
public sealed record ReviewState : IJsonOnDeserialized
{
    [JsonPropertyName("$schema")]
    public string? Schema { get; init; }

    public required string SchemaVersion { get; init; }

    public required PrRef PrRef { get; init; }

    public required Actor Reviewer { get; init; }

    /// <summary>Serialised <c>Map&lt;(path, side), IntervalSet&gt;</c>.</summary>
    public required IReadOnlyList<FileIntervals> ReviewedRanges { get; init; }

    public string? Notes { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }

    void IJsonOnDeserialized.OnDeserialized() => DocumentGuard.NoNullElements(ReviewedRanges, "reviewedRanges");
}

/// <summary>
/// ReviewState schema <c>$defs/fileIntervals</c>. <see cref="Intervals"/> is kept exactly as
/// written, so the validator can report INV-RS-1. Use
/// <see cref="Core.Intervals.IntervalSet.TryFromNormalised"/> to get the set.
/// </summary>
public sealed record FileIntervals : IJsonOnDeserialized
{
    public required string Path { get; init; }

    public required Side Side { get; init; }

    public required IReadOnlyList<Interval> Intervals { get; init; }

    void IJsonOnDeserialized.OnDeserialized() => DocumentGuard.NoNullElements(Intervals, "intervals");
}

/// <summary>ReviewState schema <c>$defs/interval</c>: an inclusive, 1-based line interval.</summary>
public sealed record Interval
{
    public Interval()
    {
    }

    [SetsRequiredMembers]
    public Interval(int startLine, int endLine)
    {
        StartLine = startLine;
        EndLine = endLine;
    }

    public required int StartLine { get; init; }

    public required int EndLine { get; init; }

    public override string ToString() => $"{StartLine}-{EndLine}";
}
