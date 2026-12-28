using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Intervals;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// Adversarial and model-based tests for the range route and the progress file (docs/design/range-review.md). Seeded generators
/// with fixed seeds (the repo has no property library); every message carries the seed. Shares the fixture of <see cref="StoryServerTests"/>.
/// </summary>
public sealed partial class StoryServerTests
{
    private static readonly bool[] UnitToggles = [true, false, true];

    private const string Pr43Ranges = "/api/review/example-org/example-repo/43/ranges";

    private string Progress43 => Path.Combine(_reviews, "example-org", "example-repo", "43", "progress.json");

    private async Task<(HttpStatusCode Status, JsonNode Body)> RangeAtAsync(string cookie, string url, string body)
    {
        HttpResponseMessage response = await PostAsync(cookie, body, url);
        return (response.StatusCode, await JsonAsync(response));
    }

    /// <summary>A second snapshot (PR 43) whose touched files are given, so that base-side files and hundreds of files exist.</summary>
    private void WriteSnapshot43(IReadOnlyList<TouchedFile> files)
    {
        PrRef pr = new() { Owner = "example-org", Repo = "example-repo", Number = 43, BaseSha = ExamplePrRef.BaseSha, HeadSha = ExamplePrRef.HeadSha };
        var input = new SnapshotInput
        {
            PrRef = pr,
            FetchedAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero),
            ToolVersion = "0.1.0",
            DiffSource = DiffSource.GhPrDiff,
            PullRequestJson = Encoding.UTF8.GetBytes("""{"number":43,"title":"Second","body":"Another change.","commits":0}"""),
            CommitsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewCommentsJson = Encoding.UTF8.GetBytes("[]"),
            IssueCommentsJson = Encoding.UTF8.GetBytes("[]"),
            Diff = new ExcludedDiff(File.ReadAllText(SchemaFile("examples/prstory.example.diff")), []),
            Files = files,
        };
        SnapshotWriter.Write(_raw, input);
    }

    private static string Lines(int count) => string.Join('\n', Enumerable.Range(1, count).Select(i => $"l{i}")) + "\n";

    private static ReviewedRanges ParseSavedRanges(string file)
    {
        JsonNode saved = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.True(ReviewedRanges.TryParse(saved["reviewedRanges"], out ReviewedRanges? ranges, out string error), $"the saved file does not pass the strict reader: {error}");
        return ranges;
    }

    private static List<LineSpan> SpansOf(JsonNode ranges) => [.. ranges.AsArray().Select(r => new LineSpan(r![0]!.GetValue<int>(), r[1]!.GetValue<int>()))];

    // ---- parallel interleavings against a sequential model ----

    [Fact]
    public async Task Parallel_chains_of_marks_unmarks_and_unit_marks_end_in_the_state_a_sequential_model_predicts()
    {
        const int Seed = 20261230;
        const int Blocks = 20;
        const int BlockSize = 10;
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "big.txt", Lines(Blocks * BlockSize));
        string cookie = await LoginAsync();
        var random = new Random(Seed);

        // Each chain owns one block of lines and runs its ops in order; chains run in parallel with each other and with unit toggles.
        // Ops of different chains touch different lines, so they commute and the sequential model is exact.
        var model = new bool[(Blocks * BlockSize) + 2];
        var chains = new List<Task>();
        for (int b = 0; b < Blocks; b++)
        {
            int start = (b * BlockSize) + 1;
            var script = new List<(bool Mark, int From, int To)>();
            for (int s = 0; s < 8; s++)
            {
                int from = random.Next(start, start + BlockSize);
                int to = random.Next(from, start + BlockSize);
                bool mark = random.Next(3) != 0;
                script.Add((mark, from, to));
                for (int l = from; l <= to; l++)
                {
                    model[l] = mark;
                }
            }

            chains.Add(Task.Run(async () =>
            {
                foreach ((bool mark, int from, int to) in script)
                {
                    (HttpStatusCode status, JsonNode body) = await RangeAsync(cookie, RangeBody(mark ? "mark" : "unmark", "big.txt", from, to));
                    Assert.Equal(HttpStatusCode.OK, status);
                    Assert.True(LineRanges.IsCanonical(SpansOf(body["ranges"]!), out _), $"seed {Seed}: response not canonical: {body["ranges"]}");
                }
            }, TestContext.Current.CancellationToken));
        }

        // Unit toggles: hunk on, off, on; the file unit toggled in parallel with the range chains.
        chains.Add(Task.Run(async () =>
        {
            foreach (bool to in UnitToggles)
            {
                Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Mark("hunk", "h1-4f018df856fca1c3", to))).StatusCode);
            }
        }, TestContext.Current.CancellationToken));

        await Task.WhenAll(chains);

        var expected = new List<LineSpan>();
        for (int l = 1; l <= Blocks * BlockSize; l++)
        {
            if (model[l])
            {
                int s = l;
                while (model[l + 1])
                {
                    l++;
                }

                expected.Add(new LineSpan(s, l));
            }
        }

        JsonNode story = await StoryAsync(cookie);
        Assert.Equal(1, Reviewed(story));
        List<LineSpan> actual = expected.Count == 0 ? [] : SpansOf(Assert.Single(story["reviewedRanges"]!.AsArray())!["ranges"]!);
        Assert.Equal(expected, actual);
        Assert.Equal(expected.Count == 0 ? 0 : 1, ParseSavedRanges(ProgressFile).Files);
        Assert.Single(JsonNode.Parse(File.ReadAllText(ProgressFile))!["reviewedUnits"]!.AsArray());
    }

    [Fact]
    public async Task Fully_overlapping_parallel_ops_always_leave_a_canonical_strictly_readable_state_and_every_mark_is_seen_by_a_final_unmark()
    {
        const int Seed = 20261231;
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "big.txt", Lines(60));
        string cookie = await LoginAsync();
        var random = new Random(Seed);
        var tasks = new List<Task<(HttpStatusCode Status, JsonNode Body)>>();
        for (int i = 0; i < 80; i++)
        {
            int from = random.Next(1, 61);
            tasks.Add(RangeAsync(cookie, RangeBody(random.Next(2) == 0 ? "mark" : "unmark", "big.txt", from, random.Next(from, 61))));
        }

        (HttpStatusCode Status, JsonNode Body)[] results = await Task.WhenAll(tasks);

        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.Status));
        Assert.All(results, r =>
        {
            Assert.True(LineRanges.IsCanonical(SpansOf(r.Body["ranges"]!), out _), $"seed {Seed}: {r.Body}");
            Assert.Equal(LineRanges.Coverage(SpansOf(r.Body["ranges"]!)), r.Body["reviewedLines"]!.GetValue<long>());
        });
        ReviewedRanges saved = ParseSavedRanges(ProgressFile);
        JsonNode story = await StoryAsync(cookie);
        Assert.False(story["stale"]!.GetValue<bool>());
        Assert.Equal(saved.Files, story["reviewedRanges"]!.AsArray().Count);

        (_, JsonNode cleared) = await RangeAsync(cookie, RangeBody("unmark", "big.txt", 1, 60));
        Assert.Equal(0, cleared["totals"]!["files"]!.GetValue<int>());
    }

    // ---- the progress file: tamper, truncation, reset ----

    private async Task<(string Cookie, string Fingerprint)> LoginWithFingerprintAsync()
    {
        string cookie = await LoginAsync();
        return (cookie, (await StoryAsync(cookie))["fingerprint"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_progress_file_cut_at_any_point_is_never_a_server_error_and_the_next_mark_repairs_it()
    {
        (string cookie, _) = await LoginWithFingerprintAsync();
        await RangeAsync(cookie, RangeBody("mark", Touched, 1, 2));
        await RangeAsync(cookie, RangeBody("mark", Touched, 4, 5));
        await PostAsync(cookie, Mark("hunk", "h1-4f018df856fca1c3"));
        byte[] whole = File.ReadAllBytes(ProgressFile);
        string directory = Path.GetDirectoryName(ProgressFile)!;

        // Every prefix up to a stride, plus the last 40 bytes one by one (where the closing brackets are).
        var cuts = Enumerable.Range(0, whole.Length - 1).Where(n => n % 17 == 0 || n > whole.Length - 40).ToList();
        foreach (int cut in cuts)
        {
            File.WriteAllBytes(ProgressFile, whole[..cut]);

            HttpResponseMessage read = await GetAsync(StoryApiUrl, cookie);
            Assert.True(read.StatusCode == HttpStatusCode.OK, $"cut at {cut}: GET gave {(int)read.StatusCode}");
            JsonNode story = await JsonAsync(read);
            Assert.True(story["stale"]!.GetValue<bool>(), $"cut at {cut}: a truncated file must be stale");
            Assert.Empty(story["reviewedRanges"]!.AsArray());
            Assert.Equal(0, Reviewed(story));

            (HttpStatusCode status, JsonNode body) = await RangeAsync(cookie, RangeBody("mark", Touched, 3, 3));
            Assert.True(status == HttpStatusCode.OK, $"cut at {cut}: POST gave {(int)status}");
            Assert.Equal("3-3", Spans(body));
            Assert.False((await StoryAsync(cookie))["stale"]!.GetValue<bool>());
            _ = ParseSavedRanges(ProgressFile);
        }

        // The damaged files were moved aside, not lost and not applied.
        Assert.NotEmpty(Directory.GetFiles(directory, "progress.stale-*.json"));
    }

    public static TheoryData<string> TamperedProgressFiles() => new()
    {
        string.Empty,
        "null",
        "[]",
        "7",
        "\"text\"",
        "{}",
        """{"diffFingerprint":5,"reviewedUnits":[]}""",
        """{"diffFingerprint":"FP","reviewedUnits":[],"reviewedRanges":"x"}""",
        """{"diffFingerprint":"FP","reviewedUnits":[],"reviewedRanges":7}""",
        """{"diffFingerprint":"FP","reviewedUnits":[],"reviewedRanges":[null]}""",
        """{"diffFingerprint":"FP","reviewedUnits":[],"reviewedRanges":[[]]}""",
        """{"diffFingerprint":"FP","reviewedUnits":[],"reviewedRanges":[{"path":"a.cs","side":"head","ranges":[[1,2],[2,3]]}]}""",
        """{"diffFingerprint":"FP","reviewedUnits":[],"reviewedRanges":[{"path":"a.cs","side":"head","ranges":[[1,99999999999]]}]}""",
        """{"diffFingerprint":"FP","reviewedUnits":[],"reviewedRanges":[{"path":"a.cs","side":"head","ranges":[[1,2]]},{"path":"a.cs","side":"head","ranges":[[5,6]]}]}""",
        "\uFEFF{\"diffFingerprint\":\"FP\",\"reviewedUnits\":[]}x",
    };

    [Theory]
    [MemberData(nameof(TamperedProgressFiles))]
    public async Task A_tampered_progress_file_is_stale_never_applied_and_never_a_server_error(string template)
    {
        (string cookie, string fingerprint) = await LoginWithFingerprintAsync();
        _tree.WriteFile(ProgressFile, template.Replace("FP", fingerprint, StringComparison.Ordinal));

        HttpResponseMessage read = await GetAsync(StoryApiUrl, cookie);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        JsonNode story = await JsonAsync(read);
        Assert.True(story["stale"]!.GetValue<bool>());
        Assert.Empty(story["reviewedRanges"]!.AsArray());
        Assert.Equal(0, Reviewed(story));
        (HttpStatusCode status, JsonNode body) = await RangeAsync(cookie, RangeBody("mark", Touched, 2, 2));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("2-2", Spans(body));
        _ = ParseSavedRanges(ProgressFile);
        Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(ProgressFile)!, "progress.stale-*.json"));
    }

    [Fact]
    public async Task A_wrong_typed_reviewed_units_is_moved_aside_like_any_other_tamper()
    {
        foreach (string units in new[] { "[1,2]", "{}" })
        {
            (string cookie, string fingerprint) = await LoginWithFingerprintAsync();
            _tree.WriteFile(ProgressFile, $$"""{"diffFingerprint":"{{fingerprint}}","reviewedUnits":{{units}}}""");
            Assert.True((await StoryAsync(cookie))["stale"]!.GetValue<bool>());
            Assert.Equal(HttpStatusCode.OK, (await RangeAsync(cookie, RangeBody("mark", Touched, 2, 2))).Status);
            Assert.NotEmpty(Directory.GetFiles(Path.GetDirectoryName(ProgressFile)!, "progress.stale-*.json"));
            File.Delete(ProgressFile);
        }
    }

    [Fact]
    public async Task A_progress_file_with_a_repeated_member_name_is_stale_and_not_a_server_error()
    {
        // JsonNode parses objects lazily, so the duplicate surfaces as an ArgumentException when a member is read.
        (string cookie, string fingerprint) = await LoginWithFingerprintAsync();
        _tree.WriteFile(ProgressFile, $$"""{"diffFingerprint":"{{fingerprint}}","reviewedUnits":[],"reviewedUnits":["h1-4f018df856fca1c3"]}""");

        HttpResponseMessage read = await GetAsync(StoryApiUrl, cookie);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.True((await JsonAsync(read))["stale"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, (await RangeAsync(cookie, RangeBody("mark", Touched, 2, 2))).Status);
    }

    [Fact]
    public async Task A_progress_file_with_a_repeated_member_name_inside_reviewed_ranges_is_stale_and_not_a_server_error()
    {
        (string cookie, string fingerprint) = await LoginWithFingerprintAsync();
        _tree.WriteFile(ProgressFile, $$"""{"diffFingerprint":"{{fingerprint}}","reviewedUnits":[],"reviewedRanges":[{"path":"a.cs","side":"head","path":"b.cs","ranges":[[1,2]]}]}""");

        HttpResponseMessage read = await GetAsync(StoryApiUrl, cookie);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.True((await JsonAsync(read))["stale"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, (await RangeAsync(cookie, RangeBody("mark", Touched, 2, 2))).Status);
    }

    [Fact]
    public async Task A_progress_file_over_the_size_limit_is_stale_and_a_link_is_never_followed()
    {
        (string cookie, string fingerprint) = await LoginWithFingerprintAsync();
        _tree.WriteFile(ProgressFile, $$"""{"diffFingerprint":"{{fingerprint}}","reviewedUnits":[],"pad":"{{new string('x', 4 * 1024 * 1024)}}"}""");
        Assert.True((await StoryAsync(cookie))["stale"]!.GetValue<bool>());

        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string outside = Path.Combine(_tree.Root, "outside.json");
        File.WriteAllText(outside, $$"""{"diffFingerprint":"{{fingerprint}}","reviewedUnits":[],"reviewedRanges":[{"path":"a.cs","side":"head","repo":null,"sha":null,"ranges":[[1,2]]}]}""");
        File.Delete(ProgressFile);
        File.CreateSymbolicLink(ProgressFile, outside);

        JsonNode story = await StoryAsync(cookie);

        Assert.True(story["stale"]!.GetValue<bool>());
        Assert.Empty(story["reviewedRanges"]!.AsArray());
        string before = File.ReadAllText(outside);
        HttpStatusCode status = (await RangeAsync(cookie, RangeBody("mark", Touched, 1, 1))).Status;
        Assert.Equal(before, File.ReadAllText(outside));
        Assert.NotEqual(HttpStatusCode.InternalServerError, status);
    }

    [Fact]
    public async Task A_changed_diff_discards_every_files_ranges_keeps_them_aside_and_leaves_another_prs_progress_alone()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/Notes.md", "a\nb\nc\n");
        (string cookie, _) = await LoginWithFingerprintAsync();
        await RangeAsync(cookie, RangeBody("mark", Touched, 1, 3));
        await RangeAsync(cookie, RangeBody("mark", "docs/Notes.md", 1, 2));
        await PostAsync(cookie, Mark("hunk", "h1-4f018df856fca1c3"));

        // Another PR's progress file: written by hand, byte-for-byte compared afterwards.
        string other = Path.Combine(_reviews, "example-org", "example-repo", "99", "progress.json");
        const string OtherContent = """{"schemaVersion":"1.1","kind":"prtool-review-progress","diffFingerprint":"dfp1-other","reviewedUnits":[],"reviewedRanges":[{"path":"z.cs","side":"head","repo":null,"sha":null,"ranges":[[1,9]]}],"updatedAt":"2026-12-01T00:00:00Z"}""";
        _tree.WriteFile(other, OtherContent);

        JsonNode saved = JsonNode.Parse(File.ReadAllText(ProgressFile))!;
        saved["diffFingerprint"] = "dfp1-" + new string('0', 64);
        string tampered = saved.ToJsonString();
        File.WriteAllText(ProgressFile, tampered);

        JsonNode story = await StoryAsync(cookie);
        Assert.True(story["stale"]!.GetValue<bool>());
        Assert.Empty(story["reviewedRanges"]!.AsArray());
        Assert.Equal(0, Reviewed(story));

        (_, JsonNode marked) = await RangeAsync(cookie, RangeBody("mark", Touched, 6, 6));
        Assert.Equal(1, marked["totals"]!["files"]!.GetValue<int>());
        Assert.Equal(1, marked["totals"]!["ranges"]!.GetValue<int>());
        string aside = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(ProgressFile)!, "progress.stale-*.json"));
        Assert.Equal(tampered, File.ReadAllText(aside));
        Assert.Equal(OtherContent, File.ReadAllText(other));
        Assert.Empty(JsonNode.Parse(File.ReadAllText(ProgressFile))!["reviewedUnits"]!.AsArray());
    }

    // ---- keys ----

    [Fact]
    public async Task Every_spelling_of_the_pr_repo_and_its_head_sha_lands_on_the_one_key_and_a_bad_sha_spelling_is_refused()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/Notes.md", Lines(40));
        string cookie = await LoginAsync();
        string[] spellings = ["example-org/example-repo", "Example-Org/Example-Repo", "EXAMPLE-ORG/EXAMPLE-REPO", "example-org/Example-repo", "EXAMPLE-org/example-REPO"];
        var random = new Random(20270101);
        var model = new bool[42];
        for (int i = 0; i < 60; i++)
        {
            int from = random.Next(1, 41);
            int to = random.Next(from, 41);
            bool mark = random.Next(3) != 0;
            for (int l = from; l <= to; l++)
            {
                model[l] = mark;
            }

            string? repo = random.Next(3) == 0 ? null : spellings[random.Next(spellings.Length)];
            string? sha = repo is null ? null : ExamplePrRef.HeadSha;
            (HttpStatusCode status, JsonNode body) = await RangeAsync(cookie, RangeBody(mark ? "mark" : "unmark", "docs/Notes.md", from, to, repo: repo, sha: sha));
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("example-org/example-repo", body["repo"]!.GetValue<string>());
            Assert.Equal(ExamplePrRef.HeadSha, body["sha"]!.GetValue<string>());
        }

        Assert.True((await StoryAsync(cookie))["reviewedRanges"]!.AsArray().Count <= 1);
        ReviewedRanges saved = ParseSavedRanges(ProgressFile);
        Assert.Equal(model.Count(b => b), saved.Lines);
        Assert.True(saved.Files <= 1);

        string upperSha = ExamplePrRef.HeadSha.ToUpperInvariant().Replace("2", "A", StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, (await RangeAsync(cookie, RangeBody("mark", "docs/Notes.md", 1, 1, repo: "example-org/example-repo", sha: upperSha))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RangeAsync(cookie, RangeBody("mark", "docs/Notes.md", 1, 1, repo: "example-org/example-repo", sha: ExamplePrRef.HeadSha[..39]))).Status);
    }

    [Fact]
    public async Task A_path_that_differs_only_in_case_never_marks_the_cached_file_under_a_second_key()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/Notes.md", Lines(5));
        string cookie = await LoginAsync();
        await RangeAsync(cookie, RangeBody("mark", "docs/Notes.md", 1, 1));

        (HttpStatusCode status, _) = await RangeAsync(cookie, RangeBody("mark", "docs/notes.md", 3, 3));
        (HttpStatusCode upper, _) = await RangeAsync(cookie, RangeBody("mark", "DOCS/NOTES.MD", 4, 4));

        // Either refused (404), or, on a case-insensitive file system, resolved to the one stored spelling: never a second key for one file.
        Assert.True((await StoryAsync(cookie))["reviewedRanges"]!.AsArray().Count == 1, $"case variants made a second key (statuses {(int)status}, {(int)upper})");
    }

    [Fact]
    public async Task Head_and_base_sides_of_one_path_are_separate_keys_and_unmarking_one_leaves_the_other()
    {
        WriteSnapshot43(
        [
            new TouchedFile(Side.Head, "src/Both.cs", Encoding.UTF8.GetBytes(Lines(10))),
            new TouchedFile(Side.Base, "src/Both.cs", Encoding.UTF8.GetBytes(Lines(8))),
        ]);
        string cookie = await LoginAsync();

        (HttpStatusCode headStatus, JsonNode head) = await RangeAtAsync(cookie, Pr43Ranges, RangeBody("mark", "src/Both.cs", 1, 4));
        (HttpStatusCode baseStatus, JsonNode baseBody) = await RangeAtAsync(cookie, Pr43Ranges, RangeBody("mark", "src/Both.cs", 3, 99, side: "base"));

        Assert.Equal(HttpStatusCode.OK, headStatus);
        Assert.Equal(HttpStatusCode.OK, baseStatus);
        Assert.Equal("1-4", Spans(head));
        Assert.Equal("3-8", Spans(baseBody));
        Assert.Equal(8, baseBody["totalLines"]!.GetValue<int>());
        Assert.Equal(2, baseBody["totals"]!["files"]!.GetValue<int>());
        Assert.Equal(10, baseBody["totals"]!["lines"]!.GetValue<int>());

        (_, JsonNode afterUnmark) = await RangeAtAsync(cookie, Pr43Ranges, RangeBody("unmark", "src/Both.cs", 1, 99, side: "base"));
        Assert.Equal(string.Empty, Spans(afterUnmark));
        Assert.Equal(1, afterUnmark["totals"]!["files"]!.GetValue<int>());
        (_, JsonNode headAgain) = await RangeAtAsync(cookie, Pr43Ranges, RangeBody("mark", "src/Both.cs", 4, 4));
        Assert.Equal("1-4", Spans(headAgain));
        ReviewedRanges saved = ParseSavedRanges(Progress43);
        Assert.Equal(1, saved.Files);
        Assert.Equal([new LineSpan(1, 4)], saved.Get(new RangeKey("src/Both.cs", "head", null, null)));
        Assert.Empty(saved.Get(new RangeKey("src/Both.cs", "base", null, null)));
    }

    // ---- the file cap through the route ----

    [Fact]
    public async Task Marks_in_parallel_across_more_than_five_hundred_files_land_exactly_five_hundred_and_refuse_the_rest()
    {
        const int Files = 520;
        WriteSnapshot43([.. Enumerable.Range(0, Files).Select(i => new TouchedFile(Side.Head, $"src/f{i:000}.cs", Encoding.UTF8.GetBytes("a\nb\nc\n")))]);
        string cookie = await LoginAsync();
        using var gate = new SemaphoreSlim(32);

        Task<(HttpStatusCode Status, JsonNode Body)>[] posts = [.. Enumerable.Range(0, Files).Select(async i =>
        {
            await gate.WaitAsync(TestContext.Current.CancellationToken);
            try
            {
                return await RangeAtAsync(cookie, Pr43Ranges, RangeBody("mark", $"src/f{i:000}.cs", 1, 2));
            }
            finally
            {
                gate.Release();
            }
        })];
        (HttpStatusCode Status, JsonNode Body)[] results = await Task.WhenAll(posts);

        Assert.Equal(LineRanges.MaxFiles, results.Count(r => r.Status == HttpStatusCode.OK));
        Assert.Equal(Files - LineRanges.MaxFiles, results.Count(r => r.Status == HttpStatusCode.BadRequest));
        Assert.All(results.Where(r => r.Status == HttpStatusCode.BadRequest), r => Assert.Equal("limit-reached", r.Body["error"]!.GetValue<string>()));
        ReviewedRanges saved = ParseSavedRanges(Progress43);
        Assert.Equal(LineRanges.MaxFiles, saved.Files);

        // The files that landed are exactly those that were answered 200, and a marked file can still be extended at the cap.
        string[] landed = [.. saved.Entries.Select(e => e.Key.Path)];
        string[] ok = [.. results.Select((r, i) => (r, i)).Where(x => x.r.Status == HttpStatusCode.OK).Select(x => $"src/f{x.i:000}.cs").Order(StringComparer.Ordinal)];
        Assert.Equal(ok, landed);
        (HttpStatusCode extend, _) = await RangeAtAsync(cookie, Pr43Ranges, RangeBody("mark", landed[0], 3, 3));
        Assert.Equal(HttpStatusCode.OK, extend);

        // Freeing one file makes room for exactly one more.
        string refusedPath = results.Select((r, i) => (r, i)).First(x => x.r.Status == HttpStatusCode.BadRequest) is { i: var idx } ? $"src/f{idx:000}.cs" : throw new InvalidOperationException();
        Assert.Equal(HttpStatusCode.OK, (await RangeAtAsync(cookie, Pr43Ranges, RangeBody("unmark", landed[1], 1, 3))).Status);
        Assert.Equal(HttpStatusCode.OK, (await RangeAtAsync(cookie, Pr43Ranges, RangeBody("mark", refusedPath, 1, 1))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RangeAtAsync(cookie, Pr43Ranges, RangeBody("mark", landed[1], 1, 1))).Status);
        Assert.Equal(LineRanges.MaxFiles, ParseSavedRanges(Progress43).Files);
    }
}
