using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Core.Model;
using PrTooling.Redaction;

namespace PrTooling.Store.Tests;

/// <summary>Repository root (the directory holding PrTooling.slnx above the test output).</summary>
internal static class RepoRoot
{
    public static string Path { get; } = Find();

    private static string Find()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found above the test output.");
    }
}

/// <summary>A temporary directory, deleted on dispose. Never under fixtures/ or .prtool/.</summary>
internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "prtool-store-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    /// <summary>The fixtures/raw directory for a test (created by the writer).</summary>
    public string Raw => System.IO.Path.Combine(Path, "raw");

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}

/// <summary>
/// Synthetic GitHub-shaped responses and snapshot inputs. Generic names only (public repository).
/// Email addresses are assembled at runtime so no address literal is committed.
/// </summary>
internal static class Synthetic
{
    public const string BaseSha = "1111111111111111111111111111111111111111";
    public const string HeadSha = "2222222222222222222222222222222222222222";

    public static PrRef PrRef { get; } = new()
    {
        Owner = "example-org",
        Repo = "example-repo",
        Number = 42,
        BaseSha = BaseSha,
        HeadSha = HeadSha,
    };

    public static DateTimeOffset FetchedAt { get; } = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

    /// <summary>An address built at runtime, e.g. for planting in non-allowlisted fields.</summary>
    public static string Email(string local) => local + "@" + "example" + ".invalid";

    public static JsonObject User(string login) => new()
    {
        ["login"] = login,
        ["id"] = 1001,
        ["node_id"] = "U_node",
        ["type"] = "User",
        ["site_admin"] = false,
        ["avatar_url"] = "https://example.invalid/a.png",
        ["gravatar_id"] = string.Empty,
        ["html_url"] = "https://example.invalid/" + login,
        ["email"] = Email(login),
        ["name"] = "Person " + login,
    };

    public static JsonObject PullRequest(string? body = "A change.", string title = "Add feature") => new()
    {
        ["url"] = "https://example.invalid/pulls/42",
        ["id"] = 5001,
        ["node_id"] = "PR_node",
        ["number"] = 42,
        ["state"] = "closed",
        ["locked"] = false,
        ["title"] = title,
        ["user"] = User("author-login"),
        ["body"] = body,
        ["body_html"] = "<p>A change.</p>",
        ["labels"] = new JsonArray(new JsonObject { ["id"] = 7, ["name"] = "feature", ["color"] = "ffffff", ["url"] = "https://example.invalid/l" }),
        ["created_at"] = "2026-12-01T09:00:00Z",
        ["updated_at"] = "2026-12-03T09:00:00Z",
        ["closed_at"] = "2026-12-03T09:00:00Z",
        ["merged_at"] = "2026-12-03T09:00:00Z",
        ["merge_commit_sha"] = "3333333333333333333333333333333333333333",
        ["draft"] = false,
        ["merged"] = true,
        ["merged_by"] = User("merger-login"),
        ["assignees"] = new JsonArray(User("assignee-login")),
        ["requested_reviewers"] = new JsonArray(),
        ["head"] = new JsonObject { ["ref"] = "feature", ["sha"] = HeadSha, ["user"] = User("author-login"), ["repo"] = new JsonObject { ["full_name"] = "example-org/example-repo" } },
        ["base"] = new JsonObject { ["ref"] = "main", ["sha"] = "4444444444444444444444444444444444444444", ["user"] = User("owner-login") },
        ["_links"] = new JsonObject { ["self"] = new JsonObject { ["href"] = "https://example.invalid" } },
        ["author_association"] = "MEMBER",
        ["comments"] = 1,
        ["review_comments"] = 1,
        ["commits"] = 2,
        ["additions"] = 10,
        ["deletions"] = 2,
        ["changed_files"] = 2,
        ["reactions"] = new JsonObject { ["total_count"] = 0 },
    };

    public static JsonObject Commit(string sha, string authorDate, string committerDate, string message = "Change things") => new()
    {
        ["sha"] = sha,
        ["node_id"] = "C_node",
        ["url"] = "https://example.invalid/c",
        ["html_url"] = "https://example.invalid/c",
        ["commit"] = new JsonObject
        {
            ["author"] = new JsonObject { ["name"] = "Person A", ["email"] = Email("person.a"), ["date"] = authorDate },
            ["committer"] = new JsonObject { ["name"] = "Person B", ["email"] = Email("person.b"), ["date"] = committerDate },
            ["message"] = message,
            ["tree"] = new JsonObject { ["sha"] = "5555555555555555555555555555555555555555" },
            ["verification"] = new JsonObject { ["verified"] = false, ["payload"] = "author Person A <" + Email("person.a") + ">" },
            ["comment_count"] = 0,
        },
        ["author"] = User("author-login"),
        ["committer"] = User("committer-login"),
        ["parents"] = new JsonArray(new JsonObject { ["sha"] = BaseSha, ["url"] = "https://example.invalid/p", ["html_url"] = "https://example.invalid/p" }),
    };

    public static JsonObject Review(string? submittedAt, string state = "COMMENTED") => new()
    {
        ["id"] = 801,
        ["node_id"] = "R_node",
        ["user"] = User("reviewer-login"),
        ["body"] = "Looks fine.",
        ["state"] = state,
        ["html_url"] = "https://example.invalid/r",
        ["_links"] = new JsonObject(),
        ["submitted_at"] = submittedAt,
        ["commit_id"] = HeadSha,
        ["author_association"] = "MEMBER",
    };

    public static JsonObject ReviewComment(string createdAt) => new()
    {
        ["id"] = 901,
        ["node_id"] = "RC_node",
        ["pull_request_review_id"] = 801,
        ["diff_hunk"] = "@@ -1,2 +1,2 @@",
        ["path"] = "src/a.cs",
        ["commit_id"] = HeadSha,
        ["original_commit_id"] = HeadSha,
        ["user"] = User("reviewer-login"),
        ["body"] = "Why?",
        ["created_at"] = createdAt,
        ["updated_at"] = createdAt,
        ["html_url"] = "https://example.invalid/rc",
        ["author_association"] = "MEMBER",
        ["_links"] = new JsonObject(),
        ["reactions"] = new JsonObject { ["total_count"] = 0 },
        ["start_line"] = null,
        ["original_start_line"] = null,
        ["start_side"] = null,
        ["line"] = 2,
        ["original_line"] = 2,
        ["side"] = "RIGHT",
        ["subject_type"] = "line",
        ["in_reply_to_id"] = null,
        ["position"] = 2,
        ["original_position"] = 2,
    };

    public static JsonObject IssueComment(string createdAt) => new()
    {
        ["id"] = 701,
        ["node_id"] = "IC_node",
        ["url"] = "https://example.invalid/ic",
        ["html_url"] = "https://example.invalid/ic",
        ["body"] = "Thanks.",
        ["user"] = User("commenter-login"),
        ["created_at"] = createdAt,
        ["updated_at"] = createdAt,
        ["author_association"] = "MEMBER",
        ["reactions"] = new JsonObject { ["total_count"] = 0 },
    };

    public const string DiffText =
        "diff --git a/src/a.cs b/src/a.cs\n" +
        "index 1111111..2222222 100644\n" +
        "--- a/src/a.cs\n" +
        "+++ b/src/a.cs\n" +
        "@@ -1,2 +1,2 @@\n" +
        " line one\n" +
        "-line two\n" +
        "+line 2\n";

    public static byte[] Bytes(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString());

    /// <summary>A complete input: one pre-review commit, one review, one post-review commit.</summary>
    public static SnapshotInput Input(
        JsonObject? pullRequest = null,
        JsonArray? commits = null,
        JsonArray? reviews = null,
        JsonArray? reviewComments = null,
        JsonArray? issueComments = null,
        DiffSource? diffSource = null,
        IReadOnlyList<TouchedFile>? files = null,
        IReadOnlyList<ExcludedFile>? excluded = null,
        IReadOnlyList<SecretFinding>? findings = null) => new()
        {
            PrRef = PrRef,
            FetchedAt = FetchedAt,
            ToolVersion = "0.1.0",
            DiffSource = diffSource ?? DiffSource.GhPrDiff,
            RedactionPolicyVersion = RedactionPolicy.RedactionPolicyVersion,
            PullRequestJson = Bytes(pullRequest ?? PullRequest()),
            CommitsJson = Bytes(commits ?? new JsonArray(
                Commit("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "2026-12-01T10:00:00Z", "2026-12-01T10:00:00Z", "Initial change"),
                Commit("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "2026-12-02T10:00:00Z", "2026-12-02T10:00:00Z", "Address review"))),
            ReviewsJson = Bytes(reviews ?? new JsonArray(Review("2026-12-01T12:00:00Z"))),
            ReviewCommentsJson = Bytes(reviewComments ?? new JsonArray(ReviewComment("2026-12-01T12:00:00Z"))),
            IssueCommentsJson = Bytes(issueComments ?? new JsonArray(IssueComment("2026-12-01T11:00:00Z"))),
            Diff = new ExcludedDiff(DiffText, excluded ?? [new ExcludedFile("certs/client.pfx", DiffSide.Head, FileExclusion.KeyMaterialExtension)]),
            Files = files ??
            [
                new TouchedFile(Side.Base, "src/a.cs", Encoding.UTF8.GetBytes("line one\nline two\n")),
                new TouchedFile(Side.Head, "src/a.cs", Encoding.UTF8.GetBytes("line one\nline 2\n")),
            ],
            ScannedAt = FetchedAt,
            Findings = findings ?? [],
        };

    public static JsonElement ReadJson(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        return document.RootElement.Clone();
    }

    /// <summary>Every leaf path of a JSON value in allowlist syntax (properties joined by '.', arrays as "[]").</summary>
    public static SortedSet<string> LeafPaths(JsonElement element, bool rootIsArray)
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        if (rootIsArray)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                Collect(item, string.Empty, paths);
            }
        }
        else
        {
            Collect(element, string.Empty, paths);
        }

        return paths;
    }

    private static void Collect(JsonElement element, string prefix, SortedSet<string> paths)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    Collect(property.Value, prefix.Length == 0 ? property.Name : prefix + "." + property.Name, paths);
                }

                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    Collect(item, prefix + "[]", paths);
                }

                break;
            default:
                paths.Add(prefix);
                break;
        }
    }
}
