using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool rabbit-hole add/remove/list</c> over a copy of the synthetic viewer fixture: one validated edit path (the story edit
/// command), a new file each time, no fetching. A fake gh behind the process boundary serves <c>files fetch</c>; nothing starts a real process.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
[Collection(Configuration.ProcessCurrentDirectoryGroup.Name)]
public sealed class RabbitHoleCommandTests : IDisposable
{
    private const string OtherSha = "5555555555555555555555555555555555555555";
    private const string StorePath = "src/Widgets/IWidgetStore.cs";
    private const string StoreText = "namespace Example.Widgets;\n\npublic interface IWidgetStore\n{\n    Widget Find(string name);\n}\n";

    private readonly ConfigTestTree _tree = new();
    private readonly string _bin;
    private readonly string _snapshot;
    private readonly string _story;

    public RabbitHoleCommandTests()
    {
        _bin = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "bin"));
        File.WriteAllText(Path.Combine(_bin, "gh"), string.Empty);
        _snapshot = Path.Combine(_tree.Root, "raw", "example-org", "example-repo", "42");
        CopyDirectory(Repo("fixtures/synthetic/viewer/fixtures/raw/example-org/example-repo/42"), _snapshot);
        _story = _tree.WriteFile(Path.Combine(_tree.Root, "work", "story.json"), File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")));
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

    private static string FileJson(string text)
    {
        string base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        return new JsonObject { ["type"] = "file", ["encoding"] = "base64", ["size"] = Encoding.UTF8.GetByteCount(text), ["content"] = base64, ["sha"] = "abc" }.ToJsonString();
    }

    private static FakeProcessRunner Gh(Dictionary<string, string> files) => new(r =>
    {
        string endpoint = r.Arguments[1];
        int start = endpoint.IndexOf("/contents/", StringComparison.Ordinal) + "/contents/".Length;
        string path = Uri.UnescapeDataString(endpoint[start..endpoint.IndexOf("?ref=", StringComparison.Ordinal)]);
        return files.TryGetValue(path, out string? json)
            ? new ProcessResult(ProcessOutcome.Exited, 0, json, string.Empty)
            : new ProcessResult(ProcessOutcome.Exited, 1, string.Empty, "gh: Not Found (HTTP 404)");
    });

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(FakeProcessRunner? runner, params string[] args)
    {
        CliHost host = _tree.Host(runner ?? new FakeProcessRunner(), _tree.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, n => n == "PATH" ? _bin : null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
    }

    private int _specs;

    private string Spec(string json) => _tree.WriteFile(Path.Combine(_tree.Root, "work", $"tour{_specs++}.json"), json);

    private string[] Add(string spec, params string[] more) => ["rabbit-hole", "add", "--story", _story, "--snapshot", _snapshot, "--spec", spec, .. more];

    private const string Trail = """
        {"id":"rh1","title":"Widget options","summary":"how options flow","groupId":"g-src",
         "origin":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":1,"endLine":2},
         "steps":[
           {"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":1,"endLine":3},"note":"start"},
           {"anchor":{"path":"src/Feature01/Handler01.cs","side":"head","startLine":1,"endLine":5},"depth":1,"note":"deeper"},
           {"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":4,"endLine":6},"depth":0}]}
        """;

    [Fact]
    public async Task Add_writes_a_new_valid_story_that_validate_and_coverage_accept_and_leaves_the_input_alone()
    {
        string before = File.ReadAllText(_story);

        (int code, string output, string error) = await RunAsync(null, Add(Spec(Trail)));

        Assert.Equal(0, code);
        string written = output.Trim();
        Assert.Equal(Path.Combine(Path.GetDirectoryName(_story)!, "story.edit-1.json"), written);
        Assert.Contains("all hunks still covered", error, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(_story));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(written));
        JsonObject doc = JsonNode.Parse(File.ReadAllText(written))!.AsObject();
        Assert.Equal("1.2", doc["schemaVersion"]!.GetValue<string>());
        Assert.Equal(["t1", "rh1"], doc["tours"]!.AsArray().Select(t => t!["id"]!.GetValue<string>()));

        (int valid, _, _) = await RunAsync(null, "validate", "--story", written, "--snapshot", _snapshot);
        (int coverage, _, _) = await RunAsync(null, "coverage", "--story", written, "--snapshot", _snapshot);
        Assert.Equal(0, valid);
        Assert.Equal(0, coverage);
    }

    [Fact]
    public async Task A_second_add_continues_the_numbering_and_never_overwrites_and_out_must_be_new()
    {
        (_, string first, _) = await RunAsync(null, Add(Spec(Trail)));
        (int code, string second, _) = await RunAsync(null, Add(Spec(Trail.Replace("\"rh1\"", "\"rh2\"", StringComparison.Ordinal))));
        Assert.Equal(0, code);
        Assert.EndsWith("story.edit-2.json", second.Trim(), StringComparison.Ordinal);
        string firstBytes = File.ReadAllText(first.Trim());

        (int clash, _, string error) = await RunAsync(null, Add(Spec(Trail), "--out", first.Trim()));

        Assert.Equal(2, clash);
        Assert.Contains("never overwrites", error, StringComparison.Ordinal);
        Assert.Equal(firstBytes, File.ReadAllText(first.Trim()));
        string target = Path.Combine(_tree.Root, "work", "custom.json");
        (int ok, string printed, _) = await RunAsync(null, Add(Spec(Trail), "--out", target));
        Assert.Equal(0, ok);
        Assert.Equal(target, printed.Trim());
    }

    [Fact]
    public async Task A_depth_rule_violation_is_refused_by_the_validator_with_the_violation_on_stdout_and_nothing_written()
    {
        string jump = Trail.Replace("\"depth\":1", "\"depth\":2", StringComparison.Ordinal);

        (int code, string output, string error) = await RunAsync(null, Add(Spec(jump)));

        Assert.Equal(1, code);
        Assert.Contains("INV-TOUR-2 /tours/1/steps/1/depth", output, StringComparison.Ordinal);
        Assert.Contains("nothing was written", error, StringComparison.Ordinal);
        Assert.DoesNotContain("fetch the file first", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_story)!, "story.edit-1.json")));
    }

    [Theory]
    [InlineData("""{"id":"rh1","title":"t","steps":[],"bogus":1}""", "not a valid tour object")]
    [InlineData("""{"id":"t1","title":"t","steps":[]}""", "already exists")]
    [InlineData("""{"id":"9x","title":"t","steps":[]}""", "not a valid id")]
    public async Task A_bad_spec_is_refused_with_exit_1_and_a_clear_message(string spec, string expected)
    {
        (int code, _, string error) = await RunAsync(null, Add(Spec(spec)));

        Assert.Equal(1, code);
        Assert.Contains(expected, error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_context_file_stop_is_refused_with_the_fetch_hint_then_accepted_after_files_fetch_and_add_never_calls_gh()
    {
        string spec = Spec("""{"id":"ctx","title":"Store","steps":[{"anchor":{"path":"src/Widgets/IWidgetStore.cs","side":"head","startLine":3,"endLine":6},"note":"the contract"}]}""");
        var idle = new FakeProcessRunner();

        (int refused, string output, string error) = await RunAsync(idle, Add(spec));

        Assert.Equal(1, refused);
        Assert.Contains("INV-TOUR-1", output, StringComparison.Ordinal);
        Assert.Contains("INV-ANC-2", output, StringComparison.Ordinal);
        Assert.Contains("fetch the file first: prtool files fetch", error, StringComparison.Ordinal);
        Assert.Empty(idle.Requests);

        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText) });
        (int fetched, _, _) = await RunAsync(gh, "files", "fetch", "--snapshot", _snapshot, StorePath);
        Assert.Equal(0, fetched);
        int calls = gh.Requests.Count;

        (int added, string written, _) = await RunAsync(gh, Add(spec));

        Assert.Equal(0, added);
        Assert.Equal(calls, gh.Requests.Count);
        (int valid, _, _) = await RunAsync(null, "validate", "--story", written.Trim(), "--snapshot", _snapshot);
        Assert.Equal(0, valid);

        // A stop past the end of the cached file is refused by the validator's bounds check.
        string past = Spec("""{"id":"ctx2","title":"Store","steps":[{"anchor":{"path":"src/Widgets/IWidgetStore.cs","side":"head","startLine":3,"endLine":7}}]}""");
        (int pastCode, string pastOut, _) = await RunAsync(gh, Add(past));
        Assert.Equal(1, pastCode);
        Assert.Contains("INV-ANC-2", pastOut, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stop_in_another_repository_uses_a_source_with_mixed_case_normalised_to_the_cache_key()
    {
        FakeProcessRunner gh = Gh(new() { ["lib/x.cs"] = FileJson("one\ntwo\nthree\n") });
        await RunAsync(gh, "files", "fetch", "--snapshot", _snapshot, "--repo", "other-org/other-repo", "--ref", OtherSha, "lib/x.cs");
        string spec = Spec("""{"id":"far","title":"Other","steps":[{"anchor":{"path":"lib/x.cs","side":"head","startLine":1,"endLine":3,"source":{"owner":"Other-ORG","repo":"Other-Repo","sha":"SHA"}}}]}""".Replace("SHA", OtherSha, StringComparison.Ordinal));

        (int code, string written, _) = await RunAsync(gh, Add(spec));

        Assert.Equal(0, code);
        JsonNode source = JsonNode.Parse(File.ReadAllText(written.Trim()))!["tours"]![1]!["steps"]![0]!["anchor"]!["source"]!;
        Assert.Equal("other-org", source["owner"]!.GetValue<string>());
        Assert.Equal("other-repo", source["repo"]!.GetValue<string>());
    }

    [Fact]
    public async Task Remove_writes_a_new_story_without_the_tour_and_a_missing_id_is_refused()
    {
        (int code, string output, _) = await RunAsync(null, "rabbit-hole", "remove", "--story", _story, "--snapshot", _snapshot, "--id", "t1");

        Assert.Equal(0, code);
        Assert.Empty(JsonNode.Parse(File.ReadAllText(output.Trim()))!["tours"]!.AsArray());
        (int valid, _, _) = await RunAsync(null, "validate", "--story", output.Trim(), "--snapshot", _snapshot);
        Assert.Equal(0, valid);

        (int missing, _, string error) = await RunAsync(null, "rabbit-hole", "remove", "--story", _story, "--snapshot", _snapshot, "--id", "nope");
        Assert.Equal(1, missing);
        Assert.Contains("does not exist", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_prints_id_title_group_steps_and_max_depth_as_text_and_json_without_a_snapshot()
    {
        (_, string written, _) = await RunAsync(null, Add(Spec(Trail)));

        (int code, string text, string error) = await RunAsync(null, "rabbit-hole", "list", "--story", written.Trim());
        (int jsonCode, string json, _) = await RunAsync(null, "rabbit-hole", "list", "--story", written.Trim(), "--json");

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, error);
        Assert.Equal("t1\tWhy widget creation changed\t-\t3\t0\t-\nrh1\tWidget options\tg-src\t3\t1\t-\n", text);
        Assert.Equal(0, jsonCode);
        JsonArray array = JsonNode.Parse(json)!.AsArray();
        Assert.Equal("rh1", array[1]!["id"]!.GetValue<string>());
        Assert.Equal("g-src", array[1]!["groupId"]!.GetValue<string>());
        Assert.Equal(3, array[1]!["steps"]!.GetValue<int>());
        Assert.Equal(1, array[1]!["maxDepth"]!.GetValue<int>());
        Assert.Null(array[0]!["groupId"]);
        Assert.Empty(array[1]!["contextFiles"]!.AsArray());
    }

    [Fact]
    public async Task List_of_a_story_without_tours_prints_nothing_and_an_unparseable_story_exits_1()
    {
        (int none, string output, _) = await RunAsync(null, "rabbit-hole", "list", "--story", (await RunAsync(null, "rabbit-hole", "remove", "--story", _story, "--snapshot", _snapshot, "--id", "t1")).Output.Trim());
        Assert.Equal(0, none);
        Assert.Equal(string.Empty, output);

        string broken = _tree.WriteFile(Path.Combine(_tree.Root, "work", "broken.json"), "{ not json");
        (int code, _, string error) = await RunAsync(null, "rabbit-hole", "list", "--story", broken);
        Assert.Equal(1, code);
        Assert.Contains("does not parse", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Usage_errors_exit_2()
    {
        string spec = Spec(Trail);
        string huge = Spec("{\"id\":\"big\",\"title\":\"" + new string('x', 300 * 1024) + "\",\"steps\":[]}");
        string array = Spec("[]");
        string bad = Spec("{ nope");

        Assert.Equal(2, (await RunAsync(null, "rabbit-hole", "add", "--story", _story)).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "rabbit-hole", "add", "--story", _story, "--snapshot", _snapshot)).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "rabbit-hole", "remove", "--story", _story, "--snapshot", _snapshot)).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "rabbit-hole", "list")).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "rabbit-hole", "list", "--bogus")).ExitCode);
        (int hugeCode, _, string hugeError) = await RunAsync(null, Add(huge));
        Assert.Equal(2, hugeCode);
        Assert.Contains("size cap", hugeError, StringComparison.Ordinal);
        Assert.Equal(2, (await RunAsync(null, Add(array))).ExitCode);
        Assert.Equal(2, (await RunAsync(null, Add(bad))).ExitCode);
        Assert.Equal(2, (await RunAsync(null, Add(Path.Combine(_tree.Root, "work", "missing.json")))).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "rabbit-hole", "add", "--story", Path.Combine(_tree.Root, "none.json"), "--snapshot", _snapshot, "--spec", spec)).ExitCode);
        Assert.Equal(2, (await RunAsync(null, "rabbit-hole", "add", "--story", _story, "--snapshot", Path.Combine(_tree.Root, "nosnap"), "--spec", spec)).ExitCode);
    }

    [Fact]
    public async Task Add_remove_and_story_edit_print_exactly_one_stdout_line_the_full_path_of_the_file_written_so_calls_can_chain()
    {
        (int a, string added, _) = await RunAsync(null, Add(Spec(Trail)));
        string first = added.TrimEnd('\n');
        Assert.Equal(0, a);
        Assert.True(Path.IsPathFullyQualified(first));
        Assert.DoesNotContain('\n', first);
        Assert.True(File.Exists(first));

        // Chain: remove from the file just written, then add onto that result.
        (int r, string removed, _) = await RunAsync(null, "rabbit-hole", "remove", "--story", first, "--snapshot", _snapshot, "--id", "rh1");
        string second = removed.TrimEnd('\n');
        Assert.Equal(0, r);
        Assert.True(Path.IsPathFullyQualified(second));
        Assert.DoesNotContain('\n', second);
        Assert.NotEqual(first, second);

        string ops = _tree.WriteFile(Path.Combine(_tree.Root, "work", "ops.json"), """[{"op":"reclassify","changeIds":["c1"],"class":"trivial"}]""");
        (int e, string edited, _) = await RunAsync(null, "story", "edit", "--story", second, "--snapshot", _snapshot, "--ops", ops);
        Assert.Equal(0, e);
        Assert.True(Path.IsPathFullyQualified(edited.TrimEnd('\n')));
        Assert.Single(edited.TrimEnd('\n').Split('\n'));
        Assert.True(File.Exists(edited.TrimEnd('\n')));
    }

    [Fact]
    public async Task List_shows_the_distinct_context_files_of_each_trail_from_the_story_alone()
    {
        FakeProcessRunner gh = Gh(new() { [StorePath] = FileJson(StoreText), ["lib/x.cs"] = FileJson("one\ntwo\nthree\n") });
        await RunAsync(gh, "files", "fetch", "--snapshot", _snapshot, StorePath);
        await RunAsync(gh, "files", "fetch", "--snapshot", _snapshot, "--repo", "other-org/other-repo", "--ref", OtherSha, "lib/x.cs");
        string spec = Spec("""
            {"id":"ctx","title":"Ctx",
             "origin":{"path":"src/Widgets/IWidgetStore.cs","side":"head","startLine":1,"endLine":2},
             "steps":[
               {"anchor":{"path":"src/Widgets/IWidgetStore.cs","side":"head","startLine":3,"endLine":6}},
               {"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":1,"endLine":2},"depth":1},
               {"anchor":{"path":"lib/x.cs","side":"head","startLine":1,"endLine":3,"source":{"owner":"Other-Org","repo":"Other-Repo","sha":"SHA"}},"depth":1},
               {"anchor":{"path":"lib/x.cs","side":"head","startLine":1,"endLine":1,"source":{"owner":"other-org","repo":"other-repo","sha":"SHA"}},"depth":1}]}
            """.Replace("SHA", OtherSha, StringComparison.Ordinal));
        (int code, string written, string error) = await RunAsync(gh, Add(spec));
        Assert.True(code == 0, error);

        (_, string text, _) = await RunAsync(null, "rabbit-hole", "list", "--story", written.Trim());
        (_, string json, _) = await RunAsync(null, "rabbit-hole", "list", "--story", written.Trim(), "--json");

        string[] columns = text.TrimEnd('\n').Split('\n')[1].Split('\t');
        Assert.Equal(6, columns.Length);
        Assert.Equal($"src/Widgets/IWidgetStore.cs,other-org/other-repo@{OtherSha} lib/x.cs", columns[5]);
        JsonArray files = JsonNode.Parse(json)![1]!["contextFiles"]!.AsArray();
        Assert.Equal([StorePath, $"other-org/other-repo@{OtherSha} lib/x.cs"], files.Select(f => f!.GetValue<string>()));
    }
}
