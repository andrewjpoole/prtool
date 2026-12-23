using System.Text.RegularExpressions;

namespace PrTooling.Tests.Shared;

/// <summary>
/// The one parser of docs/security/snapshot-field-allowlist.md (WI-14 (a)), shared by
/// Architecture.Tests (the document's own rules) and Store.Tests (WI-06 (h): the writer's field set
/// equals the document's). Fail closed (RA-3): every table row inside a file section is the header,
/// the separator or a backticked path row; anything else is collected in
/// <see cref="FileEntry.UnrecognisedRows"/> and the callers fail on it.
/// Compiled into each test project as a linked source file.
/// </summary>
internal static partial class SnapshotFieldAllowlistDoc
{
    public const string RelativePath = "docs/security/snapshot-field-allowlist.md";

    private const string TableHeader = "| JSON path | Why |";

    internal sealed record FileEntry(string File, string? Endpoint, List<string> Paths, List<string> UnrecognisedRows);

    [GeneratedRegex(@"^### `([^`]+)`\s*$")]
    private static partial Regex FileHeading();

    [GeneratedRegex(@"^- \*\*Endpoint:\*\* `([^`]+)`\s*$")]
    private static partial Regex EndpointLine();

    [GeneratedRegex(@"^\| `([^`]+)` \| [^|]+ \|$")]
    private static partial Regex PathRow();

    [GeneratedRegex(@"^\|\s*:?-{3,}:?\s*\|\s*:?-{3,}:?\s*\|$")]
    private static partial Regex SeparatorRow();

    /// <summary>Parses the document under <paramref name="repoRoot"/>.</summary>
    public static List<FileEntry> Parse(string repoRoot)
    {
        string path = Path.Combine(repoRoot, "docs", "security", "snapshot-field-allowlist.md");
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
}
