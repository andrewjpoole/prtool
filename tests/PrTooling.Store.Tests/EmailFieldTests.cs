using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PrTooling.Store.Projection;

namespace PrTooling.Store.Tests;

/// <summary>
/// WI-06 acceptance (d) as narrowed by design review c31282c6: email <b>fields</b> are never
/// written. The GitHub responses carry addresses in every field that holds one (git identities,
/// user objects, the verification payload), and none appears in pr.json, commits.json or the
/// manifest. Email <b>text</b> inside kept strings (title, body, commit message) is replaced by
/// WI-07s (allowlist rule 5, which needs the WI-R2 EMAIL detector and the WI-07s key provider), so
/// the kept strings here hold no address. The check is a deliberately broad test-local pattern,
/// not the WI-R2 detector.
/// </summary>
public sealed partial class EmailFieldTests
{
    public static TheoryData<string> CheckedFiles() => new(
        SnapshotFieldAllowlist.PrJson,
        SnapshotFieldAllowlist.CommitsJson,
        SnapshotLayout.Manifest,

        // Not required by (d), but these carry the same commit objects.
        SnapshotFieldAllowlist.PostReviewCommitsJson,
        SnapshotFieldAllowlist.PrRawJson,
        SnapshotFieldAllowlist.ReviewsJson,
        SnapshotFieldAllowlist.ReviewCommentsJson,
        SnapshotFieldAllowlist.IssueCommentsJson);

    [Theory]
    [MemberData(nameof(CheckedFiles))]
    public void No_email_address_is_written(string file)
    {
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input();

        // The pattern really sees the planted addresses in the input (no vacuous pass).
        Assert.Matches(BroadEmail(), Encoding.UTF8.GetString(input.CommitsJson.Span));
        Assert.Matches(BroadEmail(), Encoding.UTF8.GetString(input.PullRequestJson.Span));

        string snapshot = SnapshotWriter.Write(temp.Raw, input).SnapshotDirectory;
        Assert.DoesNotMatch(BroadEmail(), File.ReadAllText(Path.Combine(snapshot, file)));
    }

    [Fact]
    public void Planted_addresses_cover_every_email_bearing_field_of_a_commit()
    {
        // Guard on the test input: git author email, git committer email, GitHub user emails and the
        // verification payload are all present, so each field's omission is exercised.
        JsonObject commit = Synthetic.Commit("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "2026-12-01T10:00:00Z", "2026-12-01T10:00:00Z");
        Assert.Matches(BroadEmail(), commit["commit"]!["author"]!["email"]!.GetValue<string>());
        Assert.Matches(BroadEmail(), commit["commit"]!["committer"]!["email"]!.GetValue<string>());
        Assert.Matches(BroadEmail(), commit["commit"]!["verification"]!["payload"]!.GetValue<string>());
        Assert.Matches(BroadEmail(), commit["author"]!["email"]!.GetValue<string>());
        Assert.Matches(BroadEmail(), commit["committer"]!["email"]!.GetValue<string>());
    }

    [Fact]
    public void The_broad_pattern_is_broad()
    {
        Assert.Matches(BroadEmail(), "a@b");
        Assert.Matches(BroadEmail(), "first.last+tag@sub.example.invalid");
        Assert.Matches(BroadEmail(), "<x@y>");
    }

    // Anything@anything: wider than any real email detector, so a pass means no '@'-joined token at all.
    [GeneratedRegex(@"[^\s""<>@]+@[^\s""<>@]+")]
    private static partial Regex BroadEmail();
}
