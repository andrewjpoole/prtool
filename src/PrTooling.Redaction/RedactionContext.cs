namespace PrTooling.Redaction;

/// <summary>
/// What is being redacted (redaction-spec §4). For <see cref="RedactionInputKind.DiffText"/> the
/// path and side of each line come from the diff headers, and <see cref="Path"/> and
/// <see cref="Side"/> are ignored.
/// </summary>
public sealed record RedactionContext
{
    public RedactionContext(RedactionInputKind kind, string? path = null, DiffSide? side = null)
    {
        Kind = kind;
        Path = path;
        Side = side;
    }

    public RedactionInputKind Kind { get; }

    /// <summary>Repository-relative path of the file, when the input is one file.</summary>
    public string? Path { get; }

    public DiffSide? Side { get; }

    /// <summary>
    /// Diff paths to treat as excluded files (§3.8) in addition to the extension and binary rules,
    /// for example a <c>.pem</c> whose touched-file content holds a private-key BEGIN marker outside
    /// the hunks. Build it with <see cref="FileExclusion.Classify"/> over the touched files.
    /// </summary>
    public IReadOnlySet<string>? ExcludedPaths { get; init; }

    /// <summary>
    /// Diff paths of <c>.pem</c>/<c>.crt</c> files affirmatively cleared for storage (§3.8, B2). A
    /// <c>.pem</c>/<c>.crt</c> in a diff is excluded unless every such path of its entry is listed here,
    /// and is excluded even then if a private-key BEGIN marker appears in its hunks. Add a path only
    /// when <see cref="FileExclusion.Classify"/> returned null for it with the file's content supplied.
    /// </summary>
    public IReadOnlySet<string>? ClearedPaths { get; init; }

    /// <summary>The policy version the redactor applies. Not settable: there is one policy per build.</summary>
    public string PolicyVersion { get; } = RedactionPolicy.RedactionPolicyVersion;
}
