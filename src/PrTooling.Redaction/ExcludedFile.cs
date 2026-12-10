namespace PrTooling.Redaction;

/// <summary>
/// A file never stored in a snapshot and never sent (redaction-spec §3.8, manifest
/// <c>excludedFiles[]</c>). <see cref="Reason"/> is one of <see cref="FileExclusion"/>'s reason constants.
/// </summary>
public sealed record ExcludedFile(string Path, DiffSide Side, string Reason);

/// <summary>
/// A diff with only the §3.8 line-preserving excluded-file replacement applied. Every other line is
/// raw, so <see cref="Text"/> is a plain string, not a <see cref="RedactedText"/>: it is for the
/// local snapshot store (E1), never for egress.
/// </summary>
public sealed record ExcludedDiff(string Text, IReadOnlyList<ExcludedFile> ExcludedFiles);
