namespace PrTooling.Redaction;

/// <summary>
/// One redaction (or, when <see cref="Redacted"/> is false, one flag-only detection) in a text
/// (redaction-spec §4 step 6, §7). It never carries the value, a prefix, a suffix, a length or a
/// hash of the value: only where it was, what it looked like and its placeholder id.
/// </summary>
/// <param name="Path">Repository-relative path, from the context or the diff headers; null if unknown.</param>
/// <param name="Side">Side of the line, from the context or the diff line prefix; null if unknown.</param>
/// <param name="Line">1-based line number in the input text (the same in the output: lines are preserved).</param>
/// <param name="StartCol">1-based start column in the redacted line, inclusive (UTF-16 code units, diff prefix included).</param>
/// <param name="EndCol">1-based end column in the redacted line, exclusive.</param>
/// <param name="Category">Upper snake case category (<see cref="RedactionCategories"/>).</param>
/// <param name="Severity">Severity of the merged span.</param>
/// <param name="DetectorId">Stable id of the detector that won the merge.</param>
/// <param name="PlaceholderId">The 8 hex character HMAC id that appears in the placeholder.</param>
/// <param name="Redacted">False for flag-only records (<c>KNOWN_PUBLIC</c>), whose value stays in the text.</param>
/// <param name="FileLine">For diff hunk body lines: the line number on <paramref name="Side"/>. For other inputs: equal to <paramref name="Line"/>. Null for diff header lines.</param>
/// <param name="Change">For diff hunk body lines and hunk headers: added, removed or context. Null otherwise.</param>
public sealed record RedactionRecord(
    string? Path,
    DiffSide? Side,
    int Line,
    int StartCol,
    int EndCol,
    string Category,
    Severity Severity,
    string DetectorId,
    string PlaceholderId,
    bool Redacted,
    int? FileLine,
    DiffChange? Change);
