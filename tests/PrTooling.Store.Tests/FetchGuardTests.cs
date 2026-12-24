using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Store.Io;

namespace PrTooling.Store.Tests;

/// <summary>
/// WI-07 additions to the writer: the commit-completeness guard (F-2, the independent guard behind
/// the fetch check), replacing a snapshot for <c>fetch --force</c>, and the issue-comment timeline.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class FetchGuardTests
{
    private static JsonObject PullRequestWithCommits(JsonNode? commits)
    {
        JsonObject pr = Synthetic.PullRequest();
        pr["commits"] = commits;
        return pr;
    }

    [Fact]
    public void A_commit_count_greater_than_the_commits_supplied_is_refused_and_nothing_is_written()
    {
        // F-2 in the writer, isolated from the fetch check: the writer is called directly.
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input(pullRequest: PullRequestWithCommits(3));
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        Assert.Contains("reports 3 commits but only 2 were supplied", ex.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(temp.Raw), "no snapshot directory, not even the raw root, is created");
    }

    [Fact]
    public void A_commit_count_equal_to_the_commits_supplied_proceeds()
    {
        using var temp = new TempDir();
        Assert.NotNull(SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: PullRequestWithCommits(2))));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("null")]
    [InlineData("string")]
    [InlineData("fraction")]
    [InlineData("negative")]
    public void A_commit_count_that_is_not_a_non_negative_integer_is_refused(string shape)
    {
        JsonObject pr = Synthetic.PullRequest();
        _ = pr.Remove("commits");
        switch (shape)
        {
            case "null": pr["commits"] = null; break;
            case "string": pr["commits"] = "2"; break;
            case "fraction": pr["commits"] = 1.5; break;
            case "negative": pr["commits"] = -1; break;
            default: break;
        }

        using var temp = new TempDir();
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr)));
        Assert.Contains("'commits' count", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReplaceExisting_replaces_the_snapshot_and_leaves_no_staging_or_retired_directory()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        _ = SnapshotWriter.Write(temp.Raw, Synthetic.Input() with { ToolVersion = "9.9.9" }, replaceExisting: true);

        Assert.Equal("9.9.9", Synthetic.ReadJson(Path.Combine(snapshot, "manifest.json")).GetProperty("toolVersion").GetString());
        string repo = Path.Combine(temp.Raw, "example-org", "example-repo");
        Assert.Equal(["42"], Directory.EnumerateFileSystemEntries(repo).Select(Path.GetFileName).ToArray());
    }

    [Fact]
    public void A_failed_replacement_keeps_the_old_snapshot()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        byte[] before = File.ReadAllBytes(Path.Combine(snapshot, "manifest.json"));

        // Refused before anything is touched: the new input is invalid.
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: PullRequestWithCommits(9)), replaceExisting: true));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(snapshot, "manifest.json")));
    }

    [Fact]
    public void ReplaceExisting_never_follows_a_link_at_the_snapshot_path()
    {
        using var temp = new TempDir();
        _ = SnapshotWriter.Write(temp.Raw, Synthetic.Input());
        string repo = Path.Combine(SafeDirectory.Open(temp.Raw).Root, "example-org", "example-repo");
        string elsewhere = Path.Combine(temp.Path, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "keep.txt"), "keep");
        Directory.Delete(Path.Combine(repo, "42"), recursive: true);
        Directory.CreateSymbolicLink(Path.Combine(repo, "42"), elsewhere);

        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(), replaceExisting: true));
        Assert.Contains("not a snapshot directory", ex.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(elsewhere, "keep.txt")));
    }

    [Fact]
    public void The_issue_comment_timeline_counts_commits_at_or_before_each_comment_oldest_first()
    {
        // Commits at 2026-12-01T10:00Z and 2026-12-02T10:00Z (Synthetic.Input defaults).
        var comments = new JsonArray(
            Synthetic.IssueComment("2026-12-02T10:00:00Z"),
            Synthetic.IssueComment("2026-11-30T00:00:00Z"),
            Synthetic.IssueComment("2026-12-01T11:00:00+01:00"));
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input(issueComments: comments)).SnapshotDirectory;

        JsonElement timeline = Synthetic.ReadJson(Path.Combine(snapshot, "manifest.json")).GetProperty("issueCommentTimeline");
        Assert.Equal(
            [("2026-11-30T00:00:00Z", 0), ("2026-12-01T10:00:00Z", 1), ("2026-12-02T10:00:00Z", 2)],
            timeline.EnumerateArray().Select(e => (e.GetProperty("createdAt").GetString()!, e.GetProperty("commitsAtOrBefore").GetInt32())).ToArray());
    }

    [Fact]
    public void An_unreadable_issue_comment_time_is_refused()
    {
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(issueComments: new JsonArray(Synthetic.IssueComment("yesterday")))));
    }

    [Fact]
    public void The_timeline_is_not_a_field_of_any_author_visible_file()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(snapshot, "author-visible"), "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("issueCommentTimeline", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }
}
