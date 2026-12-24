using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool hunks</c>, <c>prtool coverage</c> and <c>prtool story path</c> (Exp 1). Synthetic snapshots
/// written by the real snapshot writer and read through the real author-visible reader.
/// </summary>
public sealed class AuthoringCommandsTests : IDisposable
{
    private const string EvalCanary = "CANARY-EVAL-ONLY-TEXT";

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
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, _ => null, host);
        return (exitCode, stdout.ToString().ReplaceLineEndings("\n"), stderr.ToString().ReplaceLineEndings("\n"));
    }

    private string WriteStory(JsonObject story) => _tree.WriteFile(Path.Combine(_tree.Root, "work", "story.json"), story.ToJsonString());

    private string WriteSnapshot(string? diff = null, IReadOnlyList<ExcludedFile>? excluded = null, string? pullRequestJson = null, string? commitsJson = null, string? reviewsJson = null)
    {
        var input = new SnapshotInput
        {
            PrRef = ExamplePrRef,
            FetchedAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero),
            ToolVersion = "0.1.0",
            DiffSource = DiffSource.GhPrDiff,
            PullRequestJson = Encoding.UTF8.GetBytes(pullRequestJson ?? """{"number":42,"title":"Example","body":"An example change.","commits":0}"""),
            CommitsJson = Encoding.UTF8.GetBytes(commitsJson ?? "[]"),
            ReviewsJson = Encoding.UTF8.GetBytes(reviewsJson ?? "[]"),
            ReviewCommentsJson = Encoding.UTF8.GetBytes($$"""[{"id":1,"user":{"login":"example-reviewer"},"body":"{{EvalCanary}}","path":"src/Widgets/WidgetService.cs","line":12,"created_at":"2026-12-01T13:00:00Z"}]"""),
            IssueCommentsJson = Encoding.UTF8.GetBytes("[]"),
            Diff = new ExcludedDiff(diff ?? ExampleDiff, excluded ?? []),
            Files = [new TouchedFile(Side.Head, "src/Widgets/WidgetOptions.cs", Encoding.UTF8.GetBytes("1\n2\n3\n4\n5\n6\n"))],
        };

        return SnapshotWriter.Write(Path.Combine(_tree.Root, "raw"), input).SnapshotDirectory;
    }

    // ---- show ----

    private const string PostReviewCanary = "CANARY-POST-REVIEW-COMMIT";

    private string WriteSnapshotWithHistory(string body = "Adds the widget options.")
    {
        string pr = new JsonObject { ["number"] = 42, ["title"] = "Add widget options", ["body"] = body, ["commits"] = 2 }.ToJsonString();
        string commits = """
            [
              {"sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","commit":{"message":"Add options type\n\nExplains why.","author":{"date":"2026-12-01T10:00:00Z"},"committer":{"date":"2026-12-01T10:00:00Z"}}},
              {"sha":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","commit":{"message":"__CANARY__","author":{"date":"2026-12-02T10:00:00Z"},"committer":{"date":"2026-12-02T10:00:00Z"}}}
            ]
            """.Replace("__CANARY__", PostReviewCanary, StringComparison.Ordinal);
        string reviews = """[{"id":1,"state":"COMMENTED","submitted_at":"2026-12-01T12:00:00Z"}]""";
        return WriteSnapshot(pullRequestJson: pr, commitsJson: commits, reviewsJson: reviews);
    }

    [Fact]
    public async Task Show_prints_the_title_body_and_only_the_commits_before_the_first_review()
    {
        string snapshot = WriteSnapshotWithHistory();

        (int exit, string output, string error) = await RunAsync("show", "--snapshot", snapshot);

        Assert.Equal(0, exit);
        Assert.Equal(string.Empty, error);
        Assert.Contains("PR: example-org/example-repo#42", output, StringComparison.Ordinal);
        Assert.Contains("Title: Add widget options", output, StringComparison.Ordinal);
        Assert.Contains("Adds the widget options.", output, StringComparison.Ordinal);
        Assert.Contains("Commits before the first review (1):", output, StringComparison.Ordinal);
        Assert.Contains("aaaaaaa", output, StringComparison.Ordinal);
        Assert.Contains("Add options type", output, StringComparison.Ordinal);
        Assert.Contains("Explains why.", output, StringComparison.Ordinal);

        // Eval-only data is unreachable: the post-review commit and the review comment never appear.
        Assert.DoesNotContain(PostReviewCanary, output, StringComparison.Ordinal);
        Assert.DoesNotContain("bbbbbbb", output, StringComparison.Ordinal);
        Assert.DoesNotContain(EvalCanary, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_json_has_the_documented_fields_and_no_eval_only_data()
    {
        string snapshot = WriteSnapshotWithHistory();

        (int exit, string output, _) = await RunAsync("show", "--snapshot", snapshot, "--json");

        Assert.Equal(0, exit);
        using JsonDocument doc = JsonDocument.Parse(output);
        JsonElement root = doc.RootElement;
        Assert.Equal(42, root.GetProperty("prRef").GetProperty("number").GetInt32());
        Assert.Equal("Add widget options", root.GetProperty("title").GetString());
        Assert.Equal("Adds the widget options.", root.GetProperty("body").GetString());
        JsonElement commit = Assert.Single(root.GetProperty("commits").EnumerateArray());
        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", commit.GetProperty("sha").GetString());
        Assert.Equal("Add options type\n\nExplains why.", commit.GetProperty("message").GetString());
        Assert.DoesNotContain(PostReviewCanary, output, StringComparison.Ordinal);
        Assert.DoesNotContain(EvalCanary, output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_replaces_terminal_escape_sequences_and_bidi_overrides_in_text_mode()
    {
        string snapshot = WriteSnapshotWithHistory(body: "before \u001b[31mred\u001b[0m \u202Eevil\u202C after");

        (int exit, string output, _) = await RunAsync("show", "--snapshot", snapshot);

        Assert.Equal(0, exit);
        Assert.DoesNotContain('\u001b', output);
        Assert.DoesNotContain('\u202E', output);
        Assert.Contains("before \uFFFD[31mred\uFFFD[0m \uFFFDevil\uFFFD after", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_with_no_description_says_so()
    {
        string snapshot = WriteSnapshot(pullRequestJson: """{"number":42,"title":"Example","body":null,"commits":0}""");

        (int exit, string output, _) = await RunAsync("show", "--snapshot", snapshot);

        Assert.Equal(0, exit);
        Assert.Contains("(no description)", output, StringComparison.Ordinal);
        Assert.Contains("Commits before the first review (0):", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_errors_name_the_class_and_path_and_say_which_directory_is_expected()
    {
        string snapshot = WriteSnapshot();
        string inside = Path.Combine(snapshot, "author-visible");

        (int exit, string output, string error) = await RunAsync("show", "--snapshot", inside);

        Assert.Equal(2, exit);
        Assert.Equal(string.Empty, output);
        Assert.StartsWith("error: SnapshotException at ", error, StringComparison.Ordinal);
        Assert.Contains("--snapshot takes the snapshot directory", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Example", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Show_without_snapshot_or_with_a_bad_option_exits_2()
    {
        Assert.Equal(2, (await RunAsync("show")).ExitCode);
        Assert.Equal(2, (await RunAsync("show", "--bogus")).ExitCode);
    }

    // ---- story render ----

    [Fact]
    public async Task Render_writes_a_script_free_page_next_to_the_story_with_both_views()
    {
        string snapshot = WriteSnapshot();
        string story = WriteStory(ExampleStory());

        (int exit, string output, string error) = await RunAsync("story", "render", "--story", story, "--snapshot", snapshot);

        Assert.Equal(0, exit);
        string page = Path.ChangeExtension(story, ".html");
        Assert.Equal(page, output.Trim());
        Assert.Contains("keep it local", error, StringComparison.Ordinal);
        string html = File.ReadAllText(page);
        Assert.StartsWith("<!doctype html>", html, StringComparison.Ordinal);
        Assert.Contains("Content-Security-Policy", html, StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" onclick", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Harden widget creation", html, StringComparison.Ordinal);
        Assert.Contains("src/Widgets/WidgetService.cs", html, StringComparison.Ordinal);
        Assert.Contains("class=\"l a\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"v-files\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(EvalCanary, html, StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(page));
        }
    }

    [Fact]
    public async Task Validate_require_class_fails_a_change_without_a_class_and_passes_when_all_have_one()
    {
        string snapshot = WriteSnapshot();
        JsonObject story = ExampleStory();
        string classified = WriteStory(story);

        (int okExit, string okOut, _) = await RunAsync("validate", "--story", classified, "--snapshot", snapshot, "--require-class");
        Assert.Equal(0, okExit);
        Assert.Contains("ok: valid", okOut, StringComparison.Ordinal);

        story["changes"]![0]!.AsObject().Remove("class");
        string unclassified = WriteStory(story);

        (int badExit, string badOut, string badErr) = await RunAsync("validate", "--story", unclassified, "--snapshot", snapshot, "--require-class");
        Assert.Equal(1, badExit);
        Assert.Contains("PROFILE-CLASS /changes/0/class", badOut, StringComparison.Ordinal);
        Assert.DoesNotContain("ok: valid", badOut, StringComparison.Ordinal);
        Assert.Contains("1 violation(s)", badErr, StringComparison.Ordinal);

        // Without the flag an unclassified story is still valid (the schema allows it).
        Assert.Equal(0, (await RunAsync("validate", "--story", unclassified, "--snapshot", snapshot)).ExitCode);
        // The flag is for stories only.
        Assert.Equal(2, (await RunAsync("validate", "--review-state", unclassified, "--require-class")).ExitCode);
    }

    [Fact]
    public async Task Render_puts_no_line_break_between_code_lines_which_would_double_space_them()
    {
        string snapshot = WriteSnapshot();
        string story = WriteStory(ExampleStory());

        Assert.Equal(0, (await RunAsync("story", "render", "--story", story, "--snapshot", snapshot)).ExitCode);

        string html = File.ReadAllText(Path.ChangeExtension(story, ".html"));
        Assert.Contains("</span><span class=\"l ", html, StringComparison.Ordinal);
        Assert.DoesNotContain("</span>\n<span class=\"l ", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_has_a_category_view_with_trivial_first_and_an_unclassified_change_counts_as_significant()
    {
        JsonObject story = ExampleStory();
        JsonArray changes = story["changes"]!.AsArray();
        changes[0]!.AsObject().Remove("class");
        string snapshot = WriteSnapshot();
        string storyPath = WriteStory(story);

        Assert.Equal(0, (await RunAsync("story", "render", "--story", storyPath, "--snapshot", snapshot)).ExitCode);

        string html = File.ReadAllText(Path.ChangeExtension(storyPath, ".html"));
        Assert.Contains("id=\"v-cat\"", html, StringComparison.Ordinal);
        Assert.Contains("<label for=\"v-cat\">Category</label>", html, StringComparison.Ordinal);
        int trivial = html.IndexOf("id=\"c-trivial\"", StringComparison.Ordinal);
        int supporting = html.IndexOf("id=\"c-supporting\"", StringComparison.Ordinal);
        int significant = html.IndexOf("id=\"c-significant\"", StringComparison.Ordinal);
        Assert.True(trivial >= 0 && trivial < supporting && supporting < significant);
        Assert.Contains("--c:0\"", html, StringComparison.Ordinal);
        Assert.Contains("significant (unclassified)", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_shows_the_files_as_a_collapsible_tree_and_groups_with_children_as_collapsible()
    {
        string snapshot = WriteSnapshot();
        string story = WriteStory(ExampleStory());

        Assert.Equal(0, (await RunAsync("story", "render", "--story", story, "--snapshot", snapshot)).ExitCode);

        string html = File.ReadAllText(Path.ChangeExtension(story, ".html"));
        Assert.Contains("<ul class=\"tree\">", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"dir\">", html, StringComparison.Ordinal);
        Assert.Contains("<li><a href=\"#f1\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_renders_the_subset_and_never_lets_raw_html_or_unsafe_links_through()
    {
        string html = Stories.MarkdownLite.Render(
            "## Title\n\nSome **bold**, *italic* and `a <b> span`.\n\n- one\n- two\n\n1. first\n\n```\n<script>x()</script>\n```\n\n[ok](https://example.com/a?b=1&c=2) [bad](javascript:alert(1)) <img src=x onerror=alert(1)>");

        Assert.Contains("<h4 class=\"md\">Title</h4>", html, StringComparison.Ordinal);
        Assert.Contains("<strong>bold</strong>", html, StringComparison.Ordinal);
        Assert.Contains("<em>italic</em>", html, StringComparison.Ordinal);
        Assert.Contains("<code>a &lt;b&gt; span</code>", html, StringComparison.Ordinal);
        Assert.Contains("<ul><li>one</li><li>two</li></ul>", html, StringComparison.Ordinal);
        Assert.Contains("<ol><li>first</li></ol>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;x()&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("<a href=\"https://example.com/a?b=1&amp;c=2\" rel=\"noreferrer noopener\">ok</a>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"javascript", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_encodes_every_piece_of_text_from_the_story_and_the_diff()
    {
        JsonObject story = ExampleStory();
        story["groups"]![0]!["title"] = "<script>alert(1)</script>";
        story["changes"]![0]!["reason"] = "\"><img src=x onerror=alert(1)>";
        string snapshot = WriteSnapshot(diff: ExampleDiff.Replace("class WidgetService", "class <b>WidgetService</b>", StringComparison.Ordinal));
        // The edited diff has a different fingerprint only if its shape changed; a same-shape edit keeps the story valid.
        string storyPath = WriteStory(story);

        (int exit, _, _) = await RunAsync("story", "render", "--story", storyPath, "--snapshot", snapshot);

        Assert.Equal(0, exit);
        string html = File.ReadAllText(Path.ChangeExtension(storyPath, ".html"));
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img src=x", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>WidgetService</b>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Render_refuses_a_story_that_does_not_validate_and_writes_nothing()
    {
        JsonObject story = ExampleStory();
        story["diffFingerprint"] = "dfp1-" + new string('0', 64);
        string snapshot = WriteSnapshot();
        string storyPath = WriteStory(story);

        (int exit, string output, string error) = await RunAsync("story", "render", "--story", storyPath, "--snapshot", snapshot);

        Assert.Equal(1, exit);
        Assert.Contains("INV-DIFF-1", output, StringComparison.Ordinal);
        Assert.Contains("not valid", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.ChangeExtension(storyPath, ".html")));
    }

    [Fact]
    public async Task Render_out_writes_where_asked_and_never_over_the_story_or_through_a_link()
    {
        string snapshot = WriteSnapshot();
        string storyPath = WriteStory(ExampleStory());
        string chosen = Path.Combine(_tree.Root, "work", "chosen.html");

        Assert.Equal(0, (await RunAsync("story", "render", "--story", storyPath, "--snapshot", snapshot, "--out", chosen)).ExitCode);
        Assert.True(File.Exists(chosen));
        Assert.False(File.Exists(Path.ChangeExtension(storyPath, ".html")));

        (int overStory, _, string overError) = await RunAsync("story", "render", "--story", storyPath, "--snapshot", snapshot, "--out", storyPath);
        Assert.Equal(2, overStory);
        Assert.Contains("overwrite the story", overError, StringComparison.Ordinal);

        if (!OperatingSystem.IsWindows())
        {
            string victim = _tree.WriteFile(Path.Combine(_tree.Root, "work", "victim.txt"), "keep me");
            string link = Path.Combine(_tree.Root, "work", "link.html");
            File.CreateSymbolicLink(link, victim);

            (int viaLink, _, string linkError) = await RunAsync("story", "render", "--story", storyPath, "--snapshot", snapshot, "--out", link);

            Assert.Equal(2, viaLink);
            Assert.Contains("symbolic link", linkError, StringComparison.Ordinal);
            Assert.Equal("keep me", File.ReadAllText(victim));
        }
    }

    [Fact]
    public async Task Render_without_its_arguments_exits_2()
    {
        Assert.Equal(2, (await RunAsync("story", "render")).ExitCode);
        Assert.Equal(2, (await RunAsync("story", "render", "--story", "x.json")).ExitCode);
        Assert.Equal(2, (await RunAsync("story", "render", "--bogus")).ExitCode);
    }

    // ---- hunks ----

    [Fact]
    public async Task Hunks_lists_every_unit_with_id_kind_ranges_counts_and_context()
    {
        string snapshot = WriteSnapshot();

        (int exitCode, string output, string error) = await RunAsync("hunks", "--snapshot", snapshot);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, error);
        string[] rows = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, rows.Length);
        Assert.Equal("h1-16dadbb3bc3d5a6e\tmodify\tsrc/Widgets/WidgetService.cs\t-10,6\t+10,8\t+3\t-1\tpublic sealed class WidgetService", rows[0]);
        Assert.Equal("h1-4f018df856fca1c3\tadd\tsrc/Widgets/WidgetOptions.cs\t-0,0\t+1,6\t+6\t-0\t", rows[1]);
        Assert.StartsWith("h1-a703b888bf673f14\tmodify\ttests/Widgets.Tests/WidgetServiceTests.cs\t-20,3\t+20,10\t+7\t-0\t", rows[2], StringComparison.Ordinal);
        Assert.Equal("f1-d0914e4f56b28a49\trename\tdocs/old-name.md -> docs/new-name.md\t\t\t+0\t-0\t", rows[3]);
    }

    [Fact]
    public async Task Hunks_json_has_the_documented_fields()
    {
        string snapshot = WriteSnapshot();

        (int exitCode, string output, _) = await RunAsync("hunks", "--snapshot", snapshot, "--json");

        Assert.Equal(0, exitCode);
        using JsonDocument doc = JsonDocument.Parse(output);
        JsonElement root = doc.RootElement;
        Assert.Equal("example-org", root.GetProperty("prRef").GetProperty("owner").GetString());
        Assert.Equal(42, root.GetProperty("prRef").GetProperty("number").GetInt32());
        Assert.StartsWith("dfp1-", root.GetProperty("diffFingerprint").GetString(), StringComparison.Ordinal);

        JsonElement[] hunks = [.. root.GetProperty("hunks").EnumerateArray()];
        Assert.Equal(4, hunks.Length);
        JsonElement modify = hunks[0];
        Assert.Equal("h1-16dadbb3bc3d5a6e", modify.GetProperty("id").GetString());
        Assert.Equal("hunk", modify.GetProperty("unit").GetString());
        Assert.StartsWith("f1-", modify.GetProperty("fileId").GetString(), StringComparison.Ordinal);
        Assert.Equal("src/Widgets/WidgetService.cs", modify.GetProperty("path").GetString());
        Assert.Equal("src/Widgets/WidgetService.cs", modify.GetProperty("oldPath").GetString());
        Assert.Equal("modify", modify.GetProperty("kind").GetString());
        Assert.Equal(10, modify.GetProperty("oldRange").GetProperty("start").GetInt32());
        Assert.Equal(6, modify.GetProperty("oldRange").GetProperty("count").GetInt32());
        Assert.Equal(8, modify.GetProperty("newRange").GetProperty("count").GetInt32());
        Assert.Equal(3, modify.GetProperty("added").GetInt32());
        Assert.Equal(1, modify.GetProperty("removed").GetInt32());
        Assert.Equal("public sealed class WidgetService", modify.GetProperty("context").GetString());

        JsonElement added = hunks[1];
        Assert.Equal("add", added.GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, added.GetProperty("oldPath").ValueKind);

        JsonElement rename = hunks[3];
        Assert.Equal("file", rename.GetProperty("unit").GetString());
        Assert.Equal("rename", rename.GetProperty("kind").GetString());
        Assert.Equal("docs/old-name.md", rename.GetProperty("oldPath").GetString());
        Assert.Equal("docs/new-name.md", rename.GetProperty("newPath").GetString());
        Assert.Equal(JsonValueKind.Null, rename.GetProperty("oldRange").ValueKind);
    }

    [Fact]
    public async Task Hunk_option_prints_only_that_hunks_text()
    {
        string snapshot = WriteSnapshot();

        (int exitCode, string output, _) = await RunAsync("hunks", "--snapshot", snapshot, "--hunk", "h1-16dadbb3bc3d5a6e");

        Assert.Equal(0, exitCode);
        Assert.Equal(
            "@@ -10,6 +10,8 @@ public sealed class WidgetService\n     public Widget Create(string name)\n     {\n"
            + "-        var widget = new Widget(name);\n+        ArgumentException.ThrowIfNullOrWhiteSpace(name);\n"
            + "+        var widget = new Widget(name, _options.DefaultColour);\n+        _logger.LogInformation(\"Created widget\");\n"
            + "         return widget;\n     }\n \n",
            output);
        Assert.DoesNotContain("WidgetOptions", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hunk_option_with_a_file_id_prints_the_entry_header_and_json_wraps_the_text()
    {
        string snapshot = WriteSnapshot();

        (_, string text, _) = await RunAsync("hunks", "--snapshot", snapshot, "--hunk", "f1-d0914e4f56b28a49");
        (int exitCode, string json, _) = await RunAsync("hunks", "--snapshot", snapshot, "--hunk", "f1-d0914e4f56b28a49", "--json");

        Assert.StartsWith("diff --git a/docs/old-name.md b/docs/new-name.md\n", text, StringComparison.Ordinal);
        Assert.Contains("rename to docs/new-name.md", text, StringComparison.Ordinal);
        Assert.Equal(0, exitCode);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal("f1-d0914e4f56b28a49", doc.RootElement.GetProperty("id").GetString());
        Assert.Equal("rename", doc.RootElement.GetProperty("kind").GetString());
        Assert.Equal(text.TrimEnd('\n'), doc.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Hunk_option_with_an_unknown_id_exits_1_and_prints_nothing_to_stdout()
    {
        string snapshot = WriteSnapshot();

        (int exitCode, string output, string error) = await RunAsync("hunks", "--snapshot", snapshot, "--hunk", "h1-0000000000000000");

        Assert.Equal(1, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.StartsWith("error: no hunk or file unit", error, StringComparison.Ordinal);
        Assert.DoesNotContain("h1-0000000000000000", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hunks_marks_excluded_file_hunks_and_binary_files()
    {
        const string Diff = "diff --git a/config/example.key b/config/example.key\n"
            + "new file mode 100644\nindex 0000000..3333333\n--- /dev/null\n+++ b/config/example.key\n@@ -0,0 +1,2 @@\n"
            + "+[[EXCLUDED_FILE:1]]\n+[[EXCLUDED_FILE:1]]\n"
            + "diff --git a/assets/logo.bin b/assets/logo.bin\nnew file mode 100644\nindex 0000000..4444444\nBinary files /dev/null and b/assets/logo.bin differ\n";
        string snapshot = WriteSnapshot(Diff, [new ExcludedFile("config/example.key", Side.Head, "key-material-extension")]);

        (int exitCode, string output, _) = await RunAsync("hunks", "--snapshot", snapshot);

        Assert.Equal(0, exitCode);
        string[] rows = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, rows.Length);
        Assert.Contains("\texcluded\tconfig/example.key\t", rows[0], StringComparison.Ordinal);
        Assert.Contains("\tbinary\tassets/logo.bin\t", rows[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hunks_and_coverage_never_surface_eval_only_data()
    {
        string snapshot = WriteSnapshot();
        string story = WriteStory(ExampleStory());

        (_, string list, string listError) = await RunAsync("hunks", "--snapshot", snapshot, "--json");
        (_, string one, _) = await RunAsync("hunks", "--snapshot", snapshot, "--hunk", "h1-16dadbb3bc3d5a6e");
        (_, string coverage, string coverageError) = await RunAsync("coverage", "--story", story, "--snapshot", snapshot, "--json");

        foreach (string text in new[] { list, listError, one, coverage, coverageError })
        {
            Assert.DoesNotContain(EvalCanary, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Hunks_errors_name_the_error_class_and_the_path_only()
    {
        string missing = Path.Combine(_tree.Root, "raw", "example-org", "example-repo", "404");

        (int exitCode, string output, string error) = await RunAsync("hunks", "--snapshot", missing);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.Matches(@"^error: \w+Exception at " + System.Text.RegularExpressions.Regex.Escape(missing) + @"( \(--snapshot takes the snapshot directory [^)]*\))?\n$", error);
    }

    [Fact]
    public async Task Hunks_without_snapshot_or_with_a_bad_option_exits_2()
    {
        (int noSnapshot, _, string error) = await RunAsync("hunks");
        (int badOption, _, _) = await RunAsync("hunks", "--nope");

        Assert.Equal(2, noSnapshot);
        Assert.Contains("--snapshot", error, StringComparison.Ordinal);
        Assert.Equal(2, badOption);
    }

    // ---- coverage ----

    [Fact]
    public async Task Coverage_of_the_example_story_is_full_and_exits_0()
    {
        string snapshot = WriteSnapshot();
        string story = WriteStory(ExampleStory());

        (int exitCode, string output, _) = await RunAsync("coverage", "--story", story, "--snapshot", snapshot);
        (int jsonExit, string json, _) = await RunAsync("coverage", "--story", story, "--snapshot", snapshot, "--json");

        Assert.Equal(0, exitCode);
        Assert.Equal("4 of 4 units fully covered; 0 uncovered, 0 double-covered, 0 change(s) in no group.\n", output);
        Assert.Equal(0, jsonExit);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("covered").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("evaluated").GetBoolean());
        Assert.Equal(4, doc.RootElement.GetProperty("units").GetInt32());
        Assert.Equal(0, doc.RootElement.GetProperty("uncoveredCount").GetInt32());
    }

    [Fact]
    public async Task Coverage_lists_an_uncovered_hunk_and_exits_1()
    {
        string snapshot = WriteSnapshot();
        JsonObject story = ExampleStory();
        RemoveChange(story, "c4");

        (int exitCode, string output, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot);
        (_, string json, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot, "--json");

        Assert.Equal(1, exitCode);
        Assert.Contains("3 of 4 units fully covered; 1 uncovered, 0 double-covered", output, StringComparison.Ordinal);
        Assert.Contains("h1-4f018df856fca1c3\tsrc/Widgets/WidgetOptions.cs\t6 of 6 line units", output, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("covered").GetBoolean());
        JsonElement entry = Assert.Single(doc.RootElement.GetProperty("uncovered").EnumerateArray());
        Assert.Equal("h1-4f018df856fca1c3", entry.GetProperty("id").GetString());
        Assert.Equal("hunk", entry.GetProperty("unit").GetString());
        Assert.Equal(6, entry.GetProperty("uncoveredLineUnits").GetInt32());
        Assert.Equal(6, entry.GetProperty("totalLineUnits").GetInt32());
    }

    [Fact]
    public async Task Coverage_counts_only_the_uncovered_lines_of_a_partly_covered_hunk()
    {
        string snapshot = WriteSnapshot();
        JsonObject story = ExampleStory();
        JsonNode c4 = story["changes"]!.AsArray().Single(c => c!["id"]!.GetValue<string>() == "c4")!;
        c4["selection"] = JsonNode.Parse("""[{"side":"head","startLine":1,"endLine":3}]""");

        (int exitCode, _, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot);
        (_, string json, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot, "--json");

        Assert.Equal(1, exitCode);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement entry = Assert.Single(doc.RootElement.GetProperty("uncovered").EnumerateArray());
        Assert.Equal("h1-4f018df856fca1c3", entry.GetProperty("id").GetString());
        Assert.Equal(3, entry.GetProperty("uncoveredLineUnits").GetInt32());
        Assert.Equal(6, entry.GetProperty("totalLineUnits").GetInt32());
    }

    [Fact]
    public async Task Coverage_lists_a_double_covered_hunk_with_the_changes_that_cover_it()
    {
        string snapshot = WriteSnapshot();
        JsonObject story = ExampleStory();
        var twin = (JsonObject)story["changes"]!.AsArray().Single(c => c!["id"]!.GetValue<string>() == "c4")!.DeepClone();
        twin["id"] = "c7";
        story["changes"]!.AsArray().Add(twin);
        story["ungroupedChangeIds"]!.AsArray().Add("c7");

        (int exitCode, string output, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot);
        (_, string json, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot, "--json");

        Assert.Equal(1, exitCode);
        Assert.Contains("0 uncovered, 1 double-covered", output, StringComparison.Ordinal);
        Assert.Contains("h1-4f018df856fca1c3\tsrc/Widgets/WidgetOptions.cs\t6 line units; changes 3, 6", output, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement entry = Assert.Single(doc.RootElement.GetProperty("doubleCovered").EnumerateArray());
        Assert.Equal("h1-4f018df856fca1c3", entry.GetProperty("id").GetString());
        Assert.Equal(6, entry.GetProperty("lineUnits").GetInt32());
        Assert.Equal([3, 6], entry.GetProperty("changeIndexes").EnumerateArray().Select(e => e.GetInt32()));
    }

    [Fact]
    public async Task Coverage_reports_a_change_in_no_group_as_unplaced_and_exits_1()
    {
        string snapshot = WriteSnapshot();
        JsonObject story = ExampleStory();
        foreach (JsonNode? group in story["groups"]!.AsArray())
        {
            JsonArray ids = group!["changeIds"]!.AsArray();
            foreach (JsonNode? id in ids.Where(i => i!.GetValue<string>() == "c4").ToList())
            {
                ids.Remove(id);
            }
        }

        (int exitCode, string output, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot);
        (_, string json, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot, "--json");

        Assert.Equal(1, exitCode);
        Assert.Contains("0 uncovered, 0 double-covered, 1 change(s) in no group.", output, StringComparison.Ordinal);
        Assert.Contains("unplaced: INV-GRP-8 ", output, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Single(doc.RootElement.GetProperty("unplaced").EnumerateArray());
    }

    [Fact]
    public async Task Coverage_says_so_when_an_earlier_validation_stage_fails()
    {
        string snapshot = WriteSnapshot();
        JsonObject story = ExampleStory();
        story["prRef"]!["headSha"] = new string('3', 40);

        (int exitCode, string output, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot);
        (_, string json, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot, "--json");

        Assert.Equal(1, exitCode);
        Assert.StartsWith("coverage not evaluated", output, StringComparison.Ordinal);
        Assert.Contains("INV-DIFF-3", output, StringComparison.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.False(doc.RootElement.GetProperty("evaluated").GetBoolean());
        Assert.False(doc.RootElement.GetProperty("covered").GetBoolean());
        Assert.Equal("INV-DIFF-3", doc.RootElement.GetProperty("blocking")[0].GetProperty("code").GetString());
    }

    [Fact]
    public async Task Coverage_notes_other_violations_without_failing_full_coverage()
    {
        string snapshot = WriteSnapshot();
        JsonObject story = ExampleStory();
        story["changes"]![0]!["anchor"]!["path"] = "wrong/path.cs";

        (int exitCode, string output, _) = await RunAsync("coverage", "--story", WriteStory(story), "--snapshot", snapshot);

        // An anchor fault is not a coverage fault: coverage is complete, and the note points at validate.
        Assert.Equal(0, exitCode);
        Assert.Contains("fully covered", output, StringComparison.Ordinal);
        Assert.Contains("note: 1 other validator violation(s); run prtool validate", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Coverage_usage_and_io_errors_exit_2()
    {
        string snapshot = WriteSnapshot();
        string missingStory = Path.Combine(_tree.Root, "work", "nope.json");

        (int noOptions, _, _) = await RunAsync("coverage");
        (int noSnapshot, _, _) = await RunAsync("coverage", "--story", missingStory);
        (int missing, string output, string error) = await RunAsync("coverage", "--story", missingStory, "--snapshot", snapshot);
        (int badOption, _, _) = await RunAsync("coverage", "--nope");

        Assert.Equal([2, 2, 2, 2], [noOptions, noSnapshot, missing, badOption]);
        Assert.Equal(string.Empty, output);
        Assert.Matches(@"^error: \w+Exception at " + System.Text.RegularExpressions.Regex.Escape(missingStory) + "\n$", error);
    }

    private static UnixFileMode ModeOf(string path) =>
        OperatingSystem.IsWindows() ? throw new PlatformNotSupportedException() : File.GetUnixFileMode(path);

    private static void SetMode(string path, UnixFileMode mode)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        File.SetUnixFileMode(path, mode);
    }

    private static void RemoveChange(JsonObject story, string id)
    {
        JsonArray changes = story["changes"]!.AsArray();
        changes.Remove(changes.Single(c => c!["id"]!.GetValue<string>() == id));
        foreach (JsonNode? group in story["groups"]!.AsArray())
        {
            JsonArray ids = group!["changeIds"]!.AsArray();
            foreach (JsonNode? match in ids.Where(i => i!.GetValue<string>() == id).ToList())
            {
                ids.Remove(match);
            }
        }
    }

    // ---- story path ----

    [Fact]
    public async Task Story_path_creates_the_owner_only_folder_and_prints_its_absolute_path()
    {
        string expectedRoot = PrTooling.Cli.PurgeCommand.RealPath(_tree.SolutionRoot)!;

        (int exitCode, string output, string error) = await RunAsync("story", "path", "example-org/example-repo#7");

        string expected = expectedRoot + "/stories/example-org/example-repo/7";
        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, error);
        Assert.Equal(expected + "\n", output);
        Assert.True(Directory.Exists(expected));
        foreach (string dir in new[] { "stories", "stories/example-org", "stories/example-org/example-repo", "stories/example-org/example-repo/7" })
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, ModeOf(Path.Combine(expectedRoot, dir)));
        }
    }

    [Fact]
    public async Task Story_path_is_idempotent_and_tightens_a_loose_existing_folder()
    {
        (_, string first, _) = await RunAsync("story", "path", "example-org/example-repo#7");
        string folder = first.TrimEnd('\n');
        SetMode(folder, (UnixFileMode)Convert.ToInt32("755", 8));

        (int exitCode, string second, _) = await RunAsync("story", "path", "example-org/example-repo#7");

        Assert.Equal(0, exitCode);
        Assert.Equal(first, second);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, ModeOf(folder));
    }

    [Theory]
    [InlineData("example-org/example-repo")]
    [InlineData("example-org/example-repo#0")]
    [InlineData("../x/y#1")]
    [InlineData("example-org/example-repo#1/../../..")]
    public async Task Story_path_refuses_a_bad_reference_and_creates_nothing(string reference)
    {
        (int exitCode, string output, string error) = await RunAsync("story", "path", reference);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.StartsWith("error: ", error, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_tree.SolutionRoot, "stories")));
    }

    [Fact]
    public async Task Story_path_refuses_a_symbolic_link_in_the_way()
    {
        string outside = ConfigTestTree.CreatePrivateDirectory(Path.Combine(_tree.Root, "outside"));
        Directory.CreateSymbolicLink(Path.Combine(_tree.SolutionRoot, "stories"), outside);

        (int exitCode, string output, string error) = await RunAsync("story", "path", "example-org/example-repo#7");

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, output);
        Assert.Contains("refused", error, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(outside));
    }

    [Fact]
    public async Task Story_path_without_a_solution_root_exits_2()
    {
        using var bare = new ConfigTestTree(withSolution: false);
        CliHost host = bare.Host(new FakeProcessRunner(), bare.Root);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exitCode = await CliApp.RunAsync(["story", "path", "example-org/example-repo#7"], stdout, stderr, _ => null, host);

        Assert.Equal(2, exitCode);
        Assert.Equal(string.Empty, stdout.ToString());
        Assert.Contains("PrTooling.slnx", stderr.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Stories_folder_is_gitignored()
    {
        string root = Path.GetDirectoryName(SchemaFile("README.md"))!;
        string ignore = File.ReadAllText(Path.Combine(root, "..", "..", ".gitignore"));

        Assert.Contains("\n/stories/\n", ignore.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }
}
