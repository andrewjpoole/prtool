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

    private static readonly string[] UserObjects = ["user", "author", "committer"];

    private static readonly string[] UserFields = ["login", "type"];

    private sealed record FileEntry(string File, string? Endpoint, List<string> Paths);

    [GeneratedRegex(@"^### `([^`]+)`\s*$")]
    private static partial Regex FileHeading();

    [GeneratedRegex(@"^- \*\*Endpoint:\*\* `([^`]+)`\s*$")]
    private static partial Regex EndpointLine();

    [GeneratedRegex(@"^\| `([^`]+)` \|")]
    private static partial Regex PathRow();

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
                current = new FileEntry(heading.Groups[1].Value, null, []);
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

            Match row = PathRow().Match(line);
            if (row.Success)
            {
                current.Paths.Add(row.Groups[1].Value);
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
            if (segments.Length == 2 && UserObjects.Contains(segments[0], StringComparer.Ordinal))
            {
                Assert.Contains(segments[1], UserFields);
            }
        }
    }
}
