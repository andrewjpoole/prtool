using System.Text.RegularExpressions;
using PrTooling.Core.Model;
using PrTooling.Redaction;

namespace PrTooling.Store.Json;

/// <summary>
/// The .NET port of the value patterns in snapshot-manifest.v1 and security-findings.v1 (RA-4:
/// anchored with <c>\A</c>/<c>\z</c>, never <c>$</c>; the same vectors run in ajv). Writers check
/// every value before writing, so an output that fails its schema is never written. Enum values are
/// mapped with explicit switches; a value outside the enum throws (RA-3).
/// </summary>
internal static partial class ValueRules
{
    public static void RequirePrRef(PrRef prRef)
    {
        ArgumentNullException.ThrowIfNull(prRef);
        Require(Owner().IsMatch(prRef.Owner), "prRef.owner");
        Require(Repo().IsMatch(prRef.Repo) && prRef.Repo is not "." and not "..", "prRef.repo");
        Require(prRef.Number >= 1, "prRef.number");
        Require(Sha().IsMatch(prRef.BaseSha), "prRef.baseSha");
        Require(Sha().IsMatch(prRef.HeadSha), "prRef.headSha");
    }

    /// <summary>
    /// The schema path rule (PrStory <c>$defs/path</c>, README §2): <see cref="RepoPath.IsValid"/>
    /// plus no trailing '/' (an empty last segment), which Core adds in WI-04a. Checked here too so
    /// Store does not depend on that order of merges.
    /// </summary>
    public static bool IsPath(string? path) => RepoPath.IsValid(path) && !path!.EndsWith('/');

    /// <summary>The manifest's <c>files[].path</c> limit (snapshot-manifest.v1 <c>$defs/storedFile</c>).</summary>
    public const int MaxStoredPathCodePoints = 4200;

    /// <summary>
    /// The manifest <c>files[].path</c> rule: the same pattern as <see cref="IsPath"/>, but 1 to
    /// <see cref="MaxStoredPathCodePoints"/> code points (a snapshot-relative path is a partition
    /// prefix plus a repository path of up to 4096 code points).
    /// </summary>
    public static bool IsStoredPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] == '/' || path.EndsWith('/') || path.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in path)
        {
            if (c <= '\u001f' || c == '\u007f' || c == '\\')
            {
                return false;
            }
        }

        if (CodePoints(path) > MaxStoredPathCodePoints)
        {
            return false;
        }

        foreach (string segment in path.Split('/'))
        {
            if (segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    public static string SideName(DiffSide side) => side switch
    {
        DiffSide.Base => "base",
        DiffSide.Head => "head",
        _ => throw new SnapshotException("refused: a side that is neither base nor head."),
    };

    public static string SideName(Side side) => side switch
    {
        Side.Base => "base",
        Side.Head => "head",
        _ => throw new SnapshotException("refused: a side that is neither base nor head."),
    };

    public static string SeverityName(Severity severity) => severity switch
    {
        Severity.Critical => "CRITICAL",
        Severity.High => "HIGH",
        Severity.Medium => "MEDIUM",
        Severity.Low => "LOW",
        Severity.Info => "INFO",
        _ => throw new SnapshotException("refused: a severity outside the redaction-spec set."),
    };

    public static string DiffChangeName(DiffChange change) => change switch
    {
        DiffChange.Added => "added",
        DiffChange.Removed => "removed",
        DiffChange.Context => "context",
        DiffChange.FileOnly => "file-only",
        _ => throw new SnapshotException("refused: a diffChange outside the redaction-spec set."),
    };

    public static void Require(bool condition, string field)
    {
        if (!condition)
        {
            throw new SnapshotException($"refused: {field} does not match its schema rule.");
        }
    }

    [GeneratedRegex(@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\z", RegexOptions.CultureInvariant)]
    public static partial Regex Owner();

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant)]
    public static partial Regex Repo();

    [GeneratedRegex(@"\A(?:[0-9a-f]{40}|[0-9a-f]{64})\z", RegexOptions.CultureInvariant)]
    public static partial Regex Sha();

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    public static partial Regex Sha256();

    [GeneratedRegex(@"\A[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant)]
    public static partial Regex PolicyVersion();

    [GeneratedRegex(@"\A[0-9A-Za-z][0-9A-Za-z.+-]{0,99}\z", RegexOptions.CultureInvariant)]
    public static partial Regex ToolVersion();

    [GeneratedRegex(@"\A[a-z][a-z0-9-]{0,63}\z", RegexOptions.CultureInvariant)]
    public static partial Regex Reason();

    /// <summary>The schemas' UTC timestamp pattern (<c>$defs/timestamp</c>, <c>scannedAt</c>).</summary>
    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?Z\z", RegexOptions.CultureInvariant)]
    public static partial Regex Timestamp();

    [GeneratedRegex(@"\A[0-9]+(?:\.[0-9]+)+(?:[.+-][0-9A-Za-z.-]+)?\z", RegexOptions.CultureInvariant)]
    public static partial Regex GitVersion();

    /// <summary>
    /// A git recipe argument: 1 to 200 code points (the schema's maxLength counts code points), no
    /// '@' (so no credentials or emails) and no control characters.
    /// </summary>
    public static bool IsGitArgument(string? value) =>
        value is not null && GitArgument().IsMatch(value) && CodePoints(value) <= 200;

    public static int CodePoints(string value)
    {
        int count = 0;
        foreach (char c in value)
        {
            if (!char.IsLowSurrogate(c))
            {
                count++;
            }
        }

        return count;
    }

    [GeneratedRegex(@"\A[^@\u0000-\u001f\u007f]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex GitArgument();

    [GeneratedRegex(@"\AF-[0-9]{4,}\z", RegexOptions.CultureInvariant)]
    public static partial Regex FindingId();

    [GeneratedRegex(@"\A[A-Z][A-Z0-9_]{0,63}\z", RegexOptions.CultureInvariant)]
    public static partial Regex Category();

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9._-]{0,99}\z", RegexOptions.CultureInvariant)]
    public static partial Regex DetectorId();

    [GeneratedRegex(@"\A[0-9a-f]{8}\z", RegexOptions.CultureInvariant)]
    public static partial Regex PlaceholderId();
}
