using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Store.Partition;
using PrTooling.Store.Projection;

namespace PrTooling.Store.Tests;

/// <summary>
/// WI-06 acceptance (f) and the post-review partition rule (T-EV-2), on synthetic timelines. Each
/// test isolates one clause (RA-2): reviews and inline comments are each tested alone, author date
/// and committer date each alone, and so on.
/// </summary>
public sealed class PostReviewRuleTests
{
    private const string T = "2026-12-01T12:00:00Z";

    private static ReviewCutoff Cutoff(IEnumerable<ReviewTime>? reviews = null, IEnumerable<string?>? comments = null) =>
        PostReviewRule.Cutoff(reviews ?? [], comments ?? []);

    private static ReviewCutoff AtT => Cutoff([new ReviewTime("COMMENTED", T)]);

    [Fact]
    public void No_reviews_and_no_inline_comments_make_every_commit_author_visible()
    {
        ReviewCutoff cutoff = Cutoff();
        Assert.Equal(ReviewCutoffKind.None, cutoff.Kind);
        Assert.False(PostReviewRule.IsEvalOnly(cutoff, "2030-01-01T00:00:00Z", "2030-01-01T00:00:00Z"));

        // Even an unreadable date: with no T there is nothing to compare.
        Assert.False(PostReviewRule.IsEvalOnly(cutoff, null, "garbage"));
    }

    [Fact]
    public void A_review_between_commits_splits_them()
    {
        ReviewCutoff cutoff = AtT;
        Assert.False(PostReviewRule.IsEvalOnly(cutoff, "2026-12-01T11:59:59Z", "2026-12-01T11:59:59Z"));
        Assert.True(PostReviewRule.IsEvalOnly(cutoff, "2026-12-01T12:00:01Z", "2026-12-01T12:00:01Z"));
    }

    [Fact]
    public void A_rebased_commit_with_an_old_author_date_and_a_new_committer_date_is_eval_only()
    {
        Assert.True(PostReviewRule.IsEvalOnly(AtT, "2026-11-30T09:00:00Z", "2026-12-02T09:00:00Z"));
    }

    [Fact]
    public void A_new_author_date_alone_makes_a_commit_eval_only()
    {
        // The "or" has two members; this isolates the author-date member.
        Assert.True(PostReviewRule.IsEvalOnly(AtT, "2026-12-02T09:00:00Z", "2026-11-30T09:00:00Z"));
    }

    [Fact]
    public void A_commit_authored_exactly_at_T_is_eval_only()
    {
        Assert.True(PostReviewRule.IsEvalOnly(AtT, T, "2026-11-30T09:00:00Z"));
    }

    [Fact]
    public void A_commit_committed_exactly_at_T_is_eval_only()
    {
        Assert.True(PostReviewRule.IsEvalOnly(AtT, "2026-11-30T09:00:00Z", T));
    }

    [Fact]
    public void Timestamps_in_different_offsets_that_are_the_same_instant_compare_equal()
    {
        // 13:00+01:00 is 12:00Z, exactly T: eval-only (tie). 12:59:59+01:00 is before T.
        Assert.True(PostReviewRule.IsEvalOnly(AtT, "2026-12-01T13:00:00+01:00", "2026-11-30T09:00:00Z"));
        Assert.False(PostReviewRule.IsEvalOnly(AtT, "2026-12-01T12:59:59+01:00", "2026-12-01T06:59:59-05:00"));

        // T itself given with an offset.
        ReviewCutoff offsetT = Cutoff([new ReviewTime("APPROVED", "2026-12-01T07:00:00-05:00")]);
        Assert.Equal(DateTimeOffset.Parse(T, System.Globalization.CultureInfo.InvariantCulture).UtcTicks, offsetT.T!.Value.UtcTicks);
        Assert.True(PostReviewRule.IsEvalOnly(offsetT, T, "2026-11-30T09:00:00Z"));
    }

    [Fact]
    public void T_is_the_earliest_of_reviews()
    {
        ReviewCutoff cutoff = Cutoff([new ReviewTime("APPROVED", "2026-12-03T00:00:00Z"), new ReviewTime("COMMENTED", T)]);
        Assert.Equal(T, Format(cutoff));
    }

    [Fact]
    public void An_inline_comment_alone_sets_T()
    {
        ReviewCutoff cutoff = Cutoff(comments: [T]);
        Assert.Equal(ReviewCutoffKind.At, cutoff.Kind);
        Assert.Equal(T, Format(cutoff));
    }

    [Fact]
    public void An_inline_comment_earlier_than_every_review_sets_T()
    {
        ReviewCutoff cutoff = Cutoff([new ReviewTime("APPROVED", "2026-12-03T00:00:00Z")], [T]);
        Assert.Equal(T, Format(cutoff));
    }

    [Fact]
    public void A_pending_review_with_a_null_submitted_at_does_not_count()
    {
        ReviewCutoff cutoff = Cutoff([new ReviewTime(PostReviewRule.PendingState, null)]);
        Assert.Equal(ReviewCutoffKind.None, cutoff.Kind);
    }

    [Fact]
    public void A_dismissed_review_counts()
    {
        ReviewCutoff cutoff = Cutoff([new ReviewTime("DISMISSED", T)]);
        Assert.Equal(T, Format(cutoff));
    }

    [Fact]
    public void A_bot_review_counts()
    {
        // Any author: the rule reads no user field. Shown end to end with a Bot user in the writer test below.
        ReviewCutoff cutoff = Cutoff([new ReviewTime("COMMENTED", T)]);
        Assert.Equal(ReviewCutoffKind.At, cutoff.Kind);
    }

    [Theory]
    [InlineData("COMMENTED", null)]
    [InlineData("pending", null)]
    [InlineData(null, null)]
    [InlineData("COMMENTED", "yesterday")]
    [InlineData("COMMENTED", "2026-12-01 12:00:00Z")]
    [InlineData("COMMENTED", "2026-12-01T12:00:00")]
    [InlineData("COMMENTED", "")]
    public void An_unreadable_review_time_makes_T_unknown_and_every_commit_eval_only(string? state, string? submittedAt)
    {
        ReviewCutoff cutoff = Cutoff([new ReviewTime(state, submittedAt)]);
        Assert.Equal(ReviewCutoffKind.Unknown, cutoff.Kind);
        Assert.True(PostReviewRule.IsEvalOnly(cutoff, "2000-01-01T00:00:00Z", "2000-01-01T00:00:00Z"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a time")]
    public void An_unreadable_inline_comment_time_makes_T_unknown(string? createdAt)
    {
        Assert.Equal(ReviewCutoffKind.Unknown, Cutoff(comments: [createdAt]).Kind);
    }

    [Fact]
    public void An_unreadable_author_date_is_eval_only_when_T_exists()
    {
        Assert.True(PostReviewRule.IsEvalOnly(AtT, null, "2026-11-30T09:00:00Z"));
    }

    [Fact]
    public void An_unreadable_committer_date_is_eval_only_when_T_exists()
    {
        Assert.True(PostReviewRule.IsEvalOnly(AtT, "2026-11-30T09:00:00Z", "30/11/2026"));
    }

    [Fact]
    public void The_writer_partitions_commits_and_records_T()
    {
        var commits = new JsonArray(
            Synthetic.Commit("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "2026-12-01T10:00:00Z", "2026-12-01T10:00:00Z", "Before"),
            Synthetic.Commit("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "2026-11-30T10:00:00Z", "2026-12-02T10:00:00Z", "Rebased after"),
            Synthetic.Commit("cccccccccccccccccccccccccccccccccccccccc", T, T, "At T"));
        JsonObject botReview = Synthetic.Review(T);
        botReview["user"]!["type"] = "Bot";
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(
            temp.Raw,
            Synthetic.Input(commits: commits, reviews: new JsonArray(botReview, Synthetic.Review(null, PostReviewRule.PendingState)), reviewComments: []));

        Assert.Equal(1, result.AuthorVisibleCommits);
        Assert.Equal(2, result.EvalOnlyCommits);
        Assert.Equal(["aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"], Shas(result, SnapshotFieldAllowlist.CommitsJson));
        Assert.Equal(
            ["bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "cccccccccccccccccccccccccccccccccccccccc"],
            Shas(result, SnapshotFieldAllowlist.PostReviewCommitsJson));
        JsonElement manifest = Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, SnapshotLayout.Manifest));
        Assert.Equal(T, manifest.GetProperty("firstReviewAt").GetString());
    }

    [Fact]
    public void The_writer_with_no_reviews_keeps_every_commit_author_visible_and_writes_a_null_first_review()
    {
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(temp.Raw, Synthetic.Input(reviews: [], reviewComments: []));
        Assert.Equal(2, result.AuthorVisibleCommits);
        Assert.Equal(0, result.EvalOnlyCommits);
        JsonElement manifest = Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, SnapshotLayout.Manifest));
        Assert.Equal(JsonValueKind.Null, manifest.GetProperty("firstReviewAt").ValueKind);
    }

    [Fact]
    public void The_writer_with_an_unreadable_review_time_puts_every_commit_in_eval_only()
    {
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(
            temp.Raw,
            Synthetic.Input(reviews: new JsonArray(Synthetic.Review("not a time")), reviewComments: []));
        Assert.Equal(ReviewCutoffKind.Unknown, result.Cutoff.Kind);
        Assert.Equal(0, result.AuthorVisibleCommits);
        Assert.Equal(2, result.EvalOnlyCommits);
    }

    [Fact]
    public void The_writer_reads_a_non_string_submitted_at_as_unreadable()
    {
        // PENDING, so a null-for-wrong-kind reading would be ignored (None) instead of Unknown:
        // this isolates the "unexpected kind is unreadable" rule from the "null needs PENDING" rule.
        JsonObject review = Synthetic.Review(T, PostReviewRule.PendingState);
        review["submitted_at"] = 1733054400;
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(temp.Raw, Synthetic.Input(reviews: new JsonArray(review), reviewComments: []));
        Assert.Equal(ReviewCutoffKind.Unknown, result.Cutoff.Kind);
    }

    private static string Format(ReviewCutoff cutoff) =>
        cutoff.T!.Value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static string[] Shas(SnapshotWriteResult result, string file) =>
        Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, file)).EnumerateArray().Select(c => c.GetProperty("sha").GetString()!).ToArray();
}
