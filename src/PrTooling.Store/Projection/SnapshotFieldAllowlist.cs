namespace PrTooling.Store.Projection;

/// <summary>
/// docs/security/snapshot-field-allowlist.md (WI-14 (a)) as data: for each snapshot JSON file, the
/// only JSON paths the writer copies (positive projection, rule 1). A test asserts that each list
/// equals the set parsed from the document, and another that the written output has exactly these
/// leaf paths (acceptance (h)). Changing a list needs the document changed first, with Faramir's
/// sign-off.
/// </summary>
internal static class SnapshotFieldAllowlist
{
    public const string PrJson = "author-visible/pr.json";
    public const string CommitsJson = "author-visible/commits.json";
    public const string PrRawJson = "eval-only/pr-raw.json";
    public const string ReviewsJson = "eval-only/reviews.json";
    public const string ReviewCommentsJson = "eval-only/review-comments.json";
    public const string IssueCommentsJson = "eval-only/issue-comments.json";
    public const string PostReviewCommitsJson = "eval-only/post-review-commits.json";

    private static readonly string[] CommitPaths =
    [
        "sha", "parents[].sha", "commit.message", "commit.author.date", "commit.committer.date", "author.login", "committer.login",
    ];

    public static IReadOnlyDictionary<string, FieldProjection> Files { get; } = new Dictionary<string, FieldProjection>(StringComparer.Ordinal)
    {
        [PrJson] = FieldProjection.Object(["title", "body"]),
        [CommitsJson] = FieldProjection.ArrayOfObjects(CommitPaths),
        [PrRawJson] = FieldProjection.Object(
        [
            "number", "title", "body", "state", "draft", "merged", "merged_at", "created_at", "updated_at", "closed_at",
            "user.login", "user.type", "base.ref", "base.sha", "head.sha", "merge_commit_sha", "changed_files", "additions",
            "deletions", "commits", "labels[].name",
        ]),
        [ReviewsJson] = FieldProjection.ArrayOfObjects(["id", "user.login", "user.type", "state", "submitted_at", "commit_id", "body"]),
        [ReviewCommentsJson] = FieldProjection.ArrayOfObjects(
        [
            "id", "pull_request_review_id", "in_reply_to_id", "user.login", "user.type", "created_at", "updated_at", "path",
            "commit_id", "original_commit_id", "diff_hunk", "line", "original_line", "start_line", "original_start_line",
            "side", "start_side", "position", "original_position", "subject_type", "body",
        ]),
        [IssueCommentsJson] = FieldProjection.ArrayOfObjects(["id", "user.login", "user.type", "created_at", "updated_at", "body"]),
        [PostReviewCommitsJson] = FieldProjection.ArrayOfObjects(CommitPaths),
    };
}
