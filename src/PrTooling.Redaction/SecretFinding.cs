namespace PrTooling.Redaction;

/// <summary>
/// One entry of <c>security-findings.json</c> (redaction-spec §6). There is no value field, ever.
/// </summary>
/// <param name="Id">Finding id, for example <c>F-0001</c>.</param>
/// <param name="Category">Upper snake case category (<see cref="RedactionCategories"/>).</param>
/// <param name="Severity">Severity; CRITICAL or HIGH makes fetch exit with code 10.</param>
/// <param name="DetectorId">Stable id of the detector.</param>
/// <param name="Path">Repository-relative path of the file.</param>
/// <param name="Side">Side the line number refers to.</param>
/// <param name="Line">Line number on <paramref name="Side"/> in the file.</param>
/// <param name="DiffChange">Added, removed, context, or file-only (a touched file outside the hunks).</param>
/// <param name="PlaceholderId">The 8 hex character HMAC id of the placeholder.</param>
public sealed record SecretFinding(
    string Id,
    string Category,
    Severity Severity,
    string DetectorId,
    string Path,
    DiffSide Side,
    int Line,
    DiffChange DiffChange,
    string PlaceholderId);
