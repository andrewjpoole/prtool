using System.Globalization;
using PrTooling.Core.Diff;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Validation;

/// <summary>The ReviewState validator (README §8, §9.2). Stateless and thread-safe.</summary>
public sealed class ReviewStateValidator : IReviewStateValidator
{
    public static ReviewStateValidator Instance { get; } = new();

    public ValidationResult Validate(ReadOnlyMemory<byte> reviewState, ReadOnlyMemory<byte>? diff = null, FileContentLookup? files = null)
    {
        var violations = new List<Violation>();
        ReviewState? document = DocumentStages.Load(reviewState, DocumentStages.ReviewStateSchemaId, PrToolJsonContext.Default.ReviewState, violations);
        if (document is null)
        {
            return new ValidationResult(violations, snapshotBindingChecked: false);
        }

        ParsedDiff? parsed = null;
        if (diff is ReadOnlyMemory<byte> diffBytes)
        {
            DiffParseResult result = DiffParser.Parse(diffBytes.Span);
            if (!result.Succeeded)
            {
                foreach (DiffError error in result.Errors)
                {
                    violations.Add(new Violation(
                        ViolationCodes.Diff2,
                        string.Empty,
                        string.Create(CultureInfo.InvariantCulture, $"The diff does not parse at diff line {error.DiffLineNumber}: {error.Message}")));
                }

                return new ValidationResult(violations, snapshotBindingChecked: false);
            }

            parsed = result.Diff;
        }

        CheckIntervals(document, violations);
        CheckUniquePathSide(document, violations);
        if (parsed is not null)
        {
            CheckAgainstDiff(document, parsed, files, violations);
        }

        return new ValidationResult(violations, snapshotBindingChecked: false);
    }

    // INV-RS-1: every interval has startLine <= endLine, sorted by startLine, a.endLine + 1 < b.startLine.
    private static void CheckIntervals(ReviewState document, List<Violation> violations)
    {
        for (int k = 0; k < document.ReviewedRanges.Count; k++)
        {
            IReadOnlyList<Interval> intervals = document.ReviewedRanges[k].Intervals;
            for (int m = 0; m < intervals.Count; m++)
            {
                string pointer = string.Create(CultureInfo.InvariantCulture, $"/reviewedRanges/{k}/intervals/{m}");
                if (intervals[m].StartLine > intervals[m].EndLine)
                {
                    violations.Add(new Violation(ViolationCodes.Rs1, pointer, "has startLine greater than endLine."));
                }

                if (m > 0 && (long)intervals[m - 1].EndLine + 1 >= intervals[m].StartLine)
                {
                    violations.Add(new Violation(
                        ViolationCodes.Rs1,
                        pointer,
                        "does not start after the previous interval with a gap: intervals must be sorted, and overlapping or touching intervals merged."));
                }
            }
        }
    }

    // INV-RS-2: (path, side) unique across reviewedRanges; reported at each later entry.
    private static void CheckUniquePathSide(ReviewState document, List<Violation> violations)
    {
        var first = new Dictionary<(string, Side), int>();
        for (int k = 0; k < document.ReviewedRanges.Count; k++)
        {
            FileIntervals entry = document.ReviewedRanges[k];
            if (!first.TryAdd((entry.Path, entry.Side), k))
            {
                violations.Add(new Violation(
                    ViolationCodes.Rs2,
                    string.Create(CultureInfo.InvariantCulture, $"/reviewedRanges/{k}"),
                    string.Create(CultureInfo.InvariantCulture, $"repeats the (path, side) of /reviewedRanges/{first[(entry.Path, entry.Side)]}.")));
            }
        }
    }

    // INV-RS-3: the path resolves as in INV-ANC-2, and the last line is within the file when its content is known.
    private static void CheckAgainstDiff(ReviewState document, ParsedDiff diff, FileContentLookup? files, List<Violation> violations)
    {
        var basePaths = diff.Files.Where(f => f.OldPath != DiffRefs.DevNull).Select(f => f.OldPath).ToHashSet(StringComparer.Ordinal);
        var headPaths = diff.Files.Where(f => f.NewPath != DiffRefs.DevNull).Select(f => f.NewPath).ToHashSet(StringComparer.Ordinal);
        for (int k = 0; k < document.ReviewedRanges.Count; k++)
        {
            FileIntervals entry = document.ReviewedRanges[k];
            string pointer = string.Create(CultureInfo.InvariantCulture, $"/reviewedRanges/{k}");
            string side = StoryInvariants.SideName(entry.Side);
            if (!(entry.Side == Side.Base ? basePaths : headPaths).Contains(entry.Path))
            {
                violations.Add(new Violation(ViolationCodes.Rs3, pointer, $"path is not the {side}-side path of any file entry in the diff."));
                continue;
            }

            // The highest line named anywhere in the entry: the last endLine of a normalised list,
            // and never lower than it when INV-RS-1 also fails.
            long last = entry.Intervals.Max(i => (long)Math.Max(i.StartLine, i.EndLine));
            if (files?.Invoke(entry.Side, entry.Path) is byte[] content && last > DocumentStages.LineCount(content))
            {
                violations.Add(new Violation(
                    ViolationCodes.Rs3,
                    pointer,
                    string.Create(CultureInfo.InvariantCulture, $"names line {last}, after the last line ({DocumentStages.LineCount(content)}) of the file on the {side} side.")));
            }
        }
    }
}
