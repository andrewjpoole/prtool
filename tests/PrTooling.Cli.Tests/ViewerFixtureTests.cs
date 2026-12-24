using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Authoring;
using PrTooling.Cli.Stories;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// The synthetic tree the browser tests serve (<c>fixtures/synthetic/viewer</c>): a snapshot and a story, generated
/// by <see cref="Generate_the_viewer_fixture"/> and committed. The guard test keeps the committed copy valid when the
/// schema or the validator changes; regenerate with
/// <c>PRTOOL_WRITE_VIEWER_FIXTURE=$PWD/fixtures/synthetic/viewer dotnet test --project tests/PrTooling.Cli.Tests --filter-method "*Generate_the_viewer_fixture"</c>.
/// </summary>
public sealed class ViewerFixtureTests
{
    private const int Generated = 22;

    private static readonly PrRef ExamplePrRef = new()
    {
        Owner = "example-org",
        Repo = "example-repo",
        Number = 42,
        BaseSha = "1111111111111111111111111111111111111111",
        HeadSha = "2222222222222222222222222222222222222222",
    };

    private static string RepoFile(string relative)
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

    [Fact]
    public void Generate_the_viewer_fixture()
    {
        string? target = Environment.GetEnvironmentVariable("PRTOOL_WRITE_VIEWER_FIXTURE");
        Assert.SkipWhen(string.IsNullOrEmpty(target), "set PRTOOL_WRITE_VIEWER_FIXTURE to a directory to regenerate the viewer fixture");
        string root = target!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        ConfigTestTree.CreatePrivateDirectory(Path.Combine(root, "fixtures"));

        // Diff: the schema example, then generated new files with long hunks so the page scrolls.
        var diff = new StringBuilder(File.ReadAllText(RepoFile("docs/schema/examples/prstory.example.diff")));
        var files = new List<TouchedFile> { new(Side.Head, "src/Widgets/WidgetOptions.cs", Encoding.UTF8.GetBytes("1\n2\n3\n4\n5\n6\n")) };
        var generatedPaths = new List<(string Path, int Lines)>();
        for (int i = 1; i <= Generated; i++)
        {
            string path = i % 5 == 0 ? $"docs/guide{i:00}.md" : i % 3 == 0 ? $"tests/Feature{i:00}/Feature{i:00}Tests.cs" : $"src/Feature{i:00}/Handler{i:00}.cs";
            int lines = 18 + (i * 3 % 17);
            generatedPaths.Add((path, lines));
            diff.Append(System.Globalization.CultureInfo.InvariantCulture, $"diff --git a/{path} b/{path}\nnew file mode 100644\nindex 0000000..{i:0000000}\n--- /dev/null\n+++ b/{path}\n@@ -0,0 +1,{lines} @@\n");
            var content = new StringBuilder();
            for (int n = 1; n <= lines; n++)
            {
                string line = path.EndsWith(".md", StringComparison.Ordinal) ? $"Line {n} of guide {i}." : $"    var value{n} = Compute{i:00}({n}); // step {n}";
                diff.Append('+').Append(line).Append('\n');
                content.Append(line).Append('\n');
            }

            files.Add(new TouchedFile(Side.Head, path, Encoding.UTF8.GetBytes(content.ToString())));
        }

        var input = new SnapshotInput
        {
            PrRef = ExamplePrRef,
            FetchedAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero),
            ToolVersion = "0.1.0",
            DiffSource = DiffSource.GhPrDiff,
            PullRequestJson = Encoding.UTF8.GetBytes("""{"number":42,"title":"Harden widget creation (synthetic)","body":"A **synthetic** PR for the viewer tests.\n\n- reject blank names\n- add options","commits":1}"""),
            CommitsJson = Encoding.UTF8.GetBytes("""[{"sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","commit":{"message":"Harden widget creation\n\nSynthetic.","author":{"date":"2026-12-01T10:00:00Z"},"committer":{"date":"2026-12-01T10:00:00Z"}}}]"""),
            ReviewsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewCommentsJson = Encoding.UTF8.GetBytes("""[{"id":1,"user":{"login":"synthetic-reviewer"},"body":"CANARY-EVAL-ONLY-TEXT","path":"a.cs","line":1,"created_at":"2026-12-02T13:00:00Z"}]"""),
            IssueCommentsJson = Encoding.UTF8.GetBytes("[]"),
            Diff = new ExcludedDiff(diff.ToString(), []),
            Files = files,
        };
        SnapshotWriter.Write(Path.Combine(root, "fixtures", "raw"), input);

        // Story: the example, plus three themes holding the generated units (docs trivial, tests supporting, src significant).
        string diffText = diff.ToString();
        ParsedDiff parsed = DiffParser.Parse(Encoding.UTF8.GetBytes(diffText)).Diff!;
        IReadOnlyList<HunkInfo> units = HunkCatalog.Build(parsed, diffText.Split('\n'));
        JsonObject story = JsonNode.Parse(File.ReadAllText(RepoFile("docs/schema/examples/prstory.example.json")))!.AsObject();
        story["diffFingerprint"] = parsed.Fingerprint;
        JsonArray changes = story["changes"]!.AsArray();
        JsonArray groups = story["groups"]!.AsArray();
        var byTheme = new Dictionary<string, JsonArray> { ["src"] = [], ["tests"] = [], ["docs"] = [] };
        for (int i = 0; i < generatedPaths.Count; i++)
        {
            (string path, int lines) = generatedPaths[i];
            HunkInfo unit = units.Single(u => u.Path == path);
            string theme = path.StartsWith("docs/", StringComparison.Ordinal) ? "docs" : path.StartsWith("tests/", StringComparison.Ordinal) ? "tests" : "src";
            string id = $"c{100 + i}";
            var change = new JsonObject
            {
                ["id"] = id,
                ["hunkRef"] = unit.Id,
                ["kind"] = "add",
                ["class"] = theme == "docs" ? "trivial" : theme == "tests" ? "supporting" : "significant",
                ["tags"] = new JsonArray(theme == "docs" ? "docs" : theme == "tests" ? "test-only" : "imports-only"),
                ["anchor"] = new JsonObject { ["path"] = path, ["side"] = "head", ["startLine"] = 1, ["endLine"] = lines },
            };
            if (theme == "src")
            {
                change["reason"] = $"New handler `{System.IO.Path.GetFileNameWithoutExtension(path)}`: **validates** its input first.\n\n- guard clause\n- default options";
            }

            changes.Add(change);
            byTheme[theme].Add(id);
        }

        int order = 1;
        foreach ((string theme, string title) in new[] { ("src", "Handlers"), ("tests", "Tests for the handlers"), ("docs", "Guides") })
        {
            groups.Add(new JsonObject { ["id"] = $"g-{theme}", ["title"] = title, ["rationale"] = $"The generated {theme} files, kept together so a reviewer can take them in one go.", ["order"] = order++, ["changeIds"] = byTheme[theme] });
        }

        ValidationResult result = StoryValidator.Instance.Validate(
            Encoding.UTF8.GetBytes(story.ToJsonString()),
            Encoding.UTF8.GetBytes(diffText),
            ExamplePrRef,
            (side, path) => files.FirstOrDefault(f => f.Side == side && f.Path == path)?.Content.ToArray());
        Assert.True(result.IsValid, string.Join('\n', result.Violations.Select(v => v.ToString())));

        string storyFile = Path.Combine(root, "stories", "example-org", "example-repo", "42", "story.json");
        Directory.CreateDirectory(Path.GetDirectoryName(storyFile)!);
        File.WriteAllText(storyFile, story.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    [Fact]
    public void The_committed_viewer_fixture_is_a_valid_story_over_its_snapshot()
    {
        string root = RepoFile("fixtures/synthetic/viewer");
        Assert.SkipUnless(Directory.Exists(root), "fixtures/synthetic/viewer has not been generated yet");

        ConfigTestTree tree = new();
        try
        {
            CliHost host = tree.Host(new FakeProcessRunner());
            StoryRenderCommand.Loaded loaded = StoryRenderCommand.Load(
                host,
                Path.Combine(root, "stories", "example-org", "example-repo", "42", "story.json"),
                Path.Combine(root, "fixtures", "raw", "example-org", "example-repo", "42"),
                "fixtures/raw/example-org/example-repo/42");

            Assert.True(loaded.Value is not null, loaded.Error + string.Join('\n', loaded.Violations));
            Assert.True(loaded.Value!.Units.Count > 20);
        }
        finally
        {
            tree.Dispose();
        }
    }
}
