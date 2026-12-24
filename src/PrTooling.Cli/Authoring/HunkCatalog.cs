using System.Globalization;
using PrTooling.Core.Diff;

namespace PrTooling.Cli.Authoring;

/// <summary>One line range of a hunk header, <c>-start,count</c> or <c>+start,count</c>.</summary>
internal sealed record HunkRange(int Start, int Count);

/// <summary>
/// One diff unit an author can cover: a hunk (<c>h1-</c> id) or a file entry with no changed lines
/// (<c>f1-</c> id: binary, pure rename, mode change, empty file).
/// </summary>
internal sealed record HunkInfo(
    string Id,
    string Unit,
    string FileId,
    string Path,
    string? OldPath,
    string? NewPath,
    string Kind,
    HunkRange? Old,
    HunkRange? New,
    int Added,
    int Removed,
    string Context,
    int FirstLine,
    int LastLine);

/// <summary>
/// Lists the units of a parsed diff for the retro-author (<c>prtool hunks</c>). Pure: built from the
/// parsed model and the raw diff lines. A kind of <c>excluded</c> means the stored diff holds the
/// excluded-file placeholder instead of content.
/// </summary>
internal static class HunkCatalog
{
    private const string ExcludedMarker = "[[EXCLUDED_FILE:";

    public static IReadOnlyList<HunkInfo> Build(ParsedDiff diff, string[] lines)
    {
        var result = new List<HunkInfo>();
        int totalLines = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length; // not the empty piece after the final LF
        for (int f = 0; f < diff.Files.Count; f++)
        {
            DiffFileEntry file = diff.Files[f];
            string? oldPath = file.OldPath == DiffRefs.DevNull ? null : file.OldPath;
            string? newPath = file.NewPath == DiffRefs.DevNull ? null : file.NewPath;
            string path = newPath ?? oldPath ?? string.Empty;
            int sectionEnd = f + 1 < diff.Files.Count ? diff.Files[f + 1].DiffLineNumber - 1 : totalLines;

            if (file.HasFileUnit)
            {
                result.Add(new HunkInfo(
                    file.FileRef, "file", file.FileRef, path, oldPath, newPath, FileKind(file, excluded: false),
                    null, null, 0, 0, string.Empty, file.DiffLineNumber, sectionEnd));
            }

            foreach (DiffHunk hunk in file.Hunks)
            {
                int last = hunk.Lines.Count > 0 ? hunk.Lines[^1].DiffLineNumber : hunk.DiffLineNumber;
                bool excluded = hunk.Lines.Any(l => l.Kind is DiffLineKind.Added or DiffLineKind.Deleted
                    && lines[l.DiffLineNumber - 1].AsSpan(1).StartsWith(ExcludedMarker, StringComparison.Ordinal));
                result.Add(new HunkInfo(
                    hunk.Ref,
                    "hunk",
                    file.FileRef,
                    path,
                    oldPath,
                    newPath,
                    FileKind(file, excluded),
                    new HunkRange(hunk.OldStart, hunk.OldCount),
                    new HunkRange(hunk.NewStart, hunk.NewCount),
                    hunk.Lines.Count(l => l.Kind == DiffLineKind.Added),
                    hunk.Lines.Count(l => l.Kind == DiffLineKind.Deleted),
                    HeaderContext(lines[hunk.DiffLineNumber - 1]),
                    hunk.DiffLineNumber,
                    last));
            }
        }

        return result;
    }

    /// <summary>The text of one unit: the hunk header and body, or a file entry's header lines.</summary>
    public static string Text(HunkInfo info, string[] lines)
    {
        int first = info.FirstLine;
        int last = Math.Min(info.LastLine, lines.Length);
        return string.Join('\n', lines[(first - 1)..last]);
    }

    private static string FileKind(DiffFileEntry file, bool excluded)
    {
        if (excluded)
        {
            return "excluded";
        }

        return file.Status switch
        {
            DiffFileStatus.Binary => "binary",
            DiffFileStatus.Added => "add",
            DiffFileStatus.Deleted => "delete",
            DiffFileStatus.Renamed => "rename",
            _ => "modify",
        };
    }

    private static string HeaderContext(string headerLine)
    {
        int close = headerLine.IndexOf("@@", 2, StringComparison.Ordinal);
        return close < 0 ? string.Empty : headerLine[(close + 2)..].Trim();
    }

    public static string Range(HunkRange? range, char sign) =>
        range is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $"{sign}{range.Start},{range.Count}");
}
