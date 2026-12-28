using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Stories;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests;

/// <summary>
/// Adversarial companion to <see cref="FilesCommandTests"/>: response edge cases, the stdout and stderr contract, what is
/// never echoed, idempotence across runs, mixed outcomes, and the validator wiring at its boundaries (with and without
/// <c>source</c>, lines at and past the end, tampered cache, every loader). A fake gh behind the process boundary only.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class FilesCommandAdversarialTests : IDisposable
{
    private const string PrHead = "2222222222222222222222222222222222222222";
    private const string OtherSha = "5555555555555555555555555555555555555555";
    private const string Sha64 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Secret = "TOPSECRET-FILE-CONTENT";

    private readonly ConfigTestTree _tree = new();
    private readonly string _bin;
    private readonly string _snapshot;

    public FilesCommandAdversarialTests()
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

    private static string FileJson(byte[] bytes, long? size = null, string encoding = "base64", string? contentOverride = null)
    {
        string base64 = Convert.ToBase64String(bytes);
        return new JsonObject
        {
            ["type"] = "file",
            ["encoding"] = encoding,
            ["size"] = size ?? bytes.Length,
            ["content"] = contentOverride ?? string.Join('\n', Enumerable.Range(0, (base64.Length + 59) / 60).Select(i => base64.Substring(i * 60, Math.Min(60, base64.Length - (i * 60))))) + "\n",
        }.ToJsonString();
    }

    private static string FileJson(string text) => FileJson(Encoding.UTF8.GetBytes(text));

    private static ProcessResult Ok(string stdout) => new(ProcessOutcome.Exited, 0, stdout, string.Empty);

    private static ProcessResult Fail(string stderr = "gh: Not Found (HTTP 404)") => new(ProcessOutcome.Exited, 1, string.Empty, stderr);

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

    private string ContextDirectory => Path.Combine(_snapshot, "context");

    // Responses: sizes, base64, JSON shape.

    [Fact]
    public async Task A_file_of_exactly_one_megabyte_is_fetched_and_one_byte_more_is_refused_by_the_size_field()
    {
        byte[] exact = [.. Enumerable.Repeat((byte)'a', 1024 * 1024)];
        FakeProcessRunner gh = Gh(new() { ["exact.txt"] = FileJson(exact), ["over.txt"] = FileJson([.. exact, (byte)'a']) });

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "exact.txt", "over.txt"));

        Assert.Equal(1, code);
        Assert.Contains("fetched\texample-org/example-repo@" + PrHead + "\texact.txt\t1048576", output, StringComparison.Ordinal);
        Assert.Contains("refused: over.txt: the file is larger than 1048576 bytes", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_small_reported_size_with_a_huge_content_is_refused_by_the_content_length_not_decoded()
    {
        byte[] big = [.. Enumerable.Repeat((byte)'a', (1024 * 1024) + 4096)];
        FakeProcessRunner gh = Gh(new() { ["liar.txt"] = FileJson(big, size: 3) });

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "liar.txt"));

        Assert.Equal(1, code);
        Assert.Contains("refused: liar.txt: ", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(ContextDirectory));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(0)]
    public async Task A_reported_size_that_differs_from_the_decoded_length_is_refused_either_way(int reported)
    {
        FakeProcessRunner gh = Gh(new() { ["x.txt"] = FileJson("abc"u8.ToArray(), size: reported) });

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "x.txt"));

        Assert.Equal(1, code);
        Assert.Contains("size the API reported", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(ContextDirectory));
    }

    [Theory]
    [InlineData("YQ")]
    [InlineData("YQ=")]
    [InlineData("YQ===")]
    [InlineData("Y")]
    [InlineData("YQ==YQ==")]
    [InlineData("YW-_")]
    [InlineData("YWJj\u00e9")]
    [InlineData("data:text/plain;base64,YWJj")]
    public async Task Malformed_base64_is_refused_and_nothing_is_cached(string content)
    {
        FakeProcessRunner gh = Gh(new() { ["x.txt"] = FileJson("abc"u8.ToArray(), contentOverride: content) });

        (int code, _, _) = await RunAsync(gh, Fetch(_snapshot, "x.txt"));

        Assert.Equal(1, code);
        Assert.False(Directory.Exists(ContextDirectory));
    }

    [Theory]
    [InlineData("BASE64")]
    [InlineData("base64 ")]
    [InlineData("utf-8")]
    [InlineData("")]
    public async Task Any_encoding_other_than_exactly_base64_is_refused(string encoding)
    {
        FakeProcessRunner gh = Gh(new() { ["x.txt"] = FileJson("abc"u8.ToArray(), encoding: encoding) });

        (int code, _, _) = await RunAsync(gh, Fetch(_snapshot, "x.txt"));

        Assert.Equal(1, code);
        Assert.False(Directory.Exists(ContextDirectory));
    }

    [Theory]
    [InlineData("{\"type\":\"file\",\"type\":\"file\",\"size\":3,\"encoding\":\"base64\",\"content\":\"YWJj\"}")]
    [InlineData("{\"type\":\"dir\",\"type\":\"file\",\"size\":3,\"encoding\":\"base64\",\"content\":\"YWJj\"}")]
    [InlineData("{\"type\":\"file\",\"size\":3,\"encoding\":\"base64\",\"content\":\"YWJj\",}")]
    [InlineData("{\"type\":\"file\",\"size\":3,\"encoding\":\"base64\",\"content\":\"YWJj\"} trailing")]
    [InlineData("/* c */{\"type\":\"file\",\"size\":3,\"encoding\":\"base64\",\"content\":\"YWJj\"}")]
    [InlineData("{\"type\":\"file\",\"size\":\"3\",\"encoding\":\"base64\",\"content\":\"YWJj\"}")]
    [InlineData("{\"type\":\"file\",\"size\":3.5,\"encoding\":\"base64\",\"content\":\"YWJj\"}")]
    [InlineData("{\"type\":\"file\",\"size\":-3,\"encoding\":\"base64\",\"content\":\"YWJj\"}")]
    [InlineData("{\"type\":\"file\",\"size\":3,\"encoding\":\"base64\",\"content\":5}")]
    [InlineData("{\"type\":\"file\",\"size\":3,\"encoding\":\"base64\",\"content\":null}")]
    [InlineData("{\"type\":\"file\",\"size\":3,\"encoding\":null,\"content\":\"YWJj\"}")]
    [InlineData("{\"type\":null,\"size\":3}")]
    [InlineData("{\"type\":[\"file\"],\"size\":3}")]
    [InlineData("null")]
    [InlineData("\"file\"")]
    [InlineData("true")]
    [InlineData("[]")]
    [InlineData("{}")]
    public async Task A_response_that_is_not_exactly_one_well_formed_file_object_is_refused(string response)
    {
        FakeProcessRunner gh = Gh(new() { ["x.txt"] = response });

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "x.txt"));

        Assert.Equal(1, code);
        Assert.Contains("refused: x.txt: ", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(ContextDirectory));
    }

    [Fact]
    public async Task A_deeply_nested_response_is_refused_not_a_crash()
    {
        string deep = string.Concat(Enumerable.Repeat("{\"a\":", 200)) + "1" + string.Concat(Enumerable.Repeat("}", 200));
        FakeProcessRunner gh = Gh(new() { ["x.txt"] = deep });

        (int code, _, _) = await RunAsync(gh, Fetch(_snapshot, "x.txt"));

        Assert.Equal(1, code);
    }

    [Fact]
    public async Task A_byte_order_mark_and_CRLF_are_cached_exactly_and_a_NUL_or_bad_UTF8_is_refused()
    {
        byte[] bom = [0xef, 0xbb, 0xbf, .. "a\r\nb\r\n"u8.ToArray()];
        FakeProcessRunner gh = Gh(new()
        {
            ["bom.txt"] = FileJson(bom),
            ["nul.txt"] = FileJson([.. "a"u8.ToArray(), 0, .. "b"u8.ToArray()]),
            ["bad.txt"] = FileJson([0xc3, 0x28]),
        });

        (int code, _, string error) = await RunAsync(gh, Fetch(_snapshot, "bom.txt", "nul.txt", "bad.txt"));

        Assert.Equal(1, code);
        Assert.Equal(bom, File.ReadAllBytes(Path.Combine(ContextDirectory, "example-org", "example-repo", PrHead, "bom.txt")));
        Assert.Equal(2, error.Split('\n').Count(l => l.StartsWith("refused: ", StringComparison.Ordinal)));
        Assert.Equal(["bom.txt"], Directory.GetFiles(Path.Combine(ContextDirectory, "example-org", "example-repo", PrHead)).Select(Path.GetFileName).ToArray());
    }

    // Never echo content, tokens or raw control characters.

    [Fact]
    public async Task File_content_is_never_printed_on_success_or_on_any_refusal()
    {
        FakeProcessRunner gh = Gh(new()
        {
            ["ok.txt"] = FileJson(Secret),
            ["nul.txt"] = FileJson(Encoding.UTF8.GetBytes(Secret + "\0")),
            ["liar.txt"] = FileJson(Encoding.UTF8.GetBytes(Secret), size: 1),
            ["bad.txt"] = FileJson([.. Encoding.UTF8.GetBytes(Secret), 0xff]),
            ["json.txt"] = "{\"type\":\"file\",\"content\":\"" + Secret + "\"",
            ["dir.txt"] = "[{\"name\":\"" + Secret + "\"}]",
            ["link.txt"] = "{\"type\":\"symlink\",\"target\":\"" + Secret + "\"}",
            ["weird.txt"] = "{\"type\":\"" + Secret + "\",\"size\":1}",
        });

        (_, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "ok.txt", "nul.txt", "liar.txt", "bad.txt", "json.txt", "dir.txt", "link.txt", "weird.txt"));
        (_, string listOutput, string listError) = await RunAsync(gh, "files", "list", "--snapshot", _snapshot);

        foreach (string stream in new[] { output, error, listOutput, listError })
        {
            Assert.DoesNotContain(Secret, stream, StringComparison.Ordinal);
            Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(Secret))[..16], stream, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_gh_error_that_carries_a_token_is_not_printed_raw()
    {
        string token = "ghp_" + new string('A', 36);
        var gh = new FakeProcessRunner(_ => Fail($"gh: Bad credentials {token}"));

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "a.txt"));

        Assert.Equal(1, code);
        Assert.DoesNotContain(token, output + error, StringComparison.Ordinal);
    }

    // Exit codes and the stdout / stderr contract.

    [Fact]
    public async Task Mixed_outcomes_report_each_path_once_exit_1_and_keep_the_good_files()
    {
        FakeProcessRunner gh = Gh(new() { ["good1.txt"] = FileJson("1"), ["good2.txt"] = FileJson("2"), ["dir"] = "[]" });

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "good1.txt", "../bad", "missing.txt", "dir", "good2.txt", string.Empty));

        Assert.Equal(1, code);
        string[] stdout = output.TrimEnd().Split('\n');
        Assert.Equal(2, stdout.Length);
        Assert.StartsWith("fetched\t", stdout[0], StringComparison.Ordinal);
        Assert.Contains("good1.txt", stdout[0], StringComparison.Ordinal);
        Assert.Contains("good2.txt", stdout[1], StringComparison.Ordinal);
        string[] refused = [.. error.TrimEnd().Split('\n').Where(l => l.StartsWith("refused: ", StringComparison.Ordinal))];
        Assert.Equal(4, refused.Length);
        Assert.Contains(refused, l => l.StartsWith("refused: ../bad: ", StringComparison.Ordinal));
        Assert.Contains(refused, l => l.StartsWith("refused: missing.txt: ", StringComparison.Ordinal));
        Assert.Contains(refused, l => l.StartsWith("refused: dir: ", StringComparison.Ordinal));
        Assert.Contains(refused, l => l.StartsWith("refused: : the path is empty", StringComparison.Ordinal));
        Assert.Equal(["good1.txt", "good2.txt"], ContextFiles(_snapshot));
    }

    private static string[] ContextFiles(string snapshot)
    {
        string root = Path.Combine(snapshot, "context");
        return Directory.Exists(root)
            ? [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "index.json").Select(Path.GetFileName).Order(StringComparer.Ordinal)!]
            : [];
    }

    [Fact]
    public async Task The_source_line_is_on_stdout_for_another_repository_even_when_some_paths_are_refused_and_never_for_the_PRs_repository()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("a") });

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "--repo", "Other-Org/Other-Repo", "--ref", OtherSha, "a.txt", "../x"));

        Assert.Equal(1, code);
        Assert.Contains($"source: {{ \"owner\": \"Other-Org\", \"repo\": \"Other-Repo\", \"sha\": \"{OtherSha}\" }}", output, StringComparison.Ordinal);
        Assert.DoesNotContain("source:", error, StringComparison.Ordinal);
        Assert.Contains($"other-org/other-repo@{OtherSha}", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_64_hex_ref_is_accepted_and_an_upper_case_or_short_ref_is_a_usage_error()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("a") });

        Assert.Equal(0, (await RunAsync(gh, Fetch(_snapshot, "--repo", "o/r", "--ref", Sha64, "a.txt"))).ExitCode);
        int calls = gh.Requests.Count;
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--repo", "o/r", "--ref", Sha64.ToUpperInvariant(), "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--repo", "o/r", "--ref", Sha64[..39], "a.txt"))).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, Fetch(_snapshot, "--repo", "o/r", "--ref", "HEAD", "a.txt"))).ExitCode);
        Assert.Equal(calls, gh.Requests.Count);
    }

    [Fact]
    public async Task A_path_that_starts_with_a_dash_is_never_a_gh_flag_with_or_without_the_option_terminator()
    {
        FakeProcessRunner gh = Gh(new() { ["-flag.txt"] = FileJson("f"), ["--field"] = FileJson("g") });

        Assert.Equal(0, (await RunAsync(gh, Fetch(_snapshot, "--", "-flag.txt", "--field"))).ExitCode);

        Assert.All(gh.Requests, r => Assert.StartsWith("repos/example-org/example-repo/contents/-", r.Arguments[1], StringComparison.Ordinal));
        Assert.All(gh.Requests, r => Assert.Equal("api", r.Arguments[0]));
        Assert.Equal(["--field", "-flag.txt"], ContextFiles(_snapshot).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task Repeating_a_path_in_one_run_fetches_it_once_and_a_second_run_makes_no_gh_call()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("a"), ["b.txt"] = FileJson("b") });

        (int code, string output, _) = await RunAsync(gh, Fetch(_snapshot, "a.txt", "a.txt", "b.txt"));

        Assert.Equal(0, code);
        Assert.Equal(2, gh.Requests.Count);
        Assert.Equal(["fetched", "cached", "fetched"], output.TrimEnd().Split('\n').Select(l => l.Split('\t')[0]).ToArray());
        byte[] index = File.ReadAllBytes(Path.Combine(ContextDirectory, "index.json"));

        (int again, string second, _) = await RunAsync(gh, Fetch(_snapshot, "b.txt", "a.txt"));

        Assert.Equal(0, again);
        Assert.Equal(2, gh.Requests.Count);
        Assert.All(second.TrimEnd().Split('\n'), l => Assert.StartsWith("cached\t", l, StringComparison.Ordinal));
        Assert.Equal(index, File.ReadAllBytes(Path.Combine(ContextDirectory, "index.json")));
    }

    [Fact]
    public async Task A_rerun_for_another_repository_with_a_ref_makes_zero_gh_calls_and_without_a_ref_only_resolves_the_head()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("a") });
        await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "a.txt"));
        gh.Requests.Clear();

        (int withRef, _, _) = await RunAsync(gh, Fetch(_snapshot, "--repo", "OTHER-ORG/other-repo", "--ref", OtherSha, "a.txt"));
        Assert.Equal(0, withRef);
        Assert.Empty(gh.Requests);

        (int withoutRef, string output, _) = await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "a.txt"));
        Assert.Equal(0, withoutRef);
        Assert.Contains("cached\t", output, StringComparison.Ordinal);
        Assert.EndsWith("/commits/HEAD", Assert.Single(gh.Requests).Arguments[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_moved_default_branch_head_is_a_new_commit_and_a_new_entry_while_the_old_one_stays_readable()
    {
        FakeProcessRunner first = Gh(new() { ["a.txt"] = FileJson("old") }, head: OtherSha);
        await RunAsync(first, Fetch(_snapshot, "--repo", "other-org/other-repo", "a.txt"));
        const string Moved = "6666666666666666666666666666666666666666";
        FakeProcessRunner second = Gh(new() { ["a.txt"] = FileJson("new") }, head: Moved);

        (int code, string output, _) = await RunAsync(second, Fetch(_snapshot, "--repo", "other-org/other-repo", "a.txt"));
        (_, string list, _) = await RunAsync(second, "files", "list", "--snapshot", _snapshot);

        Assert.Equal(0, code);
        Assert.StartsWith("fetched\t", output, StringComparison.Ordinal);
        Assert.Contains(OtherSha, list, StringComparison.Ordinal);
        Assert.Contains(Moved, list, StringComparison.Ordinal);
        Assert.Equal("old", File.ReadAllText(Path.Combine(ContextDirectory, "other-org", "other-repo", OtherSha, "a.txt")));
    }

    [Fact]
    public async Task The_cap_message_does_not_stop_later_cached_paths_from_being_served_as_cached()
    {
        FakeProcessRunner gh = new(_ => Ok(FileJson("x")));
        await RunAsync(gh, Fetch(_snapshot, [.. Enumerable.Range(0, 200).Select(i => $"f/{i}.txt")]));
        gh.Requests.Clear();

        (int code, string output, string error) = await RunAsync(gh, Fetch(_snapshot, "f/200.txt", "f/199.txt", "f/201.txt"));

        Assert.Equal(1, code);
        Assert.Equal(2, error.Split('\n').Count(l => l.StartsWith("refused: ", StringComparison.Ordinal)));
        Assert.StartsWith("cached\t", output, StringComparison.Ordinal);
        Assert.Equal(2, gh.Requests.Count);
    }

    [Fact]
    public async Task A_tampered_index_stops_fetch_and_list_with_a_distinct_code_and_no_gh_call()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("a") });
        await RunAsync(gh, Fetch(_snapshot, "a.txt"));
        gh.Requests.Clear();
        File.WriteAllText(Path.Combine(ContextDirectory, "index.json"), "{ truncated");

        (int fetchCode, _, string fetchError) = await RunAsync(gh, Fetch(_snapshot, "b.txt"));
        (int listCode, string listOutput, _) = await RunAsync(gh, "files", "list", "--snapshot", _snapshot);

        Assert.Equal(1, fetchCode);
        Assert.Contains("stopped", fetchError, StringComparison.Ordinal);
        Assert.Equal(2, listCode);
        Assert.Equal(string.Empty, listOutput);
        Assert.Empty(gh.Requests);
    }

    [Fact]
    public async Task A_tampered_cached_file_fails_the_fetch_that_asks_for_it_but_not_one_for_other_paths_and_list_reads_only_the_index()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("a"), ["b.txt"] = FileJson("b") });
        await RunAsync(gh, Fetch(_snapshot, "a.txt"));
        File.WriteAllText(Path.Combine(ContextDirectory, "example-org", "example-repo", PrHead, "a.txt"), "z");

        Assert.Equal(0, (await RunAsync(gh, Fetch(_snapshot, "b.txt"))).ExitCode);
        Assert.Equal(1, (await RunAsync(gh, Fetch(_snapshot, "a.txt"))).ExitCode);
        Assert.Equal(0, (await RunAsync(gh, "files", "list", "--snapshot", _snapshot)).ExitCode);
    }

    [Fact]
    public async Task A_relative_snapshot_path_resolves_against_the_current_directory_of_the_host()
    {
        FakeProcessRunner gh = Gh(new() { ["a.txt"] = FileJson("a") });
        CliHost host = _tree.Host(gh, Path.Combine(_tree.Root, "raw"));
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int code = await CliApp.RunAsync(Fetch("example-org/example-repo/42", "a.txt"), stdout, stderr, n => n == "PATH" ? _bin : null, host);

        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(ContextDirectory, "example-org", "example-repo", PrHead, "a.txt")));
    }

    // The validator wiring.

    private string Story(string path, int startLine = 1, int endLine = 1, string? source = null, string side = "head")
    {
        JsonNode story = JsonNode.Parse(File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")))!;
        story["schemaVersion"] = "1.2";
        var anchor = new JsonObject { ["path"] = path, ["side"] = side, ["startLine"] = startLine, ["endLine"] = endLine };
        if (source is not null)
        {
            anchor["source"] = new JsonObject { ["owner"] = "Other-Org", ["repo"] = "Other-Repo", ["sha"] = source };
        }

        story["tours"]![0]!["steps"]!.AsArray().Add(new JsonObject { ["anchor"] = anchor, ["depth"] = 1, ["note"] = "A stop." });
        return _tree.WriteFile(Path.Combine(_tree.Root, "work", Guid.NewGuid().ToString("N") + ".json"), story.ToJsonString());
    }

    private async Task<int> ValidateAsync(FakeProcessRunner gh, string story) =>
        (await RunAsync(gh, "validate", "--story", story, "--snapshot", _snapshot)).ExitCode;

    [Theory]
    [InlineData("a\nb\nc\n", 3, 0)]
    [InlineData("a\nb\nc\n", 4, 1)]
    [InlineData("a\nb\nc", 3, 0)]
    [InlineData("a\nb\nc", 4, 1)]
    [InlineData("a\r\nb\r\nc\r\n", 3, 0)]
    [InlineData("a\r\nb\r\nc\r\n", 4, 1)]
    [InlineData("\n\n\n", 3, 0)]
    [InlineData("\n\n\n", 4, 1)]
    [InlineData("one line no newline", 1, 0)]
    [InlineData("one line no newline", 2, 1)]
    public async Task The_end_line_is_checked_at_the_exact_boundary_of_the_cached_text(string text, int endLine, int expectedExit)
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson(text) });
        await RunAsync(gh, Fetch(_snapshot, "lib/x.cs"));

        Assert.Equal(expectedExit, await ValidateAsync(gh, Story("lib/x.cs", 1, endLine)));
    }

    [Fact]
    public async Task An_empty_cached_file_has_no_line_to_anchor_to()
    {
        FakeProcessRunner gh = Gh(new() { ["empty.txt"] = FileJson(string.Empty) });
        await RunAsync(gh, Fetch(_snapshot, "empty.txt"));

        Assert.Equal(1, await ValidateAsync(gh, Story("empty.txt", 1, 1)));
    }

    [Fact]
    public async Task A_byte_order_mark_does_not_add_or_remove_a_line()
    {
        byte[] bom = [0xef, 0xbb, 0xbf, .. "a\nb\n"u8.ToArray()];
        FakeProcessRunner gh = Gh(new() { ["bom.txt"] = FileJson(bom) });
        await RunAsync(gh, Fetch(_snapshot, "bom.txt"));

        Assert.Equal(0, await ValidateAsync(gh, Story("bom.txt", 1, 2)));
        Assert.Equal(1, await ValidateAsync(gh, Story("bom.txt", 1, 3)));
    }

    [Fact]
    public async Task A_cached_file_of_another_commit_or_repository_never_satisfies_an_anchor_for_a_different_source()
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("a\nb\n") });
        await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "--ref", OtherSha, "lib/x.cs"));

        // The matching source (owner and repo are case-insensitive) validates; a different sha, or no source at all, does not.
        Assert.Equal(0, await ValidateAsync(gh, Story("lib/x.cs", 1, 2, OtherSha)));
        Assert.Equal(1, await ValidateAsync(gh, Story("lib/x.cs", 1, 2, "6666666666666666666666666666666666666666")));
        Assert.Equal(1, await ValidateAsync(gh, Story("lib/x.cs", 1, 2)));
        Assert.Equal(1, await ValidateAsync(gh, Story("lib/y.cs", 1, 2, OtherSha)));
        Assert.Equal(1, await ValidateAsync(gh, Story("lib/x.cs", 1, 3, OtherSha)));
    }

    [Fact]
    public async Task A_context_anchor_must_be_on_the_head_side_and_a_base_side_anchor_never_reads_the_cache()
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("a\nb\n") });
        await RunAsync(gh, Fetch(_snapshot, "lib/x.cs"));

        Assert.Equal(0, await ValidateAsync(gh, Story("lib/x.cs", 1, 2)));
        Assert.Equal(1, await ValidateAsync(gh, Story("lib/x.cs", 1, 2, side: "base")));
    }

    [Fact]
    public async Task A_path_that_is_in_the_diff_is_resolved_from_the_diff_unless_a_source_is_given()
    {
        FakeProcessRunner gh = Gh(new() { ["src/Widgets/WidgetService.cs"] = FileJson("only one line\n") });

        // Without a cache: a changed file resolves from the snapshot. With a source it needs a cached copy of that commit.
        Assert.Equal(0, await ValidateAsync(gh, Story("src/Widgets/WidgetService.cs", 1, 1)));
        Assert.Equal(1, await ValidateAsync(gh, Story("src/Widgets/WidgetService.cs", 1, 1, OtherSha)));

        // A cached one-line copy does not shrink the diff's own file: the diff wins when there is no source.
        await RunAsync(gh, Fetch(_snapshot, "src/Widgets/WidgetService.cs"));
        Assert.Equal(0, await ValidateAsync(gh, Story("src/Widgets/WidgetService.cs", 1, 3)));
    }

    [Fact]
    public async Task A_tampered_cache_does_not_affect_a_story_that_names_no_context_file_and_fails_one_that_does_with_exit_2()
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("a\nb\n") });
        await RunAsync(gh, Fetch(_snapshot, "lib/x.cs"));
        File.WriteAllText(Path.Combine(ContextDirectory, "example-org", "example-repo", PrHead, "lib", "x.cs"), "tampered\n");
        string plain = _tree.WriteFile(Path.Combine(_tree.Root, "work", "plain.json"), File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")));

        Assert.Equal(0, await ValidateAsync(gh, plain));
        Assert.Equal(2, await ValidateAsync(gh, Story("lib/x.cs", 1, 2)));
    }

    [Fact]
    public async Task A_tampered_index_makes_a_context_story_exit_2_in_validate_coverage_and_story_edit()
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("a\nb\n") });
        await RunAsync(gh, Fetch(_snapshot, "lib/x.cs"));
        string story = Story("lib/x.cs", 1, 2);
        File.WriteAllText(Path.Combine(ContextDirectory, "index.json"), "not json");
        string ops = _tree.WriteFile(Path.Combine(_tree.Root, "work", "ops.json"), """[{"op":"reclassify","changeIds":["c6"],"class":"supporting"}]""");
        string html = Path.Combine(_tree.Root, "work", "out.html");

        Assert.Equal(2, await ValidateAsync(gh, story));
        Assert.Equal(2, (await RunAsync(gh, "coverage", "--story", story, "--snapshot", _snapshot)).ExitCode);
        Assert.Equal(2, (await RunAsync(gh, "story", "edit", "--story", story, "--snapshot", _snapshot, "--ops", ops)).ExitCode);
        Assert.NotEqual(0, (await RunAsync(gh, "story", "render", "--story", story, "--snapshot", _snapshot, "--out", html)).ExitCode);
        Assert.False(File.Exists(html));
    }

    [Fact]
    public async Task Without_a_cache_a_context_stop_is_refused_by_every_command_that_validates()
    {
        FakeProcessRunner gh = Gh([]);
        string story = Story("lib/x.cs", 1, 2);
        string ops = _tree.WriteFile(Path.Combine(_tree.Root, "work", "ops.json"), """[{"op":"reclassify","changeIds":["c6"],"class":"supporting"}]""");
        string html = Path.Combine(_tree.Root, "work", "out.html");

        Assert.Equal(1, await ValidateAsync(gh, story));
        Assert.NotEqual(0, (await RunAsync(gh, "story", "edit", "--story", story, "--snapshot", _snapshot, "--ops", ops)).ExitCode);
        Assert.NotEqual(0, (await RunAsync(gh, "story", "render", "--story", story, "--snapshot", _snapshot, "--out", html)).ExitCode);
        Assert.False(File.Exists(html));
        Assert.False(Directory.Exists(ContextDirectory));
    }

    [Fact]
    public async Task The_serve_and_render_loader_sees_the_cache_and_a_tampered_cache_is_an_error_not_a_pass()
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("a\nb\n") });
        string story = Story("lib/x.cs", 1, 2);
        CliHost host = _tree.Host(gh, _tree.Root);

        StoryRenderCommand.Loaded before = StoryRenderCommand.Load(host, story, _snapshot, "raw/example-org/example-repo/42");
        await RunAsync(gh, Fetch(_snapshot, "lib/x.cs"));
        StoryRenderCommand.Loaded after = StoryRenderCommand.Load(host, story, _snapshot, "raw/example-org/example-repo/42");
        File.WriteAllText(Path.Combine(ContextDirectory, "example-org", "example-repo", PrHead, "lib", "x.cs"), "tampered\n");
        StoryRenderCommand.Loaded tampered = StoryRenderCommand.Load(host, story, _snapshot, "raw/example-org/example-repo/42");

        Assert.Null(before.Value);
        Assert.NotEmpty(before.Violations);
        Assert.True(after.Value is not null, after.Error + string.Join('\n', after.Violations));
        Assert.Null(tampered.Value);
        Assert.NotNull(tampered.Error);
    }

    [Fact]
    public async Task The_loader_for_a_snapshot_with_no_context_directory_is_unchanged()
    {
        string story = _tree.WriteFile(Path.Combine(_tree.Root, "work", "plain.json"), File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")));
        CliHost host = _tree.Host(Gh([]), _tree.Root);

        StoryRenderCommand.Loaded loaded = StoryRenderCommand.Load(host, story, _snapshot, "raw/example-org/example-repo/42");

        Assert.True(loaded.Value is not null, loaded.Error + string.Join('\n', loaded.Violations));
        Assert.False(Directory.Exists(ContextDirectory));
        await Task.CompletedTask;
    }

    // Purge.

    [Fact]
    public async Task Purge_removes_a_real_cache_built_by_fetch_including_nested_directories_and_the_index()
    {
        FakeProcessRunner gh = Gh(new() { ["a/b/c.txt"] = FileJson("c") });
        await RunAsync(gh, Fetch(_snapshot, "--repo", "other-org/other-repo", "--ref", OtherSha, "a/b/c.txt"));
        string raw = Path.Combine(_tree.SolutionRoot, "fixtures", "raw", "example-org", "example-repo", "42");
        CopyDirectory(_snapshot, raw);
        Assert.True(File.Exists(Path.Combine(raw, "context", "index.json")));
        CliHost host = _tree.Host(new FakeProcessRunner(), _tree.Root) with { Input = new StringReader("purge\n") };
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int code = await CliApp.RunAsync(["purge"], stdout, stderr, _ => null, host);

        Assert.Equal(0, code);
        Assert.False(Directory.Exists(Path.Combine(raw, "context")));
        Assert.False(Directory.Exists(raw));
    }

    [Theory]
    [InlineData("a\nerror: stopped; the context cache is not trusted.")]
    [InlineData("a\r\nerror: forged")]
    [InlineData("a\u2028error: forged")]
    [InlineData("a\u0085error: forged")]
    public async Task A_line_break_in_a_path_cannot_forge_an_output_line(string path)
    {
        (int code, string output, string error) = await RunAsync(Gh([]), Fetch(_snapshot, path));

        Assert.Equal(1, code);
        Assert.DoesNotContain(error.Split('\n'), l => l.StartsWith("error:", StringComparison.Ordinal));
        Assert.Single(error.TrimEnd('\n').Split('\n'));
        Assert.Equal(string.Empty, output);
    }
}
