namespace PrTooling.Redaction;

/// <summary>How a finding's line relates to the diff (redaction-spec §6, <c>diffChange</c>).</summary>
public enum DiffChange
{
    /// <summary>A <c>+</c> line.</summary>
    Added,

    /// <summary>A <c>-</c> line. Still counts: the value is in git history.</summary>
    Removed,

    /// <summary>A context line, or a hunk header's function context.</summary>
    Context,

    /// <summary>Found in a touched file outside the hunks. Set by the caller; the engine never infers it.</summary>
    FileOnly,
}
