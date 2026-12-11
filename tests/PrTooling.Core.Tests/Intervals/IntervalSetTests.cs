using CsCheck;
using PrTooling.Core.Intervals;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Intervals;

/// <summary>
/// WI-03 deliverable: IntervalSet (README §8). Example cases, then CsCheck properties against a
/// line-set model: normalisation (INV-RS-1), union, intersection, difference and contains, and the
/// algebraic laws, including idempotence.
/// </summary>
public sealed class IntervalSetTests
{
    private const int Domain = 60;

    private static readonly Gen<Interval> IntervalGen =
        Gen.Select(Gen.Int[1, Domain], Gen.Int[0, 8], (s, len) => new Interval(s, Math.Min(Domain, s + len)));

    private static readonly Gen<Interval[]> RawIntervals = IntervalGen.Array[0, 8];

    private static readonly Gen<IntervalSet> SetGen = RawIntervals.Select(IntervalSet.Of);

    [Fact]
    public void Of_sorts_merges_overlapping_and_touching_intervals()
    {
        IntervalSet set = IntervalSet.Of([new(10, 12), new(1, 3), new(4, 5), new(11, 20), new(30, 30), new(22, 22)]);

        Assert.Equal([new Interval(1, 5), new Interval(10, 20), new Interval(22, 22), new Interval(30, 30)], set.Intervals);
        Assert.Equal(5 + 11 + 1 + 1, set.LineCount);
    }

    [Fact]
    public void Of_rejects_invalid_intervals()
    {
        Assert.Throws<ArgumentException>(() => IntervalSet.Of(0, 3));
        Assert.Throws<ArgumentException>(() => IntervalSet.Of(5, 4));
    }

    [Fact]
    public void Empty_set()
    {
        Assert.True(IntervalSet.Empty.IsEmpty);
        Assert.Equal(0, IntervalSet.Empty.LineCount);
        Assert.Equal(IntervalSet.Empty, IntervalSet.Of([]));
        Assert.False(IntervalSet.Empty.Contains(1));
        Assert.Equal("{}", IntervalSet.Empty.ToString());
    }

    [Fact]
    public void Lines_at_int_max_value_do_not_overflow()
    {
        IntervalSet top = IntervalSet.Of(int.MaxValue - 1, int.MaxValue);

        Assert.Equal(2, top.LineCount);
        Assert.Equal(top, top.Union(IntervalSet.Of(int.MaxValue, int.MaxValue)));
        Assert.Equal(IntervalSet.Of(int.MaxValue - 1, int.MaxValue - 1), top.Difference(IntervalSet.Of(int.MaxValue, int.MaxValue)));
        Assert.True(IntervalSet.TryFromNormalised([new(1, int.MaxValue)], out _, out _));
    }

    [Fact]
    public void Difference_splits_an_interval()
    {
        IntervalSet result = IntervalSet.Of(1, 10).Difference(IntervalSet.Of([new(3, 4), new(7, 7)]));

        Assert.Equal([new Interval(1, 2), new Interval(5, 6), new Interval(8, 10)], result.Intervals);
    }

    [Fact]
    public void Contains_checks_lines_and_whole_intervals()
    {
        IntervalSet set = IntervalSet.Of([new(1, 3), new(10, 12)]);

        Assert.True(set.Contains(2));
        Assert.False(set.Contains(4));
        Assert.True(set.Contains(new Interval(10, 12)));
        Assert.False(set.Contains(new Interval(3, 10)));
    }

    [Theory]
    [InlineData(new[] { 1, 3, 5, 6 }, -1)]
    [InlineData(new[] { 1, 3, 4, 6 }, 1)] // touching
    [InlineData(new[] { 1, 3, 3, 6 }, 1)] // overlapping
    [InlineData(new[] { 5, 6, 1, 3 }, 1)] // unsorted
    [InlineData(new[] { 4, 3 }, 0)] // start > end
    [InlineData(new[] { 0, 3 }, 0)] // start < 1
    [InlineData(new int[0], -1)] // empty list: TryFromNormalised accepts; the schema's minItems is separate
    public void TryFromNormalised_enforces_inv_rs_1(int[] bounds, int expectedOffender)
    {
        Interval[] intervals = Enumerable.Range(0, bounds.Length / 2).Select(i => new Interval(bounds[2 * i], bounds[(2 * i) + 1])).ToArray();

        bool ok = IntervalSet.TryFromNormalised(intervals, out IntervalSet? set, out int offender);

        Assert.Equal(expectedOffender < 0, ok);
        Assert.Equal(expectedOffender, offender);
        if (ok)
        {
            Assert.Equal(intervals, set!.Intervals);
        }
    }

    [Fact]
    public void Example_reviewstate_intervals_are_normalised()
    {
        ReviewState state = PrToolJson.ReadReviewState(TestRepo.ReadSchemaBytes("examples/reviewstate.example.json"));

        foreach (FileIntervals file in state.ReviewedRanges)
        {
            Assert.True(IntervalSet.TryFromNormalised(file.Intervals, out IntervalSet? set, out _));
            Assert.Equal(set, IntervalSet.Of(file.Intervals));
        }
    }

    [Fact]
    public void Property_of_is_normalised_and_holds_exactly_the_input_lines()
    {
        RawIntervals.Sample(raw =>
        {
            IntervalSet set = IntervalSet.Of(raw);

            AssertNormalised(set);
            Assert.True(Model(raw).SetEquals(Lines(set)));
            Assert.Equal(Model(raw).Count, set.LineCount);
        });
    }

    [Fact]
    public void Property_normalisation_is_idempotent()
    {
        SetGen.Sample(set =>
        {
            Assert.Equal(set, IntervalSet.Of(set.Intervals));
            Assert.True(IntervalSet.TryFromNormalised(set.Intervals, out IntervalSet? again, out int offender));
            Assert.Equal(-1, offender);
            Assert.Equal(set, again);
        });
    }

    [Fact]
    public void Property_tryfromnormalised_accepts_exactly_the_normalised_lists()
    {
        RawIntervals.Sample(raw =>
        {
            bool accepted = IntervalSet.TryFromNormalised(raw, out IntervalSet? set, out _);
            bool normalised = IntervalSet.Of(raw).Intervals.SequenceEqual(raw);

            Assert.Equal(normalised, accepted);
            if (accepted)
            {
                Assert.Equal(IntervalSet.Of(raw), set);
            }
        });
    }

    [Fact]
    public void Property_operations_match_the_line_set_model()
    {
        Gen.Select(SetGen, SetGen).Sample((a, b) =>
        {
            HashSet<int> la = Lines(a), lb = Lines(b);

            IntervalSet union = a.Union(b);
            IntervalSet intersect = a.Intersect(b);
            IntervalSet difference = a.Difference(b);

            AssertNormalised(union);
            AssertNormalised(intersect);
            AssertNormalised(difference);
            Assert.True(Lines(union).SetEquals(la.Union(lb)));
            Assert.True(Lines(intersect).SetEquals(la.Intersect(lb)));
            Assert.True(Lines(difference).SetEquals(la.Except(lb)));
            Assert.Equal(la.IsSupersetOf(lb), a.IsSupersetOf(b));
        });
    }

    [Fact]
    public void Property_contains_matches_the_model()
    {
        Gen.Select(SetGen, Gen.Int[0, Domain + 2], IntervalGen).Sample((set, line, interval) =>
        {
            HashSet<int> lines = Lines(set);

            Assert.Equal(lines.Contains(line), set.Contains(line));
            Assert.Equal(Enumerable.Range(interval.StartLine, interval.EndLine - interval.StartLine + 1).All(lines.Contains), set.Contains(interval));
        });
    }

    [Fact]
    public void Property_algebraic_laws()
    {
        Gen.Select(SetGen, SetGen, SetGen).Sample((a, b, c) =>
        {
            // Idempotence.
            Assert.Equal(a, a.Union(a));
            Assert.Equal(a, a.Intersect(a));
            Assert.Equal(IntervalSet.Empty, a.Difference(a));
            Assert.Equal(a.Difference(b), a.Difference(b).Difference(b));
            Assert.Equal(a.Union(b), a.Union(b).Union(b));

            // Identity and commutativity.
            Assert.Equal(a, a.Union(IntervalSet.Empty));
            Assert.Equal(a, a.Difference(IntervalSet.Empty));
            Assert.Equal(a.Union(b), b.Union(a));
            Assert.Equal(a.Intersect(b), b.Intersect(a));

            // Associativity and the difference identities.
            Assert.Equal(a.Union(b).Union(c), a.Union(b.Union(c)));
            Assert.Equal(a, a.Difference(b).Union(a.Intersect(b)));
            Assert.Equal(IntervalSet.Empty, a.Difference(b).Intersect(b));
            Assert.Equal(a.Difference(b.Union(c)), a.Difference(b).Difference(c));

            // Equality agrees with hashing.
            if (a.Equals(b))
            {
                Assert.Equal(a.GetHashCode(), b.GetHashCode());
            }
        });
    }

    private static void AssertNormalised(IntervalSet set)
    {
        IReadOnlyList<Interval> list = set.Intervals;
        for (int i = 0; i < list.Count; i++)
        {
            Assert.True(list[i].StartLine >= 1 && list[i].StartLine <= list[i].EndLine, $"Bad interval {list[i]} in {set}");
            if (i > 0)
            {
                Assert.True(list[i - 1].EndLine + 1 < list[i].StartLine, $"Not normalised: {set}");
            }
        }
    }

    private static HashSet<int> Model(IEnumerable<Interval> intervals) =>
        intervals.SelectMany(i => Enumerable.Range(i.StartLine, i.EndLine - i.StartLine + 1)).ToHashSet();

    private static HashSet<int> Lines(IntervalSet set) => Model(set.Intervals);
}
