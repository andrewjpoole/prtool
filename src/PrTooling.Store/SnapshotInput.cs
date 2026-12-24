using PrTooling.Core.Model;

namespace PrTooling.Store;

/// <summary>How the stored diff was produced (manifest <c>diffSource.method</c>).</summary>
public enum DiffMethod
{
    /// <summary><c>gh pr diff</c>. Legacy: no longer produced by <c>prtool fetch</c>.</summary>
    GhPrDiff,

    /// <summary>The read-only local git method (WI-07): two commits at depth 1, diffed locally.</summary>
    Git,
}

/// <summary>The fixed git recipe recorded with a git-produced diff: its arguments and the git version.</summary>
public sealed record GitRecipe(IReadOnlyList<string> Arguments, string GitVersion);

/// <summary>
/// Manifest <c>diffSource</c>. <see cref="DiffMethod.Git"/> requires a recipe and is what <c>prtool fetch</c>
/// writes. <see cref="DiffMethod.GhPrDiff"/> carries no recipe; <c>fetch</c> no longer produces it (snapshots
/// written before 2026-12-24 have it), and the manifest schema still accepts it.
/// </summary>
public sealed record DiffSource(DiffMethod Method, GitRecipe? Recipe = null)
{
    public static DiffSource GhPrDiff { get; } = new(DiffMethod.GhPrDiff);

    public static DiffSource Git(GitRecipe recipe) => new(DiffMethod.Git, recipe);
}

/// <summary>A touched file's bytes at one side, stored under <c>author-visible/files/&lt;side&gt;/</c>.</summary>
public sealed record TouchedFile(Side Side, string Path, ReadOnlyMemory<byte> Content);

/// <summary>
/// Everything <c>prtool fetch</c> (WI-07) hands to <see cref="SnapshotWriter"/>. The GitHub
/// responses are the raw <c>gh api</c> bytes; the writer projects them onto the snapshot field
/// allowlist itself, so the caller cannot write a field that is not listed.
/// </summary>
public sealed record SnapshotInput
{
    /// <summary>The PR; <see cref="PrRef.BaseSha"/> is the merge base from the compare call.</summary>
    public required PrRef PrRef { get; init; }

    public required DateTimeOffset FetchedAt { get; init; }

    public required string ToolVersion { get; init; }

    public required DiffSource DiffSource { get; init; }

    /// <summary>
    /// <c>gh api repos/{o}/{r}/pulls/{n}</c>. Its <c>commits</c> count must not exceed the length of
    /// <see cref="CommitsJson"/>: the writer refuses a partial commit list (WI-07 F-2).
    /// </summary>
    public required ReadOnlyMemory<byte> PullRequestJson { get; init; }

    /// <summary><c>gh api --paginate repos/{o}/{r}/pulls/{n}/commits</c>, one array.</summary>
    public required ReadOnlyMemory<byte> CommitsJson { get; init; }

    /// <summary><c>gh api --paginate repos/{o}/{r}/pulls/{n}/reviews</c>, one array.</summary>
    public required ReadOnlyMemory<byte> ReviewsJson { get; init; }

    /// <summary><c>gh api --paginate repos/{o}/{r}/pulls/{n}/comments</c>, one array.</summary>
    public required ReadOnlyMemory<byte> ReviewCommentsJson { get; init; }

    /// <summary><c>gh api --paginate repos/{o}/{r}/issues/{n}/comments</c>, one array.</summary>
    public required ReadOnlyMemory<byte> IssueCommentsJson { get; init; }

    /// <summary>The diff after the §3.8 line-preserving excluded-file replacement, with its excluded files.</summary>
    public required ExcludedDiff Diff { get; init; }

    /// <summary>Touched files at base and head. Excluded files must not be included.</summary>
    public required IReadOnlyList<TouchedFile> Files { get; init; }
}
