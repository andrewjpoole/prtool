namespace PrTooling.Core.Intervals;

/// <summary>An inclusive, 1-based line range.</summary>
public readonly record struct LineSpan(int From, int To)
{
    public override string ToString() => $"{From}-{To}";
}

/// <summary>
/// Pure interval logic for reviewed line ranges (docs/design/range-review.md). The canonical form is a list
/// sorted by <c>From</c> whose members satisfy <c>1 &lt;= From &lt;= To &lt;= MaxLine</c> and leave a gap of at
/// least one line between neighbours (overlapping and adjacent ranges are coalesced). Every operation takes and
/// returns canonical lists and never changes its input. No I/O, no state.
/// </summary>
public static class LineRanges
{
    /// <summary>The highest line number a range may name.</summary>
    public const int MaxLine = 10_000_000;

    public const int MaxFiles = 500;

    public const int MaxRangesPerFile = 2000;

    public const int MaxRangesTotal = 20_000;

    /// <summary>Sorts and coalesces any ranges into canonical form.</summary>
    /// <exception cref="ArgumentException">A range is outside 1 &lt;= From &lt;= To &lt;= <see cref="MaxLine"/>.</exception>
    public static IReadOnlyList<LineSpan> Normalize(IEnumerable<LineSpan> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        LineSpan[] sorted = [.. ranges];
        foreach (LineSpan r in sorted)
        {
            if (!IsValid(r))
            {
                throw new ArgumentException($"Range {r} must satisfy 1 <= from <= to <= {MaxLine}.", nameof(ranges));
            }
        }

        Array.Sort(sorted, static (a, b) => a.From != b.From ? a.From.CompareTo(b.From) : a.To.CompareTo(b.To));
        var result = new List<LineSpan>(sorted.Length);
        foreach (LineSpan r in sorted)
        {
            if (result.Count > 0 && (long)result[^1].To + 1 >= r.From)
            {
                LineSpan last = result[^1];
                result[^1] = new LineSpan(last.From, Math.Max(last.To, r.To));
            }
            else
            {
                result.Add(r);
            }
        }

        return result;
    }

    /// <summary>True when the list is canonical; otherwise the index of the first offending range.</summary>
    public static bool IsCanonical(IReadOnlyList<LineSpan> ranges, out int offendingIndex)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        for (int i = 0; i < ranges.Count; i++)
        {
            if (!IsValid(ranges[i]) || (i > 0 && (long)ranges[i - 1].To + 1 >= ranges[i].From))
            {
                offendingIndex = i;
                return false;
            }
        }

        offendingIndex = -1;
        return true;
    }

    /// <summary>Union: <paramref name="range"/> added to the canonical list <paramref name="ranges"/>.</summary>
    public static IReadOnlyList<LineSpan> Mark(IReadOnlyList<LineSpan> ranges, LineSpan range)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        return Normalize([.. ranges, range]);
    }

    /// <summary>Subtraction: the lines of <paramref name="range"/> removed (a range in the middle splits in two).</summary>
    public static IReadOnlyList<LineSpan> Unmark(IReadOnlyList<LineSpan> ranges, LineSpan range)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        if (!IsValid(range))
        {
            throw new ArgumentException($"Range {range} must satisfy 1 <= from <= to <= {MaxLine}.", nameof(range));
        }

        var result = new List<LineSpan>(ranges.Count + 1);
        foreach (LineSpan r in ranges)
        {
            if (r.To < range.From || r.From > range.To)
            {
                result.Add(r);
                continue;
            }

            if (r.From < range.From)
            {
                result.Add(new LineSpan(r.From, range.From - 1));
            }

            if (r.To > range.To)
            {
                result.Add(new LineSpan(range.To + 1, r.To));
            }
        }

        return result;
    }

    /// <summary>
    /// The part of <c>[from, to]</c> inside a file of <paramref name="totalLines"/> lines: <c>to</c> is clamped to the
    /// file's last line. Null when nothing is left: <c>from &lt; 1</c>, <c>from &gt; to</c>, or <c>from</c> after the last line.
    /// </summary>
    public static LineSpan? Clamp(long from, long to, int totalLines)
    {
        if (from < 1 || from > to || from > totalLines || totalLines < 1)
        {
            return null;
        }

        return new LineSpan((int)from, (int)Math.Min(to, totalLines));
    }

    /// <summary>The number of lines covered by a canonical list.</summary>
    public static long Coverage(IReadOnlyList<LineSpan> ranges)
    {
        ArgumentNullException.ThrowIfNull(ranges);
        long count = 0;
        foreach (LineSpan r in ranges)
        {
            count += (long)r.To - r.From + 1;
        }

        return count;
    }

    private static bool IsValid(LineSpan r) => r.From >= 1 && r.From <= r.To && r.To <= MaxLine;
}
