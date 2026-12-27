namespace PrTooling.Core.Validation;

/// <summary>
/// One validator finding (README §9.4): a stable <see cref="Code"/>, the RFC 6901 <see cref="Pointer"/>
/// of the offending node (<c>""</c> for the document as a whole, malformed input and uncovered diff
/// units), and a <see cref="Message"/>. Messages name positions, refs, counts and schema names; they
/// never quote document string values or diff and file content.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "RFC 6901 JSON Pointer; README §9.4 names the field pointer.")]
public sealed record Violation(string Code, string Pointer, string Message)
{
    /// <summary>The deterministic order of README §9.4: by code, then pointer, then message (ordinal).</summary>
    public static IComparer<Violation> Order { get; } = Comparer<Violation>.Create((a, b) =>
    {
        int c = string.CompareOrdinal(a.Code, b.Code);
        if (c == 0)
        {
            c = string.CompareOrdinal(a.Pointer, b.Pointer);
        }

        return c != 0 ? c : string.CompareOrdinal(a.Message, b.Message);
    });

    /// <summary>The CLI line form, <c>code pointer message</c>; an empty pointer prints as <c>""</c>.</summary>
    public override string ToString() => $"{Code} {(Pointer.Length == 0 ? "\"\"" : Pointer)} {Message}";
}

/// <summary>The codes the validator reports (README §1, §3, §5, §6, §7.3, §8). INV-RS-4 is a consumer rule and is never reported.</summary>
public static class ViolationCodes
{
    public const string Schema = "INV-SCHEMA";
    public const string Ver1 = "INV-VER-1";
    public const string Diff1 = "INV-DIFF-1";
    public const string Diff2 = "INV-DIFF-2";
    public const string Diff3 = "INV-DIFF-3";
    public const string Id1 = "INV-ID-1";
    public const string Cov1 = "INV-COV-1";
    public const string Cov2 = "INV-COV-2";
    public const string Cov3 = "INV-COV-3";
    public const string Cov4 = "INV-COV-4";
    public const string Cov5 = "INV-COV-5";
    public const string Cov6 = "INV-COV-6";
    public const string Cov7 = "INV-COV-7";
    public const string Anc1 = "INV-ANC-1";
    public const string Anc2 = "INV-ANC-2";
    public const string Anc3 = "INV-ANC-3";
    public const string Anc4 = "INV-ANC-4";
    public const string Kind1 = "INV-KIND-1";
    public const string Kind2 = "INV-KIND-2";
    public const string Kind3 = "INV-KIND-3";
    public const string Grp1 = "INV-GRP-1";
    public const string Grp2 = "INV-GRP-2";
    public const string Grp3 = "INV-GRP-3";
    public const string Grp4 = "INV-GRP-4";
    public const string Grp5 = "INV-GRP-5";
    public const string Grp6 = "INV-GRP-6";
    public const string Grp7 = "INV-GRP-7";
    public const string Grp8 = "INV-GRP-8";
    public const string Lnk1 = "INV-LNK-1";
    public const string Lnk2 = "INV-LNK-2";
    public const string Lnk3 = "INV-LNK-3";
    public const string Lnk4 = "INV-LNK-4";
    public const string Tour1 = "INV-TOUR-1";
    public const string Tour2 = "INV-TOUR-2";
    public const string Tour3 = "INV-TOUR-3";
    public const string Tour4 = "INV-TOUR-4";
    public const string Rs1 = "INV-RS-1";
    public const string Rs2 = "INV-RS-2";
    public const string Rs3 = "INV-RS-3";
}

/// <summary>
/// What a validation found. <see cref="IsValid"/> holds when there are no violations (README §9.4;
/// v1 has no warnings). <see cref="SnapshotBindingChecked"/> says whether INV-DIFF-3 ran: it runs
/// only when the caller supplied the snapshot manifest's prRef, and the result says so (README §3).
/// </summary>
public sealed class ValidationResult
{
    internal ValidationResult(IEnumerable<Violation> violations, bool snapshotBindingChecked)
    {
        var list = violations.ToList();
        list.Sort(Violation.Order);
        Violations = list;
        SnapshotBindingChecked = snapshotBindingChecked;
    }

    /// <summary>Violations in README §9.4 order.</summary>
    public IReadOnlyList<Violation> Violations { get; }

    public bool IsValid => Violations.Count == 0;

    /// <summary>True when INV-DIFF-3 was evaluated (a snapshot prRef was supplied and the run reached stage 3).</summary>
    public bool SnapshotBindingChecked { get; }
}

/// <summary>
/// The file-content lookup of README §9.1: the stored bytes of <paramref name="path"/> on
/// <paramref name="side"/>, or null when the content is unknown (the line-count check is then
/// skipped for that file). The validator only asks for paths that name a file entry of the diff on
/// that side, so every path it passes satisfies <see cref="Model.RepoPath.IsValid"/>.
/// </summary>
public delegate byte[]? FileContentLookup(Model.Side side, string path);
