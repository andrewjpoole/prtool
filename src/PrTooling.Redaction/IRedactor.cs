namespace PrTooling.Redaction;

/// <summary>
/// The redaction engine (redaction-spec §4). Every member fails closed: on any problem it throws
/// <see cref="RedactionException"/> and returns nothing, never the raw text.
/// </summary>
public interface IRedactor
{
    /// <summary>Redact mode (E2 to E8): the redacted text with its records.</summary>
    RedactedText Redact(string text, RedactionContext context);

    /// <summary>
    /// Scan-only mode (E1): the records <see cref="Redact"/> would produce, without the text. Line
    /// numbers refer to the input; columns refer to the text redact mode would produce.
    /// </summary>
    IReadOnlyList<RedactionRecord> Scan(string text, RedactionContext context);

    /// <summary>
    /// Applies only the §3.8 line-preserving replacement for excluded files to a raw diff, for the
    /// stored <c>diff.patch</c>. Every other line stays raw. <paramref name="excludedPaths"/> and
    /// <paramref name="clearedPaths"/> have the meaning of <see cref="RedactionContext.ExcludedPaths"/>
    /// and <see cref="RedactionContext.ClearedPaths"/>.
    /// </summary>
    ExcludedDiff ExcludeFiles(string diff, IReadOnlySet<string>? excludedPaths = null, IReadOnlySet<string>? clearedPaths = null);
}
