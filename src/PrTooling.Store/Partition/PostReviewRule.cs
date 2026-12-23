using PrTooling.Store.Json;

namespace PrTooling.Store.Partition;

/// <summary>How the first-review time <c>T</c> is known.</summary>
public enum ReviewCutoffKind
{
    /// <summary>No counted review and no inline comment: every commit is author-visible.</summary>
    None,

    /// <summary><c>T</c> is known.</summary>
    At,

    /// <summary>
    /// A timestamp that counts towards <c>T</c> is missing or unreadable. Fail closed (RA-3): every
    /// commit is eval-only, the most restrictive result.
    /// </summary>
    Unknown,
}

/// <summary>The first-review cutoff <c>T</c>. <see cref="T"/> is set only for <see cref="ReviewCutoffKind.At"/>.</summary>
public sealed record ReviewCutoff(ReviewCutoffKind Kind, DateTimeOffset? T);

/// <summary>A review's state and <c>submitted_at</c>, as GitHub sends them (raw text).</summary>
public readonly record struct ReviewTime(string? State, string? SubmittedAt);

/// <summary>
/// The post-review partition rule (M0-plan WI-06; threat model T-EV-2; Gandalf 2026-12-09):
/// <list type="bullet">
/// <item><c>T</c> = the earliest of every review's <c>submittedAt</c> (any state, any author,
/// bots included) and every inline review comment's <c>createdAt</c>.</item>
/// <item>Pending reviews with a null <c>submittedAt</c> do not count; dismissed reviews do.</item>
/// <item>A commit is eval-only if its author date <b>or</b> committer date is at or after
/// <c>T</c> (<c>&gt;=</c>), compared as UTC instants.</item>
/// <item>No reviews and no inline comments: every commit is author-visible.</item>
/// </list>
/// Unreadable input fails closed: a counted timestamp that is missing or not RFC 3339 makes
/// <c>T</c> <see cref="ReviewCutoffKind.Unknown"/> (every commit eval-only), and a commit whose
/// date cannot be read is eval-only whenever <c>T</c> exists.
/// </summary>
public static class PostReviewRule
{
    /// <summary>GitHub's review state for a review that has not been submitted.</summary>
    public const string PendingState = "PENDING";

    public static ReviewCutoff Cutoff(IEnumerable<ReviewTime> reviews, IEnumerable<string?> inlineCommentCreatedAt)
    {
        ArgumentNullException.ThrowIfNull(reviews);
        ArgumentNullException.ThrowIfNull(inlineCommentCreatedAt);

        DateTimeOffset? earliest = null;
        bool unknown = false;
        foreach (ReviewTime review in reviews)
        {
            if (review.SubmittedAt is null)
            {
                // Only a pending review may lack a submission time. Any other state without one
                // is input we do not understand.
                if (!string.Equals(review.State, PendingState, StringComparison.Ordinal))
                {
                    unknown = true;
                }

                continue;
            }

            Track(review.SubmittedAt, ref earliest, ref unknown);
        }

        foreach (string? createdAt in inlineCommentCreatedAt)
        {
            Track(createdAt, ref earliest, ref unknown);
        }

        return unknown ? new ReviewCutoff(ReviewCutoffKind.Unknown, null)
            : earliest is null ? new ReviewCutoff(ReviewCutoffKind.None, null)
            : new ReviewCutoff(ReviewCutoffKind.At, earliest);
    }

    /// <summary>True if the commit goes to <c>eval-only/post-review-commits.json</c>.</summary>
    public static bool IsEvalOnly(ReviewCutoff cutoff, string? authorDate, string? committerDate)
    {
        ArgumentNullException.ThrowIfNull(cutoff);
        switch (cutoff.Kind)
        {
            case ReviewCutoffKind.None:
                return false;
            case ReviewCutoffKind.At when cutoff.T is { } t:
                DateTimeOffset? author = StoreJson.ParseTimestamp(authorDate);
                DateTimeOffset? committer = StoreJson.ParseTimestamp(committerDate);
                if (author is null || committer is null)
                {
                    return true;
                }

                return author.Value.UtcTicks >= t.UtcTicks || committer.Value.UtcTicks >= t.UtcTicks;
            default:
                // Unknown (or a malformed cutoff): the most restrictive result.
                return true;
        }
    }

    private static void Track(string? text, ref DateTimeOffset? earliest, ref bool unknown)
    {
        DateTimeOffset? value = StoreJson.ParseTimestamp(text);
        if (value is null)
        {
            unknown = true;
            return;
        }

        if (earliest is null || value.Value.UtcTicks < earliest.Value.UtcTicks)
        {
            earliest = value;
        }
    }
}
