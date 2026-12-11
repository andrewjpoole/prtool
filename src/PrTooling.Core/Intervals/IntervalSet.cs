using System.Diagnostics.CodeAnalysis;
using System.Text;
using PrTooling.Core.Model;

namespace PrTooling.Core.Intervals;

/// <summary>
/// An immutable set of 1-based line numbers, stored normalised (README §8, INV-RS-1): every interval
/// has <c>startLine &lt;= endLine</c>, intervals are sorted by start, and consecutive intervals
/// <c>a</c>, <c>b</c> satisfy <c>a.endLine + 1 &lt; b.startLine</c> (no overlap, no touching).
/// Every operation returns a normalised set. Equality is set equality.
/// </summary>
public sealed class IntervalSet : IEquatable<IntervalSet>
{
    private readonly Interval[] _intervals;

    private IntervalSet(Interval[] normalised) => _intervals = normalised;

    public static IntervalSet Empty { get; } = new([]);

    /// <summary>The normalised intervals, in order. Suitable for <see cref="FileIntervals.Intervals"/>.</summary>
    public IReadOnlyList<Interval> Intervals => _intervals;

    public bool IsEmpty => _intervals.Length == 0;

    /// <summary>The number of lines in the set.</summary>
    public long LineCount
    {
        get
        {
            long count = 0;
            foreach (Interval i in _intervals)
            {
                count += (long)i.EndLine - i.StartLine + 1;
            }

            return count;
        }
    }

    /// <summary>The set of lines <paramref name="startLine"/> to <paramref name="endLine"/> inclusive.</summary>
    public static IntervalSet Of(int startLine, int endLine) => Of([new Interval(startLine, endLine)]);

    /// <summary>
    /// Normalises any collection of intervals: sorts, and merges overlapping and touching intervals.
    /// </summary>
    /// <exception cref="ArgumentException">An interval starts below 1 or ends before it starts.</exception>
    public static IntervalSet Of(IEnumerable<Interval> intervals)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        Interval[] sorted = intervals.ToArray();
        foreach (Interval i in sorted)
        {
            ArgumentNullException.ThrowIfNull(i, nameof(intervals));
            if (i.StartLine < 1 || i.EndLine < i.StartLine)
            {
                throw new ArgumentException($"Interval {i} must have 1 <= startLine <= endLine.", nameof(intervals));
            }
        }

        Array.Sort(sorted, static (a, b) => a.StartLine.CompareTo(b.StartLine));
        return new IntervalSet(Merge(sorted));
    }

    /// <summary>
    /// Accepts <paramref name="intervals"/> only if it is already normalised (INV-RS-1), without
    /// changing it. On failure, <paramref name="offendingIndex"/> is the first interval that breaks
    /// the rule: one with <c>startLine &lt; 1</c> or <c>endLine &lt; startLine</c>, or one that
    /// overlaps, touches or comes before its predecessor.
    /// </summary>
    public static bool TryFromNormalised(IReadOnlyList<Interval> intervals, [NotNullWhen(true)] out IntervalSet? set, out int offendingIndex)
    {
        ArgumentNullException.ThrowIfNull(intervals);
        set = null;
        for (int i = 0; i < intervals.Count; i++)
        {
            Interval current = intervals[i];
            bool valid = current is not null &&
                current.StartLine >= 1 &&
                current.StartLine <= current.EndLine &&
                (i == 0 || (long)intervals[i - 1].EndLine + 1 < current.StartLine);
            if (!valid)
            {
                offendingIndex = i;
                return false;
            }
        }

        offendingIndex = -1;
        set = new IntervalSet(intervals.ToArray());
        return true;
    }

    public bool Contains(int line) => IndexOfIntervalContaining(line) >= 0;

    /// <summary>True when every line of <paramref name="interval"/> is in the set.</summary>
    public bool Contains(Interval interval)
    {
        ArgumentNullException.ThrowIfNull(interval);
        int index = IndexOfIntervalContaining(interval.StartLine);
        return index >= 0 && interval.EndLine <= _intervals[index].EndLine && interval.StartLine <= interval.EndLine;
    }

    /// <summary>True when every line of <paramref name="other"/> is in this set.</summary>
    public bool IsSupersetOf(IntervalSet other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return other._intervals.All(Contains);
    }

    public IntervalSet Union(IntervalSet other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.IsEmpty)
        {
            return this;
        }

        if (IsEmpty)
        {
            return other;
        }

        // Merge two sorted arrays, then coalesce.
        var merged = new Interval[_intervals.Length + other._intervals.Length];
        int a = 0, b = 0, k = 0;
        while (a < _intervals.Length || b < other._intervals.Length)
        {
            merged[k++] = b >= other._intervals.Length ||
                (a < _intervals.Length && _intervals[a].StartLine <= other._intervals[b].StartLine)
                ? _intervals[a++]
                : other._intervals[b++];
        }

        return new IntervalSet(Merge(merged));
    }

    public IntervalSet Intersect(IntervalSet other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var result = new List<Interval>();
        int a = 0, b = 0;
        while (a < _intervals.Length && b < other._intervals.Length)
        {
            Interval x = _intervals[a];
            Interval y = other._intervals[b];
            int start = Math.Max(x.StartLine, y.StartLine);
            int end = Math.Min(x.EndLine, y.EndLine);
            if (start <= end)
            {
                result.Add(new Interval(start, end));
            }

            if (x.EndLine < y.EndLine)
            {
                a++;
            }
            else
            {
                b++;
            }
        }

        // Pieces of the intersection of two normalised sets are already sorted and never touch.
        // Merge is a cheap safety net that keeps the invariant explicit.
        return new IntervalSet(Merge(result.ToArray()));
    }

    /// <summary>The lines in this set that are not in <paramref name="other"/>.</summary>
    public IntervalSet Difference(IntervalSet other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (IsEmpty || other.IsEmpty)
        {
            return this;
        }

        var result = new List<Interval>();
        int b = 0;
        foreach (Interval x in _intervals)
        {
            long start = x.StartLine;
            while (b < other._intervals.Length && other._intervals[b].EndLine < start)
            {
                b++;
            }

            int j = b;
            while (j < other._intervals.Length && other._intervals[j].StartLine <= x.EndLine)
            {
                Interval y = other._intervals[j];
                if (y.StartLine > start)
                {
                    result.Add(new Interval((int)start, y.StartLine - 1));
                }

                start = (long)y.EndLine + 1;
                j++;
            }

            if (start <= x.EndLine)
            {
                result.Add(new Interval((int)start, x.EndLine));
            }
        }

        return new IntervalSet(result.ToArray());
    }

    public bool Equals(IntervalSet? other) =>
        other is not null && _intervals.AsSpan().SequenceEqual(other._intervals);

    public override bool Equals(object? obj) => Equals(obj as IntervalSet);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (Interval i in _intervals)
        {
            hash.Add(i.StartLine);
            hash.Add(i.EndLine);
        }

        return hash.ToHashCode();
    }

    /// <summary>For diagnostics, for example <c>{1-3, 7-7}</c>.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder("{");
        sb.AppendJoin(", ", _intervals.Select(i => i.ToString()));
        return sb.Append('}').ToString();
    }

    private int IndexOfIntervalContaining(int line)
    {
        int lo = 0, hi = _intervals.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            Interval i = _intervals[mid];
            if (line < i.StartLine)
            {
                hi = mid - 1;
            }
            else if (line > i.EndLine)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }

        return -1;
    }

    /// <summary>Coalesces intervals sorted by start into normalised form.</summary>
    private static Interval[] Merge(Interval[] sorted)
    {
        if (sorted.Length == 0)
        {
            return [];
        }

        var result = new List<Interval>(sorted.Length);
        int start = sorted[0].StartLine;
        int end = sorted[0].EndLine;
        for (int i = 1; i < sorted.Length; i++)
        {
            Interval next = sorted[i];
            if ((long)end + 1 >= next.StartLine)
            {
                end = Math.Max(end, next.EndLine);
            }
            else
            {
                result.Add(new Interval(start, end));
                start = next.StartLine;
                end = next.EndLine;
            }
        }

        result.Add(new Interval(start, end));
        return result.ToArray();
    }
}
