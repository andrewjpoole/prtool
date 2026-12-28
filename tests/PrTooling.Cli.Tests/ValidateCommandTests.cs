using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool validate</c> (M0-plan WI-04): exit codes 0 valid, 1 violations, 2 usage, I/O or internal error;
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
            PullRequestJson = Encoding.UTF8.GetBytes("""{"number":42,"title":"Example","body":"An example change.","commits":0}"""),
            CommitsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewCommentsJson = Encoding.UTF8.GetBytes("[]"),
            IssueCommentsJson = Encoding.UTF8.GetBytes("[]"),
            Diff = new ExcludedDiff(ExampleDiff, []),
            Files = [new TouchedFile(Side.Head, "src/Widgets/WidgetOptions.cs", Encoding.UTF8.GetBytes("1\n2\n3\n4\n5\n6\n"))],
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

    // ---- Elrond RC4 (REJECT 438d5dbd) and advisories A1 to A3.

    private string Sparse(string name, long length)
    {
        string path = Write(name, string.Empty);
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
        {
            stream.SetLength(length);
        }

        return path;
    }

    public static TheoryData<long, int> DocumentCapRows => new()
    {
        // A document of zero bytes at the cap is read and fails stage 2 (exit 1); one byte more is refused (exit 2).
        { 32L * 1024 * 1024, 1 },
        { (32L * 1024 * 1024) + 1, 2 },
    };

    [Theory]
    [MemberData(nameof(DocumentCapRows))]
    public async Task The_document_cap_is_32_mib(long length, int exitCode)
    {
        string story = Sparse("big.json", length);
        string diff = Write("diff.patch", ExampleDiff);

        (int actual, string output, string error) = await RunAsync("--story", story, "--diff", diff);

        Assert.Equal(exitCode, actual);
        Assert.Equal(exitCode == 2, error.Contains("is not a regular file of at most 33554432 bytes", StringComparison.Ordinal));
        if (exitCode == 2)
        {
            // The whole of standard error: the message and nothing else (no stack trace, no content).
            Assert.Equal($"error: {story} is not a regular file of at most 33554432 bytes.\n", error);
        }

        Assert.Equal(exitCode == 1, output.StartsWith("INV-SCHEMA \"\" ", StringComparison.Ordinal));
    }

    public static TheoryData<long, int> DiffCapRows => new()
    {
        { 128L * 1024 * 1024, 1 },
        { (128L * 1024 * 1024) + 1, 2 },
    };

    [Theory]
    [MemberData(nameof(DiffCapRows))]
    public async Task The_diff_cap_is_128_mib(long length, int exitCode)
    {
        // The story fails stage 2, so the diff is read but never parsed.
        string story = Write("story.json", "{}");
        string diff = Sparse("big.patch", length);

        (int actual, _, string error) = await RunAsync("--story", story, "--diff", diff);

        Assert.Equal(exitCode, actual);
        Assert.Equal(exitCode == 2, error.Contains("is not a regular file of at most 134217728 bytes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_review_state_document_has_the_document_cap()
    {
        string state = Sparse("big.json", (32L * 1024 * 1024) + 1);

        Assert.Equal(2, (await RunAsync("--review-state", state)).ExitCode);
    }

    [Fact]
    public async Task A_non_seekable_input_exits_2()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // FIFOs are a Unix feature; CI runs on Linux.
        }

        string fifo = Path.Combine(_tree.Root, "work", "story.fifo");
        Directory.CreateDirectory(Path.GetDirectoryName(fifo)!);
        using (var mkfifo = System.Diagnostics.Process.Start("/usr/bin/mkfifo", [fifo]))
        {
            await mkfifo.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, mkfifo.ExitCode);
        }

        // Opening a FIFO for reading blocks until a writer opens it.
        // The CLI may close its end before the writer finishes (EPIPE); that is fine here.
        string content = ExampleStory().ToJsonString();
        Task writer = Task.Run(
            () =>
            {
                try
                {
                    File.WriteAllText(fifo, content);
                }
                catch (IOException)
                {
                }
            },
            TestContext.Current.CancellationToken);
        string diff = Write("diff.patch", ExampleDiff);

        (int exitCode, string output, string error) = await RunAsync("--story", fifo, "--diff", diff);

        // The CLI refuses a FIFO without waiting for a writer, so the writer may open its end only after the CLI
        // has gone (Linux), and would then block for ever. Release it by opening the read end for a moment.
        Task first = await Task.WhenAny(writer, Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));
        if (first != writer)
        {
            using var release = new FileStream(fifo, FileMode.Open, FileAccess.Read);
        }

        await writer.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.Contains("is not a regular file", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_device_that_seeks_but_never_ends_exits_2()
    {
        // Elrond A2: /dev/zero seeks and reports length 0; it used to be read as an empty document (exit 1).
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string diff = Write("diff.patch", ExampleDiff);

        (int exitCode, string output, string error) = await RunAsync("--story", "/dev/zero", "--diff", diff);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.Contains("is not a regular file", error, StringComparison.Ordinal);
        Assert.Equal(2, (await RunAsync("--story", Write("story.json", ExampleStory().ToJsonString()), "--diff", "/dev/zero")).ExitCode);
    }

    public static TheoryData<string> NulOptions => ["--story", "--diff", "--snapshot"];

    [Theory]
    [MemberData(nameof(NulOptions))]
    public async Task A_path_containing_nul_exits_2(string option)
    {
        string story = Write("story.json", ExampleStory().ToJsonString());
        string diff = Write("diff.patch", ExampleDiff);
        string nul = Path.Combine(_tree.Root, "work", "a\0b");
        string[] args = option switch
        {
            "--story" => ["--story", nul, "--diff", diff],
            "--diff" => ["--story", story, "--diff", nul],
            _ => ["--story", story, "--snapshot", nul],
        };

        (int exitCode, string output, string error) = await RunAsync(args);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.StartsWith("error: ", error, StringComparison.Ordinal);
        Assert.DoesNotContain("internal error", error, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> UsageErrorsWithRealFiles => new()
    {
        // Each row would otherwise run (the files exist and the story is valid); only the usage check stops it.
        { "--story {story} --review-state {story} --diff {diff}", "give exactly one of --story or --review-state." },
        { "--story {story}", "--story needs --snapshot <dir> or --diff <file>." },
        { "--story {story} --snapshot {snapshot} --diff {diff}", "give --snapshot or --diff, not both." },
        { "--review-state {state} --snapshot {snapshot} --diff {diff}", "give --snapshot or --diff, not both." },
    };

    [Theory]
    [MemberData(nameof(UsageErrorsWithRealFiles))]
    public async Task Usage_errors_with_real_files_exit_2_with_their_own_message(string template, string message)
    {
        string story = Write("story.json", ExampleStory().ToJsonString());
        string state = Write("reviewstate.json", File.ReadAllText(SchemaFile("examples/reviewstate.example.json")));
        string diff = Write("diff.patch", ExampleDiff);
        string snapshot = WriteSnapshot();
        Assert.Equal(0, (await RunAsync("--story", story, "--diff", diff)).ExitCode); // control: the files are good

        string[] args = [.. template.Split(' ').Select(a => a.Replace("{story}", story, StringComparison.Ordinal)
            .Replace("{state}", state, StringComparison.Ordinal)
            .Replace("{diff}", diff, StringComparison.Ordinal)
            .Replace("{snapshot}", snapshot, StringComparison.Ordinal))];

        (int exitCode, string output, string error) = await RunAsync(args);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.StartsWith("error: " + message + "\n", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_inv_diff_3_note_prints_on_every_bare_diff_story_run()
    {
        // Elrond A1: also when the story has violations.
        JsonObject root = ExampleStory();
        root["groups"]![2]!["order"] = 0;
        string story = Write("story.json", root.ToJsonString());
        string diff = Write("diff.patch", ExampleDiff);

        (int exitCode, string output, string error) = await RunAsync("--story", story, "--diff", diff);

        Assert.Equal(1, exitCode);
        Assert.StartsWith("INV-GRP-4 ", output, StringComparison.Ordinal);
        Assert.Contains("INV-DIFF-3 was not checked", error, StringComparison.Ordinal);

        string malformed = Write("malformed.json", "{");
        Assert.Contains("INV-DIFF-3 was not checked", (await RunAsync("--story", malformed, "--diff", diff)).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_inv_diff_3_note_never_prints_with_a_snapshot()
    {
        // With a snapshot the binding is checked, or the story stopped before stage 3; either way no bare-diff note.
        string snapshot = WriteSnapshot();
        string malformed = Write("malformed.json", "{");

        (int exitCode, _, string error) = await RunAsync("--story", malformed, "--snapshot", snapshot);

        Assert.Equal(1, exitCode);
        Assert.DoesNotContain("INV-DIFF-3 was not checked", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unexpected_exception_exits_2_and_prints_only_its_type()
    {
        // Elrond A3: never 1 (the "violations" code), and no exception message, which may carry content.
        CliHost host = new(_tree.Root, () => throw new InvalidOperationException("S3CRET-MARKER"), new FakeProcessRunner());
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exitCode = await CliApp.RunAsync(["validate", "--story", "relative.json", "--diff", "relative.patch"], stdout, stderr, _ => null, host);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Contains("error: internal error (InvalidOperationException)", stderr.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET-MARKER", stderr.ToString(), StringComparison.Ordinal);
    }
}
