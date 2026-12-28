using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool files fetch</c> and <c>files list</c>, and the validator wiring: a fake gh behind the process boundary, a copy of
/// the synthetic viewer snapshot in a temporary tree. No test starts a real process or touches the network.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class FilesCommandTests : IDisposable
{
    private const string PrHead = "2222222222222222222222222222222222222222";
    private const string OtherSha = "5555555555555555555555555555555555555555";
    private const string StorePath = "src/Widgets/IWidgetStore.cs";
    private const string StoreText = "namespace Example.Widgets;\n\npublic interface IWidgetStore\n{\n    Widget Find(string name);\n}\n";

    private readonly ConfigTestTree _tree = new();
    private readonly string _bin;
    private readonly string _snapshot;

    public FilesCommandTests()
    {
        _bin = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "bin"));
        File.WriteAllText(Path.Combine(_bin, "gh"), string.Empty);
        _snapshot = Path.Combine(_tree.Root, "raw", "example-org", "example-repo", "42");
        CopyDirectory(Repo("fixtures/synthetic/viewer/fixtures/raw/example-org/example-repo/42"), _snapshot);

        // The shared viewer fixture may carry a context cache (rabbit-hole demos); these tests start with none.
        string demoCache = Path.Combine(_snapshot, "context");
        if (Directory.Exists(demoCache))
        {
            Directory.Delete(demoCache, recursive: true);
        }
    }

    public void Dispose() => _tree.Dispose();

    private static string Repo(string relative)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return Path.Combine(dir.FullName, relative);
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found.");
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }

        foreach (string directory in Directory.GetDirectories(from))
        {
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }

    private static string FileJson(string text, int? size = null, string type = "file", string encoding = "base64")
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        string base64 = Convert.ToBase64String(bytes);
        return new JsonObject
        {
            ["type"] = type,
            ["encoding"] = encoding,
            ["size"] = size ?? bytes.Length,
            ["content"] = string.Join('\n', Enumerable.Range(0, (base64.Length + 59) / 60).Select(i => base64.Substring(i * 60, Math.Min(60, base64.Length - (i * 60))))) + "\n",
            ["sha"] = "abc",
        }.ToJsonString();
    }

    private static ProcessResult Ok(string stdout) => new(ProcessOutcome.Exited, 0, stdout, string.Empty);

    private static ProcessResult Fail(string stderr = "gh: Not Found (HTTP 404)") => new(ProcessOutcome.Exited, 1, string.Empty, stderr);

    /// <summary>Answers contents reads from <paramref name="files"/> (by decoded path) and head reads with <paramref name="head"/>.</summary>
    private static FakeProcessRunner Gh(Dictionary<string, string> files, string head = OtherSha) => new(r =>
    {
        string endpoint = r.Arguments[1];
        if (endpoint.EndsWith("/commits/HEAD", StringComparison.Ordinal))
        {
            return Ok(head + "\n");
        }

        int start = endpoint.IndexOf("/contents/", StringComparison.Ordinal) + "/contents/".Length;
        string path = Uri.UnescapeDataString(endpoint[start..endpoint.IndexOf("?ref=", StringComparison.Ordinal)]);
        return files.TryGetValue(path, out string? json) ? Ok(json) : Fail();
    });

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(FakeProcessRunner runner, params string[] args)
    {
        CliHost host = _tree.Host(runner, _tree.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, n => n == "PATH" ? _bin : null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
    }

    private static string[] Fetch(string snapshot, params string[] rest) => ["files", "fetch", "--snapshot", snapshot, .. rest];

    private string ContextFile(string owner, string repo, string sha, string path) =>
        Path.Combine(_snapshot, "context", owner, repo, sha, path);

    // Default repository.

    [Fact]
    public async Task The_default_repository_is_the_PRs_at_the_manifest_head_and_the_file_is_cached_exactly()
    {
        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText) });

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, StorePath));

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, error);
        Assert.Equal($"fetched\texample-org/example-repo@{PrHead}\t{StorePath}\t{StoreText.Length}\n", output);
        ProcessRequest request = Assert.Single(gh.Requests);
        Assert.Equal(
            ["api", $"repos/example-org/example-repo/contents/{StorePath}?ref={PrHead}", "--method", "GET", "-H", "Accept: application/vnd.github.object+json"],
            request.Arguments.ToArray());
        Assert.Equal(StoreText, File.ReadAllText(ContextFile("example-org", "example-repo", PrHead, StorePath)));
    }

    [Fact]
    public async Task A_second_fetch_of_a_cached_file_makes_no_gh_call()
    {
        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText) });
        await RunAsync(gh, Fetch(_snapshot, StorePath));
        int calls = gh.Requests.Count;

        (int code, string output, _) = await RunAsync(gh, Fetch(_snapshot, StorePath));

        Assert.Equal(0, code);
        Assert.StartsWith("cached\t", output, StringComparison.Ordinal);
        Assert.Equal(calls, gh.Requests.Count);
    }

    [Fact]
    public async Task Several_paths_are_fetched_in_order_and_listed()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("A"), ["docs/b c.md"] = FileJson("# B\n") });

        (int code, string output, _) = await RunAsync(gh, Fetch(_snapshot, "a.txt", "docs/b c.md"));
        (int listCode, string list, string listError) = await RunAsync(gh, "files", "list", "--snapshot", _snapshot);

        Assert.Equal(0, code);
        Assert.Equal(2, output.TrimEnd().Split('\n').Length);
        Assert.Contains("docs/b%20c.md?ref=", gh.Requests[1].Arguments[1], StringComparison.Ordinal);
        Assert.Equal(0, listCode);
        Assert.Equal(string.Empty, listError);
        Assert.Equal($"example-org/example-repo\t{PrHead}\ta.txt\t1\nexample-org/example-repo\t{PrHead}\tdocs/b c.md\t4\n", list);
    }

    [Fact]
    public async Task The_PRs_own_repository_given_with_repo_uses_the_head_and_needs_no_resolution()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("A") });

        (int code, string output, _) = await RunAsync(gh, Fetch(_snapshot, "--repo", "Example-Org/Example-Repo", "a.txt"));

        Assert.Equal(0, code);
        Assert.DoesNotContain("source:", output, StringComparison.Ordinal);
        Assert.Single(gh.Requests);
        Assert.Contains($"?ref={PrHead}", gh.Requests[0].Arguments[1], StringComparison.Ordinal);
    }

    // Another repository.

    [Fact]
    public async Task Another_repository_with_a_ref_reads_that_commit_without_resolving_the_head()
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("x\n") });

        (int code, string output, _) = await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "--ref", OtherSha, "lib/x.cs"));

        Assert.Equal(0, code);
        ProcessRequest request = Assert.Single(gh.Requests);
        Assert.Equal($"repos/other-org/other-repo/contents/lib/x.cs?ref={OtherSha}", request.Arguments[1]);
        Assert.Contains($"source: {{ \"owner\": \"other-org\", \"repo\": \"other-repo\", \"sha\": \"{OtherSha}\" }}", output, StringComparison.Ordinal);
        Assert.Equal("x\n", File.ReadAllText(ContextFile("other-org", "other-repo", OtherSha, "lib/x.cs")));
    }

    [Fact]
    public async Task Another_repository_prints_a_re_runnable_command_with_the_pinned_ref_on_stderr_with_paths_sanitised()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("A"), ["b \u202E.txt"] = FileJson("B") });

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "a.txt", "b \u202E.txt"));

        Assert.Equal(1, code); // the bidi path is refused; the note is still printed, sanitised
        Assert.Contains($"note: to repeat exactly: prtool files fetch --snapshot {_snapshot} --repo other-org/other-repo --ref {OtherSha} a.txt b \uFFFD.txt\n", error, StringComparison.Ordinal);
        Assert.DoesNotContain('\u202E', error);

        (_, _, string own) = await RunAsync(Gh(new() { ["a.txt"] = FileJson("A") }), Fetch(_snapshot, "a.txt"));
        Assert.DoesNotContain("to repeat exactly", own, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_repository_without_a_ref_resolves_the_default_branch_head_once_and_prints_it()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("A"), ["b.txt"] = FileJson("B") });

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "a.txt", "b.txt"));

        Assert.Equal(0, code);
        Assert.Equal(3, gh.Requests.Count);
        Assert.Equal(
            ["api", "repos/other-org/other-repo/commits/HEAD", "--method", "GET", "-H", "Accept: application/vnd.github.sha"],
            gh.Requests[0].Arguments.ToArray());
        Assert.All(gh.Requests.Skip(1), r => Assert.Contains($"?ref={OtherSha}", r.Arguments[1], StringComparison.Ordinal));
        Assert.Contains($"resolved once to {OtherSha}", error, StringComparison.Ordinal);
        Assert.Contains($"\"sha\": \"{OtherSha}\"", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_head_that_is_not_a_sha_stops_before_any_contents_read()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("A") }, head: "refs/heads/main");

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "a.txt"));

        Assert.Equal(1, code);
        Assert.Contains("not a commit sha", error, StringComparison.Ordinal);
        Assert.Single(gh.Requests);
    }

    [Fact]
    public async Task A_repository_gh_cannot_read_is_refused_with_exit_1()
    {
        var gh = new FakeProcessRunner(_ => Fail("gh: Not Found (HTTP 404)"));

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/secret", "a.txt"));

        Assert.Equal(1, code);
        Assert.Contains("could not resolve", error, StringComparison.Ordinal);
    }

    // Refusals.

    [Fact]
    public async Task Refused_paths_are_reported_per_path_without_a_gh_call_and_the_rest_still_succeed()
    {
        FakeProcessRunner gh = Gh(new() { ["ok.txt"] = FileJson("ok") });

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "../etc/passwd", "ok.txt", "/abs", "a\\b", "a?b=1", "d/./e"));

        Assert.Equal(1, code);
        Assert.Single(gh.Requests);
        Assert.StartsWith("fetched\t", output, StringComparison.Ordinal);
        Assert.Equal(5, error.TrimEnd().Split('\n').Count(l => l.StartsWith("refused: ", StringComparison.Ordinal)));
        Assert.Contains("refused: ../etc/passwd: the path has a '.' or '..' segment", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_control_character_in_a_path_is_not_echoed_raw()
    {
        FakeProcessRunner gh = Gh([]);

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "a\u001b[31mb"));

        Assert.Equal(1, code);
        Assert.DoesNotContain('\u001b', error);
        Assert.Empty(gh.Requests);
    }

    public static TheoryData<string, string> BadResponses { get; } = new()
    {
        { "[{\"type\":\"file\",\"name\":\"x\"}]", "directory" },
        { "{\"type\":\"dir\",\"entries\":[]}", "dir" },
        { "{\"type\":\"symlink\",\"target\":\"../x\",\"size\":3}", "symlink" },
        { "{\"type\":\"submodule\",\"submodule_git_url\":\"https://example.invalid/x.git\",\"size\":0}", "submodule" },
        { "{\"type\":\"file\",\"size\":2097152,\"encoding\":\"none\",\"content\":\"\"}", "larger" },
        { "{\"type\":\"file\",\"size\":1048577,\"encoding\":\"base64\",\"content\":\"YQ==\"}", "larger" },
        { "{\"type\":\"file\",\"size\":1,\"encoding\":\"none\",\"content\":\"\"}", "base64" },
        { "{\"type\":\"file\",\"size\":1,\"encoding\":\"base64\"}", "base64" },
        { "{\"type\":\"file\",\"size\":1,\"encoding\":\"base64\",\"content\":\"!!!!\"}", "base64" },
        { "{\"type\":\"file\",\"size\":5,\"encoding\":\"base64\",\"content\":\"YQ==\"}", "size" },
        { "{\"type\":\"file\",\"encoding\":\"base64\",\"content\":\"YQ==\"}", "size" },
        { "{\"type\":\"File<script>\",\"size\":1}", "not a regular file" },
        { "not json", "expected JSON" },
        { "", "expected JSON" },
        { "42", "directory" },
    };

    [Theory]
    [MemberData(nameof(BadResponses))]
    public async Task A_directory_symlink_submodule_oversize_or_malformed_response_is_refused_and_nothing_is_cached(string response, string reasonPart)
    {
        FakeProcessRunner gh = Gh(new() { ["x"] = response });

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "x"));

        Assert.Equal(1, code);
        Assert.Contains("refused: x: ", error, StringComparison.Ordinal);
        Assert.Contains(reasonPart, error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_snapshot, "context")));
    }

    [Fact]
    public async Task A_binary_file_is_refused()
    {
        string binary = new JsonObject
        {
            ["type"] = "file",
            ["encoding"] = "base64",
            ["size"] = 4,
            ["content"] = Convert.ToBase64String([0x4d, 0x5a, 0x00, 0x01]),
        }.ToJsonString();
        FakeProcessRunner gh = Gh(new() { ["a.dll"] = binary });

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "a.dll"));

        Assert.Equal(1, code);
        Assert.Contains("not text", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_snapshot, "context")));
    }

    [Fact]
    public async Task A_missing_file_is_refused_with_the_gh_reason_and_exit_1()
    {
        FakeProcessRunner gh = Gh([]);

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "nope.txt"));

        Assert.Equal(1, code);
        Assert.Contains("refused: nope.txt: gh api failed (exit 1)", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_per_PR_file_cap_refuses_the_201st_file_with_a_clear_message()
    {
        FakeProcessRunner gh = new(_ => Ok(FileJson("x")));
        string[] first = [.. Enumerable.Range(0, 200).Select(i => $"f/{i}.txt")];
        await RunAsync(gh, Fetch(_snapshot, first));

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "f/over.txt"));

        Assert.Equal(1, code);
        Assert.Contains("maximum of 200 context files", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tampered_cache_stops_the_run_with_exit_1()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("A"), ["b.txt"] = FileJson("B") });
        await RunAsync(gh, Fetch(_snapshot, "a.txt"));
        File.WriteAllText(ContextFile("example-org", "example-repo", PrHead, "a.txt"), "tampered");
        int calls = gh.Requests.Count;

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "a.txt", "b.txt"));

        Assert.Equal(1, code);
        Assert.Contains("does not match", error, StringComparison.Ordinal);
        Assert.Contains("stopped", error, StringComparison.Ordinal);
        Assert.Equal(calls, gh.Requests.Count);
    }

    [Fact]
    public async Task Gh_not_installed_is_exit_2()
    {
        CliHost host = _tree.Host(Gh([]), _tree.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int code = await CliApp.RunAsync(Fetch(_snapshot, "a.txt"), stdout, stderr, _ => null, host);

        Assert.Equal(2, code);
        Assert.Contains("gh was not found", stderr.ToString(), StringComparison.Ordinal);
    }

    // Usage.

    [Fact]
    public async Task Usage_errors_exit_2_and_start_no_process()
    {
        FakeProcessRunner gh = Gh([]);

        Assert.Equal(2, (await RunAsync(gh, "files", "fetch", "a.txt")).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, "files", "fetch", "--snapshot", _snapshot)).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, "files", "fetch", "--bogus", "x")).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, "files")).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--ref", OtherSha, "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "--ref", "main", "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "--ref", OtherSha + "0", "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--repo", "not a repo", "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--repo", "a/b/c", "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, "files", "list")).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(Path.Combine(_tree.Root, "nowhere"), "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(Path.Combine(_snapshot, "author-visible"), "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, "files", "list", "--snapshot", Path.Combine(_tree.Root, "nowhere"))).ExitCode);
        Assert.Empty(gh.Requests);
    }

    [Fact]
    public async Task The_top_level_fetch_command_keeps_its_own_parse_error_code()
    {
        // The remap of parse errors to 2 applies to "files ..." only, not to the PR "fetch" command of the same name.
        (int code, _, _) = await RunAsync(Gh([]), "fetch");
        Assert.Equal(1, code);
    }

    [Fact]
    public async Task List_of_an_empty_cache_prints_a_note_and_exits_0()
    {
        (int code, string output, string error) = await RunAsync(Gh([]), "files", "list", "--snapshot", _snapshot);

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, output);
        Assert.Contains("no context files", error, StringComparison.Ordinal);
    }

    // The validator sees the cache.

    private string StoryWithContextStop(string path = StorePath, int endLine = 5, string? sourceSha = null)
    {
        JsonNode story = JsonNode.Parse(File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")))!;
        story["schemaVersion"] = "1.2";
        var anchor = new JsonObject { ["path"] = path, ["side"] = "head", ["startLine"] = 3, ["endLine"] = endLine };
        if (sourceSha is not null)
        {
            anchor["source"] = new JsonObject { ["owner"] = "other-org", ["repo"] = "other-repo", ["sha"] = sourceSha };
        }

        story["tours"]![0]!["steps"]!.AsArray().Add(new JsonObject { ["anchor"] = anchor, ["depth"] = 1, ["note"] = "The store the service calls." });
        return _tree.WriteFile(Path.Combine(_tree.Root, "work", "story.json"), story.ToJsonString());
    }

    [Fact]
    public async Task A_tour_stop_in_a_cached_context_file_validates_and_fails_before_the_fetch()
    {
        string story = StoryWithContextStop();
        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText) });

        (int before, string beforeOutput, _) = await RunAsync(gh, "validate", "--story", story, "--snapshot", _snapshot);
        Assert.Equal(1, before);
        Assert.Contains("INV-TOUR-1", beforeOutput, StringComparison.Ordinal);
        Assert.Contains("INV-ANC-2", beforeOutput, StringComparison.Ordinal);

        await RunAsync(gh, Fetch(_snapshot, StorePath));
        (int after, string afterOutput, _) = await RunAsync(gh, "validate", "--story", story, "--snapshot", _snapshot);

        Assert.Equal(0, after);
        Assert.Contains("ok: valid", afterOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_line_range_is_checked_against_the_cached_text()
    {
        string story = StoryWithContextStop(endLine: 99);
        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText) });
        await RunAsync(gh, Fetch(_snapshot, StorePath));

        (int code, string output, _) = await RunAsync(gh, "validate", "--story", story, "--snapshot", _snapshot);

        Assert.Equal(1, code);
        Assert.Contains("INV-ANC-2", output, StringComparison.Ordinal);
        Assert.Contains("after the last line", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stop_in_another_repository_validates_through_its_pinned_commit()
    {
        string story = StoryWithContextStop(path: "lib/x.cs", endLine: 3, sourceSha: OtherSha);
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("a\nb\nc\n") });

        Assert.Equal(1, (await RunAsync(gh, "validate", "--story", story, "--snapshot", _snapshot)).ExitCode);
        await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "--ref", OtherSha, "lib/x.cs"));
        Assert.Equal(0, (await RunAsync(gh, "validate", "--story", story, "--snapshot", _snapshot)).ExitCode);
    }

    [Fact]
    public async Task Coverage_story_render_and_story_edit_all_use_the_cache()
    {
        string story = StoryWithContextStop();
        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText) });
        await RunAsync(gh, Fetch(_snapshot, StorePath));

        Assert.Equal(0, (await RunAsync(gh, "coverage", "--story", story, "--snapshot", _snapshot)).ExitCode);
        string html = Path.Combine(_tree.Root, "work", "out.html");
        Assert.Equal(0, (await RunAsync(gh, "story", "render", "--story", story, "--snapshot", _snapshot, "--out", html)).ExitCode);
        string ops = _tree.WriteFile(Path.Combine(_tree.Root, "work", "ops.json"), """[{"op":"reclassify","changeIds":["c6"],"class":"supporting"}]""");
        Assert.Equal(0, (await RunAsync(gh, "story", "edit", "--story", story, "--snapshot", _snapshot, "--ops", ops)).ExitCode);
    }

    [Fact]
    public async Task A_tampered_cache_makes_validate_fail_with_exit_2_not_pass()
    {
        string story = StoryWithContextStop();
        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText) });
        await RunAsync(gh, Fetch(_snapshot, StorePath));
        File.WriteAllText(ContextFile("example-org", "example-repo", PrHead, StorePath), "x\n");

        (int code, _, string error) = await RunAsync(gh, "validate", "--story", story, "--snapshot", _snapshot);

        Assert.Equal(2, code);
        Assert.Contains("does not match", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Validate_without_any_context_cache_behaves_as_before()
    {
        string story = Path.Combine(_tree.Root, "work", "plain-story.json");
        _tree.WriteFile(story, File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")));

        (int code, string output, _) = await RunAsync(Gh([]), "validate", "--story", story, "--snapshot", _snapshot);

        Assert.Equal(0, code);
        Assert.Contains("ok: valid", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_snapshot, "context")));
    }

    // Purge.

    [Fact]
    public async Task Purge_removes_the_context_partition_with_the_snapshot()
    {
        string raw = Path.Combine(_tree.SolutionRoot, "fixtures", "raw", "example-org", "example-repo", "42");
        CopyDirectory(_snapshot, raw);
        string context = Path.Combine(raw, "context");
        _tree.WriteFile(Path.Combine(context, "index.json"), "{}");
        _tree.WriteFile(Path.Combine(context, "o", "r", PrHead, "a.txt"), "A");
        CliHost host = _tree.Host(new FakeProcessRunner(), _tree.Root) with { Input = new StringReader("purge\n") };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int code = await CliApp.RunAsync(["purge"], stdout, stderr, _ => null, host);

        Assert.Equal(0, code);
        Assert.False(Directory.Exists(context));
        Assert.False(Directory.Exists(raw));
    }
}
