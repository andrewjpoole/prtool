namespace PrTooling.Core.Diff;

/// <summary>
/// Which side of the diff a line belongs to (docs/schema/README.md §2): <see cref="Base"/> is the
/// old side, <see cref="Head"/> the new side. Defined here so the diff model stands alone; the
/// PrStory types (WI-03) map their schema <c>side</c> value onto it.
/// </summary>
public enum DiffSide
{
    Base,
    Head,
}

/// <summary>
/// File entry status (README §4, <c>f1-</c> ref). The declaration order is the precedence order:
/// the first status that applies wins.
/// </summary>
public enum DiffFileStatus
{
    Binary,
    Added,
    Deleted,
    Renamed,
    Copied,
    ModeChanged,
    Modified,
}

/// <summary>The kind of one hunk body line, from its first character (README §3).</summary>
public enum DiffLineKind
{
    /// <summary><c>' '</c>: present on both sides, not a diff unit.</summary>
    Context,

    /// <summary><c>'-'</c>: a base-side line unit.</summary>
    Deleted,

    /// <summary><c>'+'</c>: a head-side line unit.</summary>
    Added,

    /// <summary><c>'\'</c>: the "No newline at end of file" marker. No line number, not a unit.</summary>
    NoNewlineMarker,
}

/// <summary>
/// One hunk body line. Content-blind by design: the model holds the line's kind and numbers, never
/// its text (README §4, redaction-spec §1.4). <see cref="DiffLineNumber"/> is the 1-based line of
/// the raw diff text, so a caller holding the diff bytes can find the text itself.
/// </summary>
/// <param name="Kind">Line kind.</param>
/// <param name="BaseLine">Base-side line number, for context and deleted lines.</param>
/// <param name="HeadLine">Head-side line number, for context and added lines.</param>
/// <param name="DiffLineNumber">1-based line number in the raw diff.</param>
public readonly record struct DiffLine(DiffLineKind Kind, int? BaseLine, int? HeadLine, int DiffLineNumber);

/// <summary>A line unit <c>(hunkRef, side, line)</c> (README §3).</summary>
public readonly record struct LineUnit(string HunkRef, DiffSide Side, int Line);

/// <summary>A file unit <c>(fileRef)</c>: one per file entry with zero line units (README §3).</summary>
public readonly record struct FileUnit(string FileRef);

/// <summary>One <c>@@ -oS,oC +nS,nC @@</c> hunk. An omitted count is stored as 1.</summary>
public sealed record DiffHunk(
    string Ref,
    int OldStart,
    int OldCount,
    int NewStart,
    int NewCount,
    int DiffLineNumber,
    IReadOnlyList<DiffLine> Lines)
{
    /// <summary>
    /// The hunk span on <paramref name="side"/>: <c>[oS, oS + oC - 1]</c> or <c>[nS, nS + nC - 1]</c>.
    /// Returns false when the span is empty (count 0).
    /// </summary>
    public bool TryGetSpan(DiffSide side, out int startLine, out int endLine)
    {
        (int start, int count) = side == DiffSide.Base ? (OldStart, OldCount) : (NewStart, NewCount);
        startLine = start;
        endLine = start + count - 1;
        return count > 0;
    }
}

/// <summary>
/// One file entry, starting at a <c>diff --git</c> line. <see cref="OldPath"/> is <c>/dev/null</c>
/// for an added file and <see cref="NewPath"/> is <c>/dev/null</c> for a deleted one.
/// </summary>
/// <param name="FileRef">The entry's <c>f1-</c> ref. It names a diff unit only when <see cref="HasFileUnit"/>.</param>
/// <param name="OldPath">Base-side path.</param>
/// <param name="NewPath">Head-side path.</param>
/// <param name="Status">Status per README §4 precedence.</param>
/// <param name="DiffLineNumber">1-based line of the entry's <c>diff --git</c> line.</param>
/// <param name="Hunks">Hunks in diff order.</param>
public sealed record DiffFileEntry(
    string FileRef,
    string OldPath,
    string NewPath,
    DiffFileStatus Status,
    int DiffLineNumber,
    IReadOnlyList<DiffHunk> Hunks)
{
    /// <summary>Number of <c>'-'</c> and <c>'+'</c> lines over all hunks.</summary>
    public int LineUnitCount { get; } = Hunks.Sum(h => h.Lines.Count(l => l.Kind is DiffLineKind.Added or DiffLineKind.Deleted));

    /// <summary>True when the entry has zero line units, so it is covered as one file unit (README §3).</summary>
    public bool HasFileUnit => LineUnitCount == 0;
}

/// <summary>
/// An <c>INV-DIFF-2</c> parse error. Messages never quote diff content (README §4 design
/// constraint): they name the 1-based diff line and what was wrong with its structure.
/// </summary>
public sealed record DiffError(string Code, int DiffLineNumber, string Message);
