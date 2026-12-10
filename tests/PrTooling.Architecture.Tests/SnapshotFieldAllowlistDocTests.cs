using System.Text.RegularExpressions;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// M0-plan WI-14 (a): docs/security/snapshot-field-allowlist.md has one entry per WI-06 snapshot
/// JSON file, each names a gh api GET endpoint, and no kept path is a wildcard or a forbidden field.
/// WI-06 acceptance (h) tests the written files against the same list.
/// </summary>
public sealed partial class SnapshotFieldAllowlistDocTests
{
    private static readonly string[] SnapshotFiles =
    [
        "author-visible/pr.json",
        "author-visible/commits.json",
        "eval-only/pr-raw.json",
        "eval-only/reviews.json",
        "eval-only/review-comments.json",
        "eval-only/issue-comments.json",
        "eval-only/post-review-commits.json",
    ];

    private static readonly string[] ForbiddenSegments =
        ["email", "verification", "url", "_links", "node_id", "gravatar_id", "reactions", "body_html", "body_text"];

    // Rule 4: "any user object other than its login and type". These are the GitHub REST property names
    // that hold a user object (or an array of them), at any depth.
    private static readonly string[] UserObjects =
    [
        "user", "author", "committer", "merged_by", "assignee", "assignees",
        "requested_reviewers", "owner", "dismissed_by", "sender",
    ];

    private static readonly string[] UserFields = ["login", "type"];

    // Under the git commit object, author and committer are git identities (name, email, date), not
    // GitHub users. Rule 4 forbids name and email there, so only the date may be kept.
    private static readonly string[] GitIdentityFields = ["date"];

    // A3: each file must name the endpoint its data comes from, not just any GET endpoint.
    private static readonly Dictionary<string, string> ExpectedEndpoints = new(StringComparer.Ordinal)
    {
        ["author-visible/pr.json"] = "gh api repos/{owner}/{repo}/pulls/{number}",
        ["author-visible/commits.json"] = "gh api --paginate repos/{owner}/{repo}/pulls/{number}/commits",
        ["eval-only/pr-raw.json"] = "gh api repos/{owner}/{repo}/pulls/{number}",
        ["eval-only/reviews.json"] = "gh api --paginate repos/{owner}/{repo}/pulls/{number}/reviews",
        ["eval-only/review-comments.json"] = "gh api --paginate repos/{owner}/{repo}/pulls/{number}/comments",
        ["eval-only/issue-comments.json"] = "gh api --paginate repos/{owner}/{repo}/issues/{number}/comments",
        ["eval-only/post-review-commits.json"] = "gh api --paginate repos/{owner}/{repo}/pulls/{number}/commits",
    };

    private const string TableHeader = "| JSON path | Why |";

    private sealed record FileEntry(string File, string? Endpoint, List<string> Paths, List<string> UnrecognisedRows);

    [GeneratedRegex(@"^### `([^`]+)`\s*$")]
    private static partial Regex FileHeading();

    [GeneratedRegex(@"^- \*\*Endpoint:\*\* `([^`]+)`\s*$")]
    private static partial Regex EndpointLine();

    [GeneratedRegex(@"^\| `([^`]+)` \| [^|]+ \|$")]
    private static partial Regex PathRow();

    [GeneratedRegex(@"^\|\s*:?-{3,}:?\s*\|\s*:?-{3,}:?\s*\|$")]
    private static partial Regex SeparatorRow();

    // Property names, with "[]" as the only non-name step (array element).
    [GeneratedRegex(@"^[a-z_]+(\[\])?(\.[a-z_]+(\[\])?)*$")]
    private static partial Regex StrictPath();

    [GeneratedRegex(@"^gh api (--paginate )?repos/\{owner\}/\{repo\}/(pulls|issues)/\{number\}(/(commits|reviews|comments))?$")]
    private static partial Regex GetEndpoint();

    private static List<FileEntry> Parse()
    {
        string path = Path.Combine(RepoLayout.Root, "docs", "security", "snapshot-field-allowlist.md");
        var entries = new List<FileEntry>();
        FileEntry? current = null;
        foreach (string line in File.ReadLines(path))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                current = null;
            }

            Match heading = FileHeading().Match(line);
            if (heading.Success)
            {
                current = new FileEntry(heading.Groups[1].Value, null, [], []);
                entries.Add(current);
                continue;
            }

            if (current is null)
            {
                continue;
            }

            Match endpoint = EndpointLine().Match(line);
            if (endpoint.Success)
            {
                entries[^1] = current = current with { Endpoint = endpoint.Groups[1].Value };
                continue;
            }

            // Default deny must not fail open: any table row the parser cannot read as a path is an error,
            // not a row to skip.
            string trimmed = line.Trim();
            if (!trimmed.StartsWith('|'))
            {
                continue;
            }

            Match row = PathRow().Match(trimmed);
            if (row.Success)
            {
                current.Paths.Add(row.Groups[1].Value);
            }
            else if (trimmed != TableHeader && !SeparatorRow().IsMatch(trimmed))
            {
                current.UnrecognisedRows.Add(line);
            }
        }

        return entries;
    }

    [Fact]
    public void One_entry_per_WI06_snapshot_json_file()
    {
        List<FileEntry> entries = Parse();

        Assert.Equal(SnapshotFiles.Order(StringComparer.Ordinal), entries.Select(e => e.File).Order(StringComparer.Ordinal));
        Assert.All(entries, e => Assert.NotEmpty(e.Paths));
    }

    [Fact]
    public void Every_entry_names_a_read_only_gh_api_endpoint()
    {
        Assert.All(Parse(), e =>
        {
            Assert.NotNull(e.Endpoint);
            Assert.Matches(GetEndpoint(), e.Endpoint);
        });
    }

    [Fact]
    public void Every_entry_names_the_endpoint_its_data_comes_from()
    {
        Assert.All(Parse(), e => Assert.Equal(ExpectedEndpoints[e.File], e.Endpoint));
    }

    [Fact]
    public void Every_table_row_in_a_file_section_is_the_header_the_separator_or_a_backticked_path()
    {
        Assert.All(Parse(), e => Assert.True(
            e.UnrecognisedRows.Count == 0,
            $"{e.File}: rows that are not a backticked path row: {string.Join(" / ", e.UnrecognisedRows)}"));
    }

    [Fact]
    public void No_path_is_a_wildcard_or_malformed()
    {
        Assert.All(Parse().SelectMany(e => e.Paths), p => Assert.Matches(StrictPath(), p));
        Assert.All(Parse(), e => Assert.Equal(e.Paths.Count, e.Paths.Distinct(StringComparer.Ordinal).Count()));
    }

    [Fact]
    public void No_path_keeps_an_email_signature_or_link_field()
    {
        foreach (string p in Parse().SelectMany(e => e.Paths))
        {
            string[] segments = p.Replace("[]", string.Empty, StringComparison.Ordinal).Split('.');
            Assert.DoesNotContain(segments, s => s.Contains("email", StringComparison.Ordinal));
            Assert.DoesNotContain(segments, s => s.EndsWith("_url", StringComparison.Ordinal));
            Assert.DoesNotContain(segments, s => ForbiddenSegments.Contains(s, StringComparer.Ordinal));
            for (int i = 1; i < segments.Length; i++)
            {
                bool personName = segments[i] == "name" && UserObjects.Contains(segments[i - 1], StringComparer.Ordinal);
                Assert.False(personName, $"{p}: a person's name is not allowed (rule 4)");
            }
        }
    }

    [Fact]
    public void User_objects_keep_only_login_and_type()
    {
        foreach (string p in Parse().SelectMany(e => e.Paths))
        {
            string[] segments = p.Split('.');
            for (int i = 0; i < segments.Length; i++)
            {
                string name = segments[i].EndsWith("[]", StringComparison.Ordinal) ? segments[i][..^2] : segments[i];
                if (!UserObjects.Contains(name, StringComparer.Ordinal))
                {
                    continue;
                }

                bool gitIdentity = i > 0 && segments[i - 1] == "commit" && segments[i] is "author" or "committer";
                string[] allowed = gitIdentity ? GitIdentityFields : UserFields;
                Assert.True(
                    i == segments.Length - 2 && allowed.Contains(segments[i + 1], StringComparer.Ordinal),
                    $"{p}: a {(gitIdentity ? "git identity" : "user object")} keeps exactly one of {string.Join(", ", allowed)} (rule 4)");
            }
        }
    }
}
