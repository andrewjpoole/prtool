using PrTooling.Core.Model;
using PrTooling.Store.Io;
using PrTooling.Store.Projection;

namespace PrTooling.Store.Evaluation;

/// <summary>
/// Read access to the eval-only partition of one snapshot (M0-plan WI-06 "Types"). Lives in
/// Store.Evaluation, which nothing author-facing may reference (ADR-0001 §4 leak guard). Each
/// member returns the stored JSON bytes of one eval-only file, checked against its SHA-256.
/// </summary>
public interface IEvaluationSnapshotReader
{
    PrRef PrRef { get; }

    ReadOnlyMemory<byte> ReadPullRequestRaw();

    ReadOnlyMemory<byte> ReadReviews();

    ReadOnlyMemory<byte> ReadReviewComments();

    ReadOnlyMemory<byte> ReadIssueComments();

    ReadOnlyMemory<byte> ReadPostReviewCommits();
}

/// <summary>The eval-only reader; see <see cref="IEvaluationSnapshotReader"/>.</summary>
public sealed class EvaluationSnapshot : IEvaluationSnapshotReader
{
    private readonly SafeDirectory _directory;
    private readonly SnapshotManifest _manifest;

    private EvaluationSnapshot(SafeDirectory directory, SnapshotManifest manifest)
    {
        _directory = directory;
        _manifest = manifest;
    }

    public PrRef PrRef => _manifest.PrRef;

    /// <exception cref="SnapshotException">The directory, its manifest or a path in it is refused.</exception>
    public static IEvaluationSnapshotReader Open(string snapshotDirectory)
    {
        SafeDirectory directory = SafeDirectory.Open(snapshotDirectory);
        return new EvaluationSnapshot(directory, SnapshotManifest.Read(directory));
    }

    public ReadOnlyMemory<byte> ReadPullRequestRaw() => Read(SnapshotFieldAllowlist.PrRawJson);

    public ReadOnlyMemory<byte> ReadReviews() => Read(SnapshotFieldAllowlist.ReviewsJson);

    public ReadOnlyMemory<byte> ReadReviewComments() => Read(SnapshotFieldAllowlist.ReviewCommentsJson);

    public ReadOnlyMemory<byte> ReadIssueComments() => Read(SnapshotFieldAllowlist.IssueCommentsJson);

    public ReadOnlyMemory<byte> ReadPostReviewCommits() => Read(SnapshotFieldAllowlist.PostReviewCommitsJson);

    private byte[] Read(string relative) => _manifest.ReadVerified(_directory, relative, SnapshotLayout.EvalOnly);
}
