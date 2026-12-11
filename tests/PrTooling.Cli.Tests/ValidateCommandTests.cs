using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Model;
using PrTooling.Redaction;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool validate</c> (M0-plan WI-04): exit codes 0 valid, 1 violations, 2 usage or I/O error;
/// violations printed as <c>code pointer message</c> with no file content. Acceptance (f): an end-to-end
/// run against a synthetic snapshot written by the WI-06 writer and read through the real
/// <see cref="IAuthorVisibleSnapshotReader"/>. Everything runs in a temporary directory.
/// </summary>
public sealed class ValidateCommandTests : IDisposable
{
    private static readonly PrRef ExamplePrRef = new()
    {
        Owner = "example-org",
        Repo = "example-repo",
        Number = 42,
        BaseSha = "1111111111111111111111111111111111111111",
        HeadSha = "2222222222222222222222222222222222222222",
    };

    private readonly ConfigTestTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private static string SchemaFile(string relative)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return Path.Combine(dir.FullName, "docs", "schema", relative);
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found.");
    }

    private static string ExampleDiff => File.ReadAllText(SchemaFile("examples/prstory.example.diff"));

    private static JsonObject ExampleStory() => JsonNode.Parse(File.ReadAllText(SchemaFile("examples/prstory.example.json")))!.AsObject();

    private async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        CliHost host = _tree.Host(new FakeProcessRunner(), _tree.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(["validate", .. args], stdout, stderr, _ => null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
    }

    private string Write(string name, string content) => _tree.WriteFile(Path.Combine(_tree.Root, "work", name), content);

    /// <summary>A snapshot of the README example PR, written by the real WI-06 writer.</summary>
    private string WriteSnapshot(PrRef? prRef = null)
    {
        var input = new SnapshotInput
        {
            PrRef = prRef ?? ExamplePrRef,
            FetchedAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero),
            ToolVersion = "0.1.0",
            DiffSource = DiffSource.GhPrDiff,
            RedactionPolicyVersion = RedactionPolicy.RedactionPolicyVersion,
            PullRequestJson = Encoding.UTF8.GetBytes("""{"number":42,"title":"Example","body":"An example change."}"""),
            CommitsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewCommentsJson = Encoding.UTF8.GetBytes("[]"),
            IssueCommentsJson = Encoding.UTF8.GetBytes("[]"),
            Diff = new ExcludedDiff(ExampleDiff, []),
            Files = [new TouchedFile(Side.Head, "src/Widgets/WidgetOptions.cs", Encoding.UTF8.GetBytes("1\n2\n3\n4\n5\n6\n"))],
            ScannedAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero),
            Findings = [],
        };

        return SnapshotWriter.Write(Path.Combine(_tree.Root, "raw"), input).SnapshotDirectory;
    }

    [Fact]
    public async Task Snapshot_end_to_end_matching_story_exits_0()
    {
        // Acceptance (f), first leg.
        string snapshot = WriteSnapshot();
        string story = Write("story.json", ExampleStory().ToJsonString());

        (int exitCode, string output, string error) = await RunAsync("--story", story, "--snapshot", snapshot);

        Assert.Equal(0, exitCode);
        Assert.Equal("ok: valid\n", output);
        Assert.DoesNotContain("INV-DIFF-3 was not checked", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Snapshot_end_to_end_head_sha_mismatch_exits_1_with_inv_diff_3()
    {
        // Acceptance (f), second leg: the story's headSha differs from the manifest's.
        string snapshot = WriteSnapshot();
        JsonObject root = ExampleStory();
        root["prRef"]!["headSha"] = new string('3', 40);
        string story = Write("story.json", root.ToJsonString());

        (int exitCode, string output, _) = await RunAsync("--story", story, "--snapshot", snapshot);

        Assert.Equal(1, exitCode);
        Assert.StartsWith("INV-DIFF-3 /prRef ", output, StringComparison.Ordinal);
        Assert.Contains("headSha", output, StringComparison.Ordinal);
        Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task Snapshot_end_to_end_missing_snapshot_directory_exits_2()
    {
        // Acceptance (f), third leg.
        string story = Write("story.json", ExampleStory().ToJsonString());

        (int exitCode, string output, string error) = await RunAsync("--story", story, "--snapshot", Path.Combine(_tree.Root, "raw", "example-org", "example-repo", "404"));

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.StartsWith("error: ", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Snapshot_file_lookup_feeds_the_line_count_check()
    {
        // The snapshot stores WidgetOptions.cs at head with 6 lines; an anchor ending at line 7 is INV-ANC-2.
        string snapshot = WriteSnapshot();
        JsonObject root = ExampleStory();
        root["tours"]![0]!["steps"]!.AsArray().Add(new JsonObject
        {
            ["anchor"] = new JsonObject { ["path"] = "src/Widgets/WidgetOptions.cs", ["side"] = "head", ["startLine"] = 6, ["endLine"] = 7 },
        });
        string story = Write("story.json", root.ToJsonString());

        (int exitCode, string output, _) = await RunAsync("--story", story, "--snapshot", snapshot);

        Assert.Equal(1, exitCode);
        Assert.Equal(["INV-ANC-2", "INV-TOUR-1"], output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ')[0]));
    }

    [Fact]
    public async Task Bare_diff_input_is_valid_and_says_inv_diff_3_was_not_checked()
    {
        string story = Write("story.json", ExampleStory().ToJsonString());
        string diff = Write("diff.patch", ExampleDiff);

        (int exitCode, string output, string error) = await RunAsync("--story", story, "--diff", diff);

        Assert.Equal(0, exitCode);
        Assert.Equal("ok: valid\n", output);
        Assert.Contains("INV-DIFF-3 was not checked", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Relative_paths_resolve_against_the_current_directory()
    {
        Write("story.json", ExampleStory().ToJsonString());
        Write("diff.patch", ExampleDiff);

        (int exitCode, _, _) = await RunAsync("--story", "work/story.json", "--diff", "work/diff.patch");

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task Violations_print_code_pointer_message_in_order_without_file_content()
    {
        const string Marker = "S3cretMarker";
        JsonObject root = ExampleStory();
        root["comments"]![0]!["bodyMarkdown"] = $"{Marker} group://{Marker}";
        root["groups"]![0]!["order"] = 1;
        root["changes"]![0]!["reason"] = Marker;
        string story = Write("story.json", root.ToJsonString());
        string diff = Write("diff.patch", ExampleDiff);

        (int exitCode, string output, string error) = await RunAsync("--story", story, "--diff", diff);

        Assert.Equal(1, exitCode);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(lines);
        Assert.All(lines, l => Assert.Matches(@"^INV-[A-Z0-9-]+ (""""|/\S*) \S", l));
        Assert.Equal(lines.Order(StringComparer.Ordinal), lines);
        Assert.DoesNotContain(Marker, output + error, StringComparison.Ordinal);

        // No diff text either: every content line of the diff is absent from the output.
        foreach (string line in ExampleDiff.Split('\n').Where(l => l.Length > 3 && l[0] is '+' or '-' or ' ' && !l.StartsWith("---", StringComparison.Ordinal) && !l.StartsWith("+++", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain(line[1..].Trim(), output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Review_state_with_and_without_a_diff()
    {
        string state = Write("reviewstate.json", File.ReadAllText(SchemaFile("examples/reviewstate.example.json")));
        string diff = Write("diff.patch", ExampleDiff);

        (int withDiff, _, string withDiffError) = await RunAsync("--review-state", state, "--diff", diff);
        (int withSnapshot, _, _) = await RunAsync("--review-state", state, "--snapshot", WriteSnapshot());
        (int without, _, string withoutError) = await RunAsync("--review-state", state);

        Assert.Equal((0, 0, 0), (withDiff, withSnapshot, without));
        Assert.DoesNotContain("INV-RS-3 was not checked", withDiffError, StringComparison.Ordinal);
        Assert.Contains("INV-RS-3 was not checked", withoutError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Malformed_story_exits_1_with_one_inv_schema()
    {
        string story = Write("story.json", "{\"schemaVersion\":\"2.0\",");
        string diff = Write("diff.patch", ExampleDiff);

        (int exitCode, string output, _) = await RunAsync("--story", story, "--diff", diff);

        Assert.Equal(1, exitCode);
        Assert.StartsWith("INV-SCHEMA \"\" ", output, StringComparison.Ordinal);
        Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    // Arguments joined by spaces (no argument here contains one).
    public static TheoryData<string> UsageErrors =>
    [
        "",
        "--story s.json",
        "--story s.json --review-state r.json --diff d.patch",
        "--story s.json --snapshot x --diff d.patch",
        "--story",
        "--story s.json --diff d.patch --bogus",
        "--story s.json --diff d.patch extra",
    ];

    [Theory]
    [MemberData(nameof(UsageErrors))]
    public async Task Usage_errors_exit_2(string args)
    {
        (int exitCode, string output, string error) = await RunAsync(args.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        Assert.Equal(2, exitCode);
        Assert.DoesNotMatch(@"(?m)^INV-", output);
        Assert.NotEmpty(error);
    }

    [Fact]
    public async Task Missing_files_exit_2()
    {
        string story = Write("story.json", ExampleStory().ToJsonString());
        string diff = Write("diff.patch", ExampleDiff);

        Assert.Equal(2, (await RunAsync("--story", Path.Combine(_tree.Root, "none.json"), "--diff", diff)).ExitCode);
        Assert.Equal(2, (await RunAsync("--story", story, "--diff", Path.Combine(_tree.Root, "none.patch"))).ExitCode);
        Assert.Equal(2, (await RunAsync("--story", Path.Combine(_tree.Root, "work"), "--diff", diff)).ExitCode);
    }

    [Fact]
    public async Task A_tampered_snapshot_diff_exits_2()
    {
        // The reader verifies diff.patch against the manifest's diffSha256; a mismatch is an I/O refusal, not a pass.
        string snapshot = WriteSnapshot();
        string patch = Path.Combine(snapshot, "author-visible", "diff.patch");
        File.AppendAllText(patch, " ");
        string story = Write("story.json", ExampleStory().ToJsonString());

        (int exitCode, string output, _) = await RunAsync("--story", story, "--snapshot", snapshot);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
    }
}
