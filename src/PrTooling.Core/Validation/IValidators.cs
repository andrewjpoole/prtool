using PrTooling.Core.Model;

namespace PrTooling.Core.Validation;

/// <summary>
/// PrStory validation (README §9). Inputs (§9.1): the story bytes, the raw diff bytes as stored in the
/// snapshot, optionally the snapshot manifest's prRef (INV-DIFF-3; null means bare diff input, and
/// the result says INV-DIFF-3 was not checked), and optionally a file-content lookup (INV-ANC-2
/// line counts), and optionally a context-file lookup <c>(owner, repo, sha, path) -> bytes or null</c>
/// (schema 1.2: tour origin and step anchors outside the diff; null means no context files). Stages (§9.2): INV-VER-1, then INV-SCHEMA, then INV-DIFF-*, then every other
/// invariant; the first stage that reports ends the run.
/// <para>
/// Never throws for any document or diff input: malformed input is one INV-SCHEMA at <c>""</c>.
/// An exception thrown by the <c>files</c> lookup itself (an I/O failure) is the caller's and
/// propagates.
/// </para>
/// </summary>
public interface IStoryValidator
{
    ValidationResult Validate(ReadOnlyMemory<byte> story, ReadOnlyMemory<byte> diff, PrRef? snapshotPrRef = null, FileContentLookup? files = null, Func<string, string, string, string, byte[]?>? contextFiles = null);
}

/// <summary>
/// ReviewState validation (README §8, §9.2): stages 1 and 2 as for a story, then, when a diff is
/// supplied, INV-DIFF-2 on it (the run stops if it fails), then INV-RS-1 to INV-RS-3. Without a diff
/// INV-RS-3 is not checked. There is no head-SHA input, so INV-RS-4 (a consumer rule) is never reported.
/// <para>
/// Pass <c>null</c> for "no diff". An empty <see cref="ReadOnlyMemory{T}"/> is an empty diff, which fails
/// INV-RS-3 for every entry. C# converts a null <c>byte[]</c> to an empty, non-null memory (also
/// inside <c>c ? bytes : null</c>), so never pass a possibly-null array directly.
/// </para>
/// </summary>
public interface IReviewStateValidator
{
    ValidationResult Validate(ReadOnlyMemory<byte> reviewState, ReadOnlyMemory<byte>? diff = null, FileContentLookup? files = null);
}
