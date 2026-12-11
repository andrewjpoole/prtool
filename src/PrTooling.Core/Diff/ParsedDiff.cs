using PrTooling.Core.Model;

namespace PrTooling.Core.Diff;

/// <summary>
/// A parsed unified diff: file entries, the diff units to cover, and the <c>dfp1-</c> fingerprint
/// (docs/schema/README.md §3–§4). Refs are unique (INV-DIFF-2 holds), so lookups are by ref.
/// </summary>
public sealed class ParsedDiff
{
    private readonly Dictionary<string, (DiffFileEntry File, DiffHunk Hunk)> _hunks;
    private readonly Dictionary<string, DiffFileEntry> _fileUnits;

    internal ParsedDiff(IReadOnlyList<DiffFileEntry> files)
    {
        Files = files;
        Fingerprint = DiffRefs.Fingerprint(files);

        _hunks = new Dictionary<string, (DiffFileEntry, DiffHunk)>(StringComparer.Ordinal);
        _fileUnits = new Dictionary<string, DiffFileEntry>(StringComparer.Ordinal);
        var lineUnits = new List<LineUnit>();
        var fileUnits = new List<FileUnit>();
        foreach (DiffFileEntry file in files)
        {
            if (file.HasFileUnit)
            {
                _fileUnits.Add(file.FileRef, file);
                fileUnits.Add(new FileUnit(file.FileRef));
            }

            foreach (DiffHunk hunk in file.Hunks)
            {
                _hunks.Add(hunk.Ref, (file, hunk));
                foreach (DiffLine line in hunk.Lines)
                {
                    if (line.Kind == DiffLineKind.Deleted)
                    {
                        lineUnits.Add(new LineUnit(hunk.Ref, Side.Base, line.BaseLine!.Value));
                    }
                    else if (line.Kind == DiffLineKind.Added)
                    {
                        lineUnits.Add(new LineUnit(hunk.Ref, Side.Head, line.HeadLine!.Value));
                    }
                }
            }
        }

        LineUnits = lineUnits;
        FileUnits = fileUnits;
    }

    /// <summary>File entries in diff order.</summary>
    public IReadOnlyList<DiffFileEntry> Files { get; }

    /// <summary>The <c>dfp1-</c> diff fingerprint (INV-DIFF-1).</summary>
    public string Fingerprint { get; }

    /// <summary>Every line unit, in diff order.</summary>
    public IReadOnlyList<LineUnit> LineUnits { get; }

    /// <summary>Every file unit, in diff order.</summary>
    public IReadOnlyList<FileUnit> FileUnits { get; }

    /// <summary>Finds the hunk named by an <c>h1-</c> ref.</summary>
    public bool TryGetHunk(string hunkRef, out DiffFileEntry file, out DiffHunk hunk)
    {
        ArgumentNullException.ThrowIfNull(hunkRef);
        if (_hunks.TryGetValue(hunkRef, out (DiffFileEntry File, DiffHunk Hunk) found))
        {
            (file, hunk) = found;
            return true;
        }

        file = null!;
        hunk = null!;
        return false;
    }

    /// <summary>Finds the file entry whose file unit is named by an <c>f1-</c> ref.</summary>
    public bool TryGetFileUnit(string fileRef, out DiffFileEntry file)
    {
        ArgumentNullException.ThrowIfNull(fileRef);
        return _fileUnits.TryGetValue(fileRef, out file!);
    }
}

/// <summary>Either a <see cref="ParsedDiff"/> or one or more <c>INV-DIFF-2</c> errors, never both.</summary>
public sealed class DiffParseResult
{
    private DiffParseResult(ParsedDiff? diff, IReadOnlyList<DiffError> errors)
    {
        Diff = diff;
        Errors = errors;
    }

    /// <summary>The parsed diff, or null when parsing failed.</summary>
    public ParsedDiff? Diff { get; }

    /// <summary>Errors in diff-line order; empty on success.</summary>
    public IReadOnlyList<DiffError> Errors { get; }

    public bool Succeeded => Diff is not null;

    internal static DiffParseResult Success(ParsedDiff diff) => new(diff, []);

    internal static DiffParseResult Failure(IReadOnlyList<DiffError> errors) => new(null, errors);
}
