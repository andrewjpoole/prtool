using System.Text.Json.Nodes;
using PrTooling.Core.Model;
using PrTooling.Redaction;
using PrTooling.Store.Io;

namespace PrTooling.Store.Tests;

/// <summary>
/// WI-06 acceptance (e) permissions (macOS and Linux; CI runs Linux), the on-disk layout, and the
/// all-or-nothing write.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class WriterTests
{
    private const UnixFileMode Mode0700 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode Mode0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    [Fact]
    public void Every_directory_is_0700_and_every_file_is_0600()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes");
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;

        // fixtures/raw, owner and repo directories too.
        foreach (string directory in new[] { temp.Raw, Path.Combine(temp.Raw, "example-org"), Path.Combine(temp.Raw, "example-org", "example-repo"), snapshot }
            .Concat(Directory.EnumerateDirectories(snapshot, "*", SearchOption.AllDirectories)))
        {
            Assert.Equal(Mode0700, File.GetUnixFileMode(directory));
        }

        string[] files = Directory.EnumerateFiles(snapshot, "*", SearchOption.AllDirectories).ToArray();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.Equal(Mode0600, File.GetUnixFileMode(f)));
    }

    [Fact]
    public void SafeDirectory_creates_0700_directories_and_0600_files()
    {
        // There is no chmod anywhere in Store: the only way to get these modes under the usual
        // 022 umask is the mode passed to the create call itself.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes");
        using var temp = new TempDir();
        SafeDirectory directory = SafeDirectory.Open(temp.Path);
        directory.CreateFile("a/b.json", "{}"u8);
        Assert.Equal(Mode0700, File.GetUnixFileMode(Path.Combine(temp.Path, "a")));
        Assert.Equal(Mode0600, File.GetUnixFileMode(Path.Combine(temp.Path, "a", "b.json")));
    }

    [Theory]
    [InlineData(UnixFileMode.GroupRead)]
    [InlineData(UnixFileMode.GroupWrite)]
    [InlineData(UnixFileMode.GroupExecute)]
    [InlineData(UnixFileMode.OtherRead)]
    [InlineData(UnixFileMode.OtherWrite)]
    [InlineData(UnixFileMode.OtherExecute)]
    public void An_existing_raw_root_open_to_group_or_other_is_refused(UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes");
        using var temp = new TempDir();
        Directory.CreateDirectory(temp.Raw);
        File.SetUnixFileMode(temp.Raw, Mode0700 | extra);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input()));
        Assert.Contains("chmod 700", ex.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Raw));
    }

    [Fact]
    public void An_existing_repo_directory_open_to_others_is_refused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix modes");
        using var temp = new TempDir();
        string repo = Path.Combine(temp.Raw, "example-org", "example-repo");
        Directory.CreateDirectory(repo, Mode0700);
        File.SetUnixFileMode(temp.Raw, Mode0700);
        File.SetUnixFileMode(Path.Combine(temp.Raw, "example-org"), Mode0700);
        File.SetUnixFileMode(repo, Mode0700 | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input()));
    }

    [Fact]
    public void The_layout_matches_WI06()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        Assert.Equal(Path.Combine(SafeDirectory.Open(temp.Raw).Root, "example-org", "example-repo", "42"), snapshot);

        string[] files = Directory.EnumerateFiles(snapshot, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(snapshot, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [
                "author-visible/commits.json",
                "author-visible/diff.patch",
                "author-visible/files/base/src/a.cs",
                "author-visible/files/head/src/a.cs",
                "author-visible/pr.json",
                "eval-only/issue-comments.json",
                "eval-only/post-review-commits.json",
                "eval-only/pr-raw.json",
                "eval-only/review-comments.json",
                "eval-only/reviews.json",
                "manifest.json",
                "security-findings.json",
            ],
            files);
    }

    [Fact]
    public void An_existing_snapshot_is_never_overwritten()
    {
        using var temp = new TempDir();
        string snapshot = SnapshotWriter.Write(temp.Raw, Synthetic.Input()).SnapshotDirectory;
        byte[] before = File.ReadAllBytes(Path.Combine(snapshot, "manifest.json"));

        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input() with { ToolVersion = "9.9.9" }));
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(snapshot, "manifest.json")));
    }

    [Fact]
    public void A_failure_while_writing_leaves_no_snapshot_and_no_staging_directory()
    {
        // The two touched files alias only on a case-folding filesystem; use a failure that happens
        // on every filesystem instead: a touched file whose path collides with a directory.
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input(files:
        [
            new TouchedFile(Side.Head, "src", "file"u8.ToArray()),
            new TouchedFile(Side.Head, "src/a.cs", "x"u8.ToArray()),
        ]);
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        string repo = Path.Combine(temp.Raw, "example-org", "example-repo");
        Assert.Empty(Directory.EnumerateFileSystemEntries(repo));
    }

    [Fact]
    public void A_touched_file_that_is_excluded_is_refused()
    {
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input(
            files: [new TouchedFile(Side.Head, "certs/client.pfx", "x"u8.ToArray())],
            excluded: [new ExcludedFile("certs/client.pfx", DiffSide.Head, FileExclusion.KeyMaterialExtension)]);
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
    }

    [Theory]
    [InlineData(Side.Base, DiffSide.Head)]
    [InlineData(Side.Head, DiffSide.Base)]
    [InlineData(Side.Base, DiffSide.Base)]
    [InlineData(Side.Head, DiffSide.Head)]
    public void A_touched_file_whose_path_is_excluded_on_either_side_is_refused(Side touched, DiffSide excludedSide)
    {
        // Faramir WI-06 B3 (redaction-spec §3.8): an excluded path is omitted from files/base/** and
        // files/head/**, so the guard keys on the path alone. One row per (touched, excluded) side pair.
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input(
            files: [new TouchedFile(touched, "certs/client.pfx", "x"u8.ToArray())],
            excluded: [new ExcludedFile("certs/client.pfx", excludedSide, FileExclusion.KeyMaterialExtension)]);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        Assert.Contains("excluded file", ex.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(temp.Raw, "example-org", "example-repo", "42")));
    }

    [Fact]
    public void An_excluded_path_does_not_block_a_different_touched_path()
    {
        // The guard compares the whole path, ordinal: a neighbour of an excluded file is stored.
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input(
            files: [new TouchedFile(Side.Head, "certs/client.pfx.md", "x"u8.ToArray())],
            excluded: [new ExcludedFile("certs/client.pfx", DiffSide.Head, FileExclusion.KeyMaterialExtension)]);
        Assert.NotNull(SnapshotWriter.Write(temp.Raw, input));
    }

    [Fact]
    public void A_touched_file_listed_twice_is_refused()
    {
        using var temp = new TempDir();
        SnapshotInput input = Synthetic.Input(files:
        [
            new TouchedFile(Side.Head, "src/a.cs", "x"u8.ToArray()),
            new TouchedFile(Side.Head, "src/a.cs", "y"u8.ToArray()),
        ]);
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        Assert.Contains("listed twice", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_author_visible_body_has_the_Bugbot_block_stripped_and_the_raw_body_keeps_it()
    {
        string body = "Summary.\n\n<!-- CURSOR_SUMMARY -->\nBot text.\n<!-- /CURSOR_SUMMARY -->";
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: Synthetic.PullRequest(body)));

        Assert.Equal("Summary.", Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, "author-visible/pr.json")).GetProperty("body").GetString());
        Assert.Equal(body, Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, "eval-only/pr-raw.json")).GetProperty("body").GetString());
        Assert.Equal(Partition.BugbotStripOutcome.Stripped, result.Bugbot);
    }

    [Fact]
    public void An_unrecognised_Bugbot_shape_writes_a_null_author_visible_body_and_the_raw_body_keeps_it()
    {
        // Faramir WI-06 B1 probe, end to end: nothing of the body reaches author-visible/pr.json.
        string body = "pre <!-- CURSOR_SUMMARY --> s1 <!-- /CURSOR_SUMMARY --> LEAK_MID <!-- /CURSOR_SUMMARY --> tail";
        using var temp = new TempDir();
        SnapshotWriteResult result = SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: Synthetic.PullRequest(body)));

        Assert.Equal(System.Text.Json.JsonValueKind.Null, Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, "author-visible/pr.json")).GetProperty("body").ValueKind);
        Assert.DoesNotContain("LEAK_MID", File.ReadAllText(Path.Combine(result.SnapshotDirectory, "author-visible/pr.json")), StringComparison.Ordinal);
        Assert.Equal(body, Synthetic.ReadJson(Path.Combine(result.SnapshotDirectory, "eval-only/pr-raw.json")).GetProperty("body").GetString());
        Assert.Equal(Partition.BugbotStripOutcome.Unrecognised, result.Bugbot);
    }

    [Theory]
    [InlineData("commits")]
    [InlineData("reviews")]
    [InlineData("review-comments")]
    [InlineData("issue-comments")]
    public void A_list_response_that_is_not_an_array_is_refused(string which)
    {
        byte[] notArray = "{}"u8.ToArray();
        SnapshotInput input = which switch
        {
            "commits" => Synthetic.Input() with { CommitsJson = notArray },
            "reviews" => Synthetic.Input() with { ReviewsJson = notArray },
            "review-comments" => Synthetic.Input() with { ReviewCommentsJson = notArray },
            _ => Synthetic.Input() with { IssueCommentsJson = notArray },
        };
        using var temp = new TempDir();
        SnapshotException ex = Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, input));
        Assert.Contains("is not an array", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_non_string_body_is_refused()
    {
        JsonObject pr = Synthetic.PullRequest();
        pr["body"] = 5;
        using var temp = new TempDir();
        Assert.Throws<SnapshotException>(() => SnapshotWriter.Write(temp.Raw, Synthetic.Input(pullRequest: pr)));
    }
}
