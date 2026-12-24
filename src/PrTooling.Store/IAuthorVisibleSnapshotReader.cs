using PrTooling.Core.Model;

namespace PrTooling.Store;

/// <summary>
/// Read access to the author-visible partition of one snapshot (M0-plan WI-06 "Types"). The
/// reader is rooted at <c>author-visible/</c>: no member returns or reaches eval-only data, raw
/// filesystem paths or the snapshot root. WI-04's <c>prtool validate --snapshot</c> consumes it
/// through Cli; the validator itself never references Store.
/// </summary>
public interface IAuthorVisibleSnapshotReader
{
    /// <summary>
    /// The PR identity from <c>manifest.json</c> <c>prRef</c>. <see cref="PrRef.BaseSha"/> is the
    /// merge base (WI-06), so INV-DIFF-3 compares all five fields exactly.
    /// </summary>
    PrRef PrRef { get; }

    /// <summary>
    /// The stored <c>author-visible/diff.patch</c> bytes, verified against the manifest's
    /// <c>diffSha256</c>. Excluded files carry the line-preserving replacement.
    /// </summary>
    ReadOnlyMemory<byte> ReadDiff();

    /// <summary>
    /// The stored <c>author-visible/pr.json</c> bytes (title and body, as fetched), checked against its
    /// SHA-256 in the manifest. The text is untrusted PR content.
    /// </summary>
    ReadOnlyMemory<byte> ReadPullRequest();

    /// <summary>
    /// The stored <c>author-visible/commits.json</c> bytes: only commits made before the first review,
    /// checked against their SHA-256 in the manifest. The text is untrusted PR content.
    /// </summary>
    ReadOnlyMemory<byte> ReadCommits();

    /// <summary>
    /// The stored bytes of a touched file at <paramref name="side"/>, or <c>null</c> when the file
    /// is unknown to the snapshot or excluded (the caller then skips INV-ANC-2 for it).
    /// <paramref name="path"/> must satisfy the schema path rule (<see cref="RepoPath.IsValid"/>, no trailing '/'); an invalid path throws
    /// <see cref="ArgumentException"/> and is never resolved against the filesystem.
    /// </summary>
    byte[]? TryReadFile(Side side, string path);
}
