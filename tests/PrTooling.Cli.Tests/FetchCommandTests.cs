using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;
using PrTooling.GitHub.Processes;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// WI-07 acceptance (a) to (d) for <c>prtool fetch</c>: a fake gh and a fake git behind the process
/// boundary, a temporary solution root, synthetic data only. No test starts a real process or
/// touches the network.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class FetchCommandTests : IDisposable
{
    private const string Repo = "example-org/example-repo";
    private const string HeadSha = "2222222222222222222222222222222222222222";
    private const string BaseTip = "4444444444444444444444444444444444444444";
    private const string MergeBase = "1111111111111111111111111111111111111111";
    private const string BlobBase = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string BlobHead = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Canary = "CANARY_KEY_MATERIAL_0123";

    private const string TwoFileDiff =
        "diff --git a/src/a.cs b/src/a.cs\n" +
        "index 1111111..2222222 100644\n" +
        "--- a/src/a.cs\n" +
        "+++ b/src/a.cs\n" +
        "@@ -1,2 +1,2 @@\n" +
        " line one\n" +
        "-line two\n" +
        "+line 2\n" +
        "diff --git a/certs/client.pfx b/certs/client.pfx\n" +
        "new file mode 100644\n" +
        "index 0000000..3333333\n" +
        "--- /dev/null\n" +
        "+++ b/certs/client.pfx\n" +
        "@@ -0,0 +1,1 @@\n" +
        "+" + Canary + "\n";

    private const string OneFileDiff =
        "diff --git a/src/a.cs b/src/a.cs\n" +
        "index 1111111..2222222 100644\n" +
        "--- a/src/a.cs\n" +
        "+++ b/src/a.cs\n" +
        "@@ -1,2 +1,2 @@\n" +
        " line one\n" +
        "-line two\n" +
        "+line 2\n";

    private readonly ConfigTestTree _tree = new();
    private readonly string _bin;
    private DateTimeOffset _now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    public FetchCommandTests()
    {
        _ = _tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);
        _ = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.SolutionRoot, "fixtures"));
        _bin = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "bin"));
        File.WriteAllText(Path.Combine(_bin, "gh"), string.Empty);
        File.WriteAllText(Path.Combine(_bin, "git"), string.Empty);
    }

    public void Dispose() => _tree.Dispose();

    private string Raw => Path.Combine(_tree.SolutionRoot, "fixtures", "raw");

    private string SnapshotDirectory => Path.Combine(Raw, "example-org", "example-repo", "7");

    private sealed class Clock(Func<DateTimeOffset> now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now();
    }

    private sealed record Scenario
    {
        public string Diff { get; init; } = TwoFileDiff;

        public int ChangedFiles { get; init; } = 2;

        public int CommitsReported { get; init; } = 2;

        public int CommitsReturned { get; init; } = 2;

        /// <summary>gh pr diff: null for success, otherwise the failing exit code.</summary>
        public int? DiffExit { get; init; }

        /// <summary>What the fake git prints for the diff.</summary>
        public string GitDiff { get; init; } = TwoFileDiff;

        public bool Authenticated { get; init; } = true;

        /// <summary>Return the commits as two pages written back to back (<c>][</c>), as gh --paginate does.</summary>
        public bool PagedCommits { get; init; }

        /// <summary>The head SHA the second read of pulls/{n} reports (null: unchanged).</summary>
        public string? HeadAtEnd { get; init; }
    }

    private int _pullReads;

    private static ProcessResult Ok(string stdout) => new(ProcessOutcome.Exited, 0, stdout, string.Empty);

    private static ProcessResult Fail(int code, string stderr = "boom") => new(ProcessOutcome.Exited, code, string.Empty, stderr);

    private static string Commits(int count, int start = 0)
    {
        var array = new JsonArray();
        for (int i = start; i < start + count; i++)
        {
            array.Add(new JsonObject
            {
                ["sha"] = i.ToString("x40", System.Globalization.CultureInfo.InvariantCulture),
                ["commit"] = new JsonObject
                {
                    ["message"] = "Change " + i,
                    ["author"] = new JsonObject { ["date"] = "2026-12-01T10:00:00Z" },
                    ["committer"] = new JsonObject { ["date"] = "2026-12-01T10:00:00Z" },
                },
            });
        }

        return array.ToJsonString();
    }

    private ProcessResult Handle(Scenario s, ProcessRequest r)
    {
        string args = string.Join(' ', r.Arguments);
        if (r.FileName.EndsWith("/git", StringComparison.Ordinal))
        {
            if (r.Arguments[0] == "--version")
            {
                return Ok("git version 2.47.1\n");
            }

            if (args.Contains(" diff ", StringComparison.Ordinal))
            {
                return Ok(s.GitDiff);
            }

            if (args.Contains(" cat-file ", StringComparison.Ordinal))
            {
                return Ok(args.Contains(HeadSha + ":", StringComparison.Ordinal) ? "line one\nline 2\n" : "line one\nline two\n");
            }

            return Ok(string.Empty);
        }

        if (r.Arguments[0] == "--version")
        {
            return Ok("gh version 2.99.0 (2026-01-01)\n");
        }

        if (r.Arguments[0] == "auth")
        {
            return s.Authenticated ? Ok(string.Empty) : Fail(1, "not logged in");
        }

        if (r.Arguments[0] == "pr" && r.Arguments[1] == "diff")
        {
            return s.DiffExit is { } code ? Fail(code, "diff too large") : Ok(s.Diff);
        }

        string endpoint = r.Arguments[1];
        string tail = endpoint["repos/example-org/example-repo".Length..];
        if (tail == "/pulls/7")
        {
            return Ok(new JsonObject
            {
                ["number"] = 7,
                ["title"] = "Example change",
                ["body"] = "An example.",
                ["commits"] = s.CommitsReported,
                ["changed_files"] = s.ChangedFiles,
                ["head"] = new JsonObject { ["sha"] = ++_pullReads > 1 && s.HeadAtEnd is not null ? s.HeadAtEnd : HeadSha },
                ["base"] = new JsonObject { ["sha"] = BaseTip },
            }.ToJsonString());
        }

        if (tail.StartsWith("/compare/", StringComparison.Ordinal))
        {
            return Ok(new JsonObject { ["merge_base_commit"] = new JsonObject { ["sha"] = MergeBase } }.ToJsonString());
        }

        if (tail.StartsWith("/pulls/7/commits", StringComparison.Ordinal))
        {
            return Ok(s.PagedCommits ? Commits(1) + Commits(1, start: 1) : Commits(s.CommitsReturned));
        }

        if (tail.StartsWith("/pulls/7/reviews", StringComparison.Ordinal) || tail.StartsWith("/pulls/7/comments", StringComparison.Ordinal) || tail.StartsWith("/issues/7/comments", StringComparison.Ordinal))
        {
            return Ok("[]");
        }

        if (tail.StartsWith("/git/trees/", StringComparison.Ordinal))
        {
            string blob = tail.Contains(HeadSha, StringComparison.Ordinal) ? BlobHead : BlobBase;
            return Ok(new JsonObject
            {
                ["truncated"] = false,
                ["tree"] = new JsonArray(new JsonObject { ["path"] = "src/a.cs", ["type"] = "blob", ["sha"] = blob }),
            }.ToJsonString());
        }

        if (tail.StartsWith("/git/blobs/", StringComparison.Ordinal))
        {
            string text = tail.EndsWith(BlobHead, StringComparison.Ordinal) ? "line one\nline 2\n" : "line one\nline two\n";
            return Ok(new JsonObject { ["encoding"] = "base64", ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) }.ToJsonString());
        }

        return Fail(1, "unexpected endpoint");
    }

    private async Task<(int ExitCode, string Output, string Error, FakeProcessRunner Runner)> RunAsync(Scenario scenario, string reference = "example-org/example-repo#7", bool force = false, string? currentDirectory = null, string? diffVia = null)
    {
        var runner = new FakeProcessRunner(r => Handle(scenario, r));
        CliHost host = _tree.Host(runner, currentDirectory ?? _tree.Root) with { Clock = new Clock(() => _now) };

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        List<string> argList = ["fetch", reference];
        if (force)
        {
            argList.Add("--force");
        }

        if (diffVia is not null)
        {
            argList.AddRange(["--diff-via", diffVia]);
        }

        string[] args = [.. argList];
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, n => n == "PATH" ? _bin : null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"), runner);
    }

    private JsonElement Manifest()
    {
        using JsonDocument d = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(SnapshotDirectory, "manifest.json")));
        return d.RootElement.Clone();
    }

    [Fact]
    public async Task A_PR_is_fetched_and_the_snapshot_is_written_and_readable()
    {
        (int exit, string output, string error, FakeProcessRunner runner) = await RunAsync(new Scenario());

        Assert.Equal(0, exit);
        Assert.StartsWith("ok: wrote ", output, StringComparison.Ordinal);
        Assert.StartsWith("prtool: config ", error, StringComparison.Ordinal);
        Assert.Contains("allowedRepositories=[example-org/example-repo]", error, StringComparison.Ordinal);
        Assert.Equal("gh-pr-diff", Manifest().GetProperty("diffSource").GetProperty("method").GetString());
        Assert.Equal(MergeBase, Manifest().GetProperty("prRef").GetProperty("baseSha").GetString());
        Assert.Equal(HeadSha, Manifest().GetProperty("prRef").GetProperty("headSha").GetString());

        // The real reader opens it and the diff parses with the file count GitHub reported.
        IAuthorVisibleSnapshotReader snapshot = AuthorVisibleSnapshot.Open(SnapshotDirectory);
        DiffParseResult parsed = DiffParser.Parse(snapshot.ReadDiff().Span);
        Assert.True(parsed.Succeeded);
        Assert.Equal(2, parsed.Diff!.Files.Count);
        Assert.Equal("line one\nline 2\n", Encoding.UTF8.GetString(snapshot.TryReadFile(Side.Head, "src/a.cs")!));
        Assert.Equal("line one\nline two\n", Encoding.UTF8.GetString(snapshot.TryReadFile(Side.Base, "src/a.cs")!));

        // The config line is on stderr before the first gh call; no git process, no pr view, no token on argv.
        Assert.DoesNotContain(runner.Requests, r => r.FileName.EndsWith("/git", StringComparison.Ordinal));
        Assert.DoesNotContain(runner.Requests, r => r.Arguments.Count > 1 && r.Arguments[0] == "pr" && r.Arguments[1] == "view");
        Assert.DoesNotContain(runner.Requests.SelectMany(q => q.Arguments), a => a.Contains("ghp_", StringComparison.Ordinal) || a.Contains("Authorization", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Excluded_files_are_absent_and_listed_in_the_manifest()
    {
        (int exit, _, _, FakeProcessRunner runner) = await RunAsync(new Scenario());

        Assert.Equal(0, exit);
        JsonElement excluded = Manifest().GetProperty("excludedFiles");
        Assert.Contains(excluded.EnumerateArray(), e => e.GetProperty("path").GetString() == "certs/client.pfx" && e.GetProperty("reason").GetString() == "key-material-extension");
        Assert.DoesNotContain(Directory.EnumerateFiles(SnapshotDirectory, "*", SearchOption.AllDirectories), f => f.Contains("client.pfx", StringComparison.Ordinal));
        Assert.DoesNotContain(Canary, File.ReadAllText(Path.Combine(SnapshotDirectory, "author-visible", "diff.patch")), StringComparison.Ordinal);
        Assert.DoesNotContain(runner.Requests.SelectMany(q => q.Arguments), a => a.Contains("client.pfx", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Diff_via_git_uses_the_git_method_even_when_gh_would_have_worked()
    {
        (int exit, _, string error, FakeProcessRunner runner) = await RunAsync(new Scenario(), diffVia: "git");

        Assert.Equal(0, exit);
        JsonElement source = Manifest().GetProperty("diffSource");
        Assert.Equal("git", source.GetProperty("method").GetString());
        Assert.Equal("requested", source.GetProperty("reason").GetString());
        Assert.Contains("--diff-via git", error, StringComparison.Ordinal);
        Assert.DoesNotContain(runner.Requests, r => r.Arguments.Contains("diff") && r.FileName.EndsWith("/gh", StringComparison.Ordinal) && r.Arguments.Contains("pr"));
    }

    [Fact]
    public async Task Diff_via_gh_fails_closed_instead_of_using_git_and_writes_nothing()
    {
        (int exit, _, string error, FakeProcessRunner runner) = await RunAsync(new Scenario { DiffExit = 1 }, diffVia: "gh");

        Assert.Equal(4, exit);
        Assert.Contains("--diff-via gh forbids the git fallback", error, StringComparison.Ordinal);
        Assert.DoesNotContain(runner.Requests, r => r.FileName.EndsWith("/git", StringComparison.Ordinal));
        Assert.False(Directory.Exists(SnapshotDirectory));
    }

    [Fact]
    public async Task Diff_via_rejects_an_unknown_value_as_a_usage_error()
    {
        (int exit, _, _, FakeProcessRunner runner) = await RunAsync(new Scenario(), diffVia: "svn");

        Assert.NotEqual(0, exit);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_re_run_does_nothing_and_force_refetches()
    {
        Assert.Equal(0, (await RunAsync(new Scenario())).ExitCode);
        byte[] before = File.ReadAllBytes(Path.Combine(SnapshotDirectory, "manifest.json"));
        _now = _now.AddHours(1);

        (int exit, string output, _, FakeProcessRunner runner) = await RunAsync(new Scenario());
        Assert.Equal(0, exit);
        Assert.Contains("already fetched", output, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(Path.Combine(SnapshotDirectory, "manifest.json")));
        Assert.DoesNotContain(runner.Requests, r => r.Arguments.Count > 1 && r.Arguments[0] == "pr" && r.Arguments[1] == "diff");

        (int forced, string forcedOutput, _, _) = await RunAsync(new Scenario(), force: true);
        Assert.Equal(0, forced);
        Assert.StartsWith("ok: wrote ", forcedOutput, StringComparison.Ordinal);
        Assert.Equal("2026-12-20T10:00:00Z", Manifest().GetProperty("fetchedAt").GetString());
    }

    [Fact]
    public async Task A_snapshot_of_an_older_head_is_not_replaced_without_force()
    {
        Assert.Equal(0, (await RunAsync(new Scenario())).ExitCode);
        byte[] before = File.ReadAllBytes(Path.Combine(SnapshotDirectory, "manifest.json"));
        string manifest = Encoding.UTF8.GetString(before).Replace(HeadSha, "5555555555555555555555555555555555555555", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(SnapshotDirectory, "manifest.json"), manifest);

        (int exit, _, string error, _) = await RunAsync(new Scenario());
        Assert.Equal(FetchFailExit, exit);
        Assert.Contains("--force", error, StringComparison.Ordinal);
    }

    private const int FetchFailExit = 4;

    [Theory]
    [InlineData("truncated")]
    [InlineData("refused")]
    public async Task A_truncated_or_refused_gh_diff_falls_back_to_git_and_the_manifest_records_it(string kind)
    {
        Scenario scenario = kind == "truncated"
            ? new Scenario { Diff = OneFileDiff }
            : new Scenario { DiffExit = 1 };

        (int exit, _, _, FakeProcessRunner runner) = await RunAsync(scenario);

        Assert.Equal(0, exit);
        JsonElement source = Manifest().GetProperty("diffSource");
        Assert.Equal("git", source.GetProperty("method").GetString());
        Assert.Equal(kind, source.GetProperty("reason").GetString());
        Assert.Equal("2.47.1", source.GetProperty("gitRecipe").GetProperty("gitVersion").GetString());

        // init --bare, then exactly one fetch, never clone; touched files come from git, not the gh blob API.
        var git = runner.Requests.Where(r => r.FileName.EndsWith("/git", StringComparison.Ordinal)).ToList();
        Assert.Single(git, r => r.Arguments.Contains("init"));
        Assert.Single(git, r => r.Arguments.Contains("fetch"));
        Assert.DoesNotContain(git, r => r.Arguments.Contains("clone"));
        var fetch = git.Single(r => r.Arguments.Contains("fetch"));
        Assert.Contains("--depth=1", fetch.Arguments);
        Assert.Contains("--filter=blob:none", fetch.Arguments);
        Assert.Equal([MergeBase, HeadSha], fetch.Arguments.Skip(fetch.Arguments.ToList().IndexOf("https://github.com/example-org/example-repo.git") + 1).ToArray());
        Assert.All(git, r => Assert.Equal("0", r.Environment["GIT_TERMINAL_PROMPT"]));
        Assert.All(git.Where(r => r.Arguments[0] != "--version"), r => Assert.Contains(r.Arguments, a => a.StartsWith("core.hooksPath=", StringComparison.Ordinal)));
        Assert.DoesNotContain(runner.Requests, r => r.Arguments.Count > 1 && r.Arguments[0] == "api" && r.Arguments[1].Contains("/git/blobs/", StringComparison.Ordinal));

        // The expected count came from pulls/{n} changed_files, not gh pr view.
        Assert.DoesNotContain(runner.Requests, r => r.Arguments.Count > 1 && r.Arguments[0] == "pr" && r.Arguments[1] == "view");
        Assert.True(Directory.Exists(Path.Combine(_tree.SolutionRoot, ".prtool", "git", "example-org", "example-repo")));
    }

    [Fact]
    public async Task A_git_diff_whose_file_count_differs_from_changed_files_fails_closed()
    {
        (int exit, _, string error, _) = await RunAsync(new Scenario { DiffExit = 1, GitDiff = OneFileDiff });
        Assert.Equal(FetchFailExit, exit);
        Assert.Contains("changed file count", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Raw, "example-org")));
    }

    [Fact]
    public async Task A_commit_count_above_the_commits_fetched_fails_closed_with_no_snapshot_directory()
    {
        // F-2: 251 reported, 250 returned.
        (int exit, _, string error, _) = await RunAsync(new Scenario { CommitsReported = 251, CommitsReturned = 250 });
        Assert.Equal(FetchFailExit, exit);
        Assert.Contains("251 commits but only 250", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Raw), "not even the raw root is created");
    }

    [Fact]
    public async Task A_commit_count_equal_to_the_commits_fetched_proceeds()
    {
        (int exit, _, _, _) = await RunAsync(new Scenario { CommitsReported = 250, CommitsReturned = 250 });
        Assert.Equal(0, exit);
    }

    [Fact]
    public async Task A_repository_that_is_not_allowlisted_is_refused_before_any_process_starts()
    {
        (int exit, _, string error, FakeProcessRunner runner) = await RunAsync(new Scenario(), reference: "example-org/other-repo#7");
        Assert.Equal(2, exit);
        Assert.Contains("not on the list", error, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_bad_reference_is_a_usage_error()
    {
        (int exit, _, string error, FakeProcessRunner runner) = await RunAsync(new Scenario(), reference: "not-a-reference");
        Assert.Equal(2, exit);
        Assert.Contains("owner/repo#n", error, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task gh_not_authenticated_exits_3_and_writes_nothing()
    {
        (int exit, _, string error, _) = await RunAsync(new Scenario { Authenticated = false });
        Assert.Equal(3, exit);
        Assert.Contains("gh auth login", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Raw));
    }

    [Fact]
    public async Task A_linked_fixtures_directory_is_refused_and_nothing_is_written_outside_the_repository()
    {
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "elsewhere"));
        Directory.Delete(Path.Combine(_tree.SolutionRoot, "fixtures"));
        Directory.CreateSymbolicLink(Path.Combine(_tree.SolutionRoot, "fixtures"), elsewhere);

        (int exit, _, string error, _) = await RunAsync(new Scenario());
        Assert.Equal(2, exit);
        Assert.Contains("resolves to", error, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    [Fact]
    public async Task A_linked_raw_directory_is_refused()
    {
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "elsewhere"));
        Directory.CreateSymbolicLink(Raw, elsewhere);

        (int exit, _, _, _) = await RunAsync(new Scenario());
        Assert.Equal(2, exit);
        Assert.Empty(Directory.EnumerateFileSystemEntries(elsewhere));
    }

    [Fact]
    public async Task The_eval_only_partition_exists_but_the_author_reader_cannot_reach_it()
    {
        Assert.Equal(0, (await RunAsync(new Scenario())).ExitCode);
        Assert.True(File.Exists(Path.Combine(SnapshotDirectory, "eval-only", "reviews.json")));
        Assert.True(File.Exists(Path.Combine(SnapshotDirectory, "eval-only", "post-review-commits.json")));
        Assert.Equal(JsonValueKind.Null, Manifest().GetProperty("firstReviewAt").ValueKind);
    }

    [Fact]
    public async Task Paginated_lists_are_read_with_paginate_never_slurp_and_back_to_back_pages_are_joined()
    {
        (int exit, _, _, FakeProcessRunner runner) = await RunAsync(new Scenario { PagedCommits = true });

        Assert.Equal(0, exit);
        ProcessRequest[] commitReads = [.. runner.Requests.Where(r => r.Arguments.Count > 1 && r.Arguments[0] == "api" && r.Arguments[1].Contains("/pulls/7/commits", StringComparison.Ordinal))];
        ProcessRequest read = Assert.Single(commitReads);
        Assert.Contains("--paginate", read.Arguments);
        Assert.DoesNotContain(runner.Requests.SelectMany(r => r.Arguments), a => a.Contains("--slurp", StringComparison.Ordinal));

        // Both pages reached the snapshot: the first page's commit and the second page's.
        string commits = File.ReadAllText(Path.Combine(SnapshotDirectory, "author-visible", "commits.json"));
        Assert.Contains(0.ToString("x40", System.Globalization.CultureInfo.InvariantCulture), commits, StringComparison.Ordinal);
        Assert.Contains(1.ToString("x40", System.Globalization.CultureInfo.InvariantCulture), commits, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_snapshot_root_is_the_canonical_solution_root_whatever_the_current_directory_is()
    {
        string elsewhere = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "elsewhere"));
        string decoyRaw = ConfigTestTree.CreatePrivateDirectory(Path.Combine(elsewhere, "fixtures", "raw"));
        string original = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(elsewhere);
        try
        {
            Assert.Equal("elsewhere", Path.GetFileName(Directory.GetCurrentDirectory()));

            (int exit, _, _, _) = await RunAsync(new Scenario(), currentDirectory: Directory.GetCurrentDirectory());

            Assert.Equal(0, exit);
            Assert.True(File.Exists(Path.Combine(SnapshotDirectory, "manifest.json")));
            Assert.Empty(Directory.EnumerateFileSystemEntries(decoyRaw));
            Assert.False(Directory.Exists(Path.Combine(elsewhere, ".prtool")));
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
        }
    }

    [Fact]
    public async Task A_head_that_moves_during_the_fetch_fails_closed_and_writes_nothing()
    {
        (int exit, _, string error, _) = await RunAsync(new Scenario { HeadAtEnd = "5555555555555555555555555555555555555555" });

        Assert.Equal(FetchFailExit, exit);
        Assert.Contains("moved", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Raw));
    }

    [Fact]
    public async Task The_PR_body_is_stored_as_fetched_with_no_block_removed()
    {
        Assert.Equal(0, (await RunAsync(new Scenario())).ExitCode);
        using JsonDocument pr = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(SnapshotDirectory, "author-visible", "pr.json")));
        Assert.Equal("An example.", pr.RootElement.GetProperty("body").GetString());
    }
}
