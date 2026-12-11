using PrTooling.Core.Model;
using PrTooling.Redaction;

namespace PrTooling.Store;

/// <summary>How the stored diff was produced (manifest <c>diffSource.method</c>).</summary>
public enum DiffMethod
{
    /// <summary><c>gh pr diff</c>.</summary>
    GhPrDiff,

    /// <summary>The read-only local git fallback (WI-07).</summary>
    Git,
}

/// <summary>The fixed git recipe recorded with a git-produced diff: its arguments and the git version.</summary>
public sealed record GitRecipe(IReadOnlyList<string> Arguments, string GitVersion);

/// <summary>
/// Manifest <c>diffSource</c>. <see cref="DiffMethod.GhPrDiff"/> carries no reason and no recipe;
/// <see cref="DiffMethod.Git"/> requires both (for example reason <c>truncated</c> or <c>refused</c>).
/// </summary>
public sealed record DiffSource(DiffMethod Method, string? Reason = null, GitRecipe? Recipe = null)
{
    public static DiffSource GhPrDiff { get; } = new(DiffMethod.GhPrDiff);

    public static DiffSource Git(string reason, GitRecipe recipe) => new(DiffMethod.Git, reason, recipe);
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

    /// <summary>The policy used for the fetch-time scan (redaction-spec §4).</summary>
    public required string RedactionPolicyVersion { get; init; }

    /// <summary><c>gh api repos/{o}/{r}/pulls/{n}</c>.</summary>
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

    public required DateTimeOffset ScannedAt { get; init; }

    /// <summary>The fetch-time scan findings (WI-07s). Written without values, line only.</summary>
    public required IReadOnlyList<SecretFinding> Findings { get; init; }
}
