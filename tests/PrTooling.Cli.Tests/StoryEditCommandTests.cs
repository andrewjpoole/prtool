using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests;

/// <summary><c>prtool story edit</c> over the committed synthetic viewer fixture: a valid new story, never an overwrite.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class StoryEditCommandTests : IDisposable
{
    private readonly ConfigTestTree _tree = new();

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

    private static string Snapshot => Repo("fixtures/synthetic/viewer/fixtures/raw/example-org/example-repo/42");

    private string StoryCopy() =>
        _tree.WriteFile(Path.Combine(_tree.Root, "work", "story.json"), File.ReadAllText(Repo("fixtures/synthetic/viewer/stories/example-org/example-repo/42/story.json")));

    private string Ops(string json) => _tree.WriteFile(Path.Combine(_tree.Root, "work", "ops.json"), json);

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        CliHost host = _tree.Host(new FakeProcessRunner(), _tree.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, _ => null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task An_edit_writes_a_new_valid_story_next_to_the_input_and_leaves_the_input_alone()
    {
        string story = StoryCopy();
        string before = File.ReadAllText(story);
        string ops = Ops("""[{"op":"mergeGroups","from":["g-docs"],"into":"g-tests"},{"op":"reclassify","changeIds":["c6"],"class":"supporting"}]""");

        (int code, string output, string error) = await RunAsync("story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", ops);

        Assert.Equal(0, code);
        string written = output.Trim();
        Assert.Equal(Path.Combine(Path.GetDirectoryName(story)!, "story.edit-1.json"), written);
        Assert.Equal(before, File.ReadAllText(story));
        Assert.Contains("all hunks still covered", error);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(written));
        JsonObject edited = JsonNode.Parse(File.ReadAllText(written))!.AsObject();
        Assert.DoesNotContain(edited["groups"]!.AsArray(), g => g!["id"]!.GetValue<string>() == "g-docs");

        // The result is itself a valid story: coverage and validate agree, and a second edit gets the next name.
        (int coverage, _, _) = await RunAsync("coverage", "--story", written, "--snapshot", Snapshot);
        Assert.Equal(0, coverage);
        (int again, string second, string editError) = await RunAsync("story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", ops);
        Assert.Equal(0, again);
        Assert.EndsWith("story.edit-2.json", second.Trim(), StringComparison.Ordinal);
        Assert.Contains("4 moved to another group", editError);
        Assert.Contains("1 with a new class", editError);

        // Editing an edit continues the numbering instead of stacking suffixes.
        (int chained, string third, _) = await RunAsync("story", "edit", "--story", written, "--snapshot", Snapshot, "--ops", Ops("""[{"op":"reclassify","changeIds":["c1"],"class":"trivial"}]"""));
        Assert.Equal(0, chained);
        Assert.EndsWith("story.edit-3.json", third.Trim(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_existing_output_is_never_overwritten()
    {
        string story = StoryCopy();
        string target = _tree.WriteFile(Path.Combine(_tree.Root, "work", "taken.json"), "keep me");
        (int code, _, string error) = await RunAsync("story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", Ops("""[{"op":"reclassify","changeIds":["c6"],"class":"supporting"}]"""), "--out", target);
        Assert.Equal(2, code);
        Assert.Contains("never overwrites", error);
        Assert.Equal("keep me", File.ReadAllText(target));

        (int selfCode, _, _) = await RunAsync("story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", Ops("""[{"op":"reclassify","changeIds":["c6"],"class":"supporting"}]"""), "--out", story);
        Assert.Equal(2, selfCode);
    }

    [Fact]
    public async Task A_refused_operation_writes_nothing_and_exits_1()
    {
        string story = StoryCopy();
        (int code, _, string error) = await RunAsync("story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", Ops("""[{"op":"deleteGroup","id":"g0"}]"""));
        Assert.Equal(1, code);
        Assert.Contains("nothing was written", error);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(story)!, "story.edit-*.json"));
    }

    [Fact]
    public async Task An_edit_that_makes_the_story_invalid_is_caught_by_the_validator_and_not_written()
    {
        // A group:// link in a comment to a group that the edit deletes is something only the validator sees.
        string story = StoryCopy();
        JsonObject doc = JsonNode.Parse(File.ReadAllText(story))!.AsObject();
        JsonObject comment = doc["comments"]!.AsArray()[0]!.AsObject();
        comment["bodyMarkdown"] = "see group://g-docs for the docs";
        comment["links"] = new JsonArray("group://g-docs");
        File.WriteAllText(story, doc.ToJsonString());

        (int code, string output, string error) = await RunAsync("story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", Ops("""[{"op":"deleteGroup","id":"g-docs","into":"g-tests"}]"""));
        Assert.Equal(1, code);
        Assert.Contains("INV-", output);
        Assert.Contains("nothing was written", error);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(story)!, "story.edit-*.json"));
    }

    [Fact]
    public async Task Usage_errors_exit_2()
    {
        (int none, _, string error) = await RunAsync("story", "edit");
        Assert.Equal(2, none);
        Assert.Contains("usage: prtool story edit", error);
        string story = StoryCopy();
        (int notJson, _, string e2) = await RunAsync("story", "edit", "--story", story, "--snapshot", Snapshot, "--ops", Ops("not json"));
        Assert.Equal(2, notJson);
        Assert.Contains("not valid JSON", e2);
    }
}
