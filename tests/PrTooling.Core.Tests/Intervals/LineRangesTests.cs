using System.Text.Json.Nodes;
using PrTooling.Core.Intervals;

namespace PrTooling.Core.Tests.Intervals;

/// <summary>Reviewed line ranges (docs/design/range-review.md): the pure interval logic and the strict document reader.</summary>
public sealed class LineRangesTests
{
    private static LineSpan R(int from, int to) => new(from, to);

    [Fact]
    public void Normalize_sorts_and_coalesces_overlapping_and_adjacent_ranges()
    {
        Assert.Equal([R(1, 5), R(10, 20), R(30, 30)], LineRanges.Normalize([R(10, 12), R(1, 3), R(4, 5), R(11, 20), R(30, 30)]));
        Assert.Empty(LineRanges.Normalize([]));
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(-1, 3)]
    [InlineData(5, 4)]
    [InlineData(1, LineRanges.MaxLine + 1)]
    public void Normalize_refuses_an_invalid_range(int from, int to) =>
        Assert.Throws<ArgumentException>(() => LineRanges.Normalize([R(from, to)]));

    [Fact]
    public void The_largest_line_does_not_overflow_the_adjacency_check()
    {
        Assert.Equal([R(1, LineRanges.MaxLine)], LineRanges.Normalize([R(1, 5), R(6, LineRanges.MaxLine)]));
        Assert.True(LineRanges.IsCanonical([R(1, 5), R(7, LineRanges.MaxLine)], out _));
    }

    [Fact]
    public void Mark_is_union_idempotent_and_coalesces_adjacent_ranges()
    {
        IReadOnlyList<LineSpan> once = LineRanges.Mark([R(1, 3)], R(4, 6));
        Assert.Equal([R(1, 6)], once);
        Assert.Equal(once, LineRanges.Mark(once, R(4, 6)));
        Assert.Equal(once, LineRanges.Mark(once, R(2, 3)));
        Assert.Equal([R(1, 3), R(5, 6)], LineRanges.Mark([R(1, 3)], R(5, 6)));
        Assert.Equal([R(1, 9)], LineRanges.Mark([R(1, 3), R(5, 6), R(8, 9)], R(2, 8)));
    }

    [Fact]
    public void Unmark_subtracts_and_the_middle_of_a_range_splits_it()
    {
        Assert.Equal([R(1, 3), R(8, 10)], LineRanges.Unmark([R(1, 10)], R(4, 7)));
        Assert.Equal([R(3, 10)], LineRanges.Unmark([R(1, 10)], R(1, 2)));
        Assert.Equal([R(1, 8)], LineRanges.Unmark([R(1, 10)], R(9, 20)));
        Assert.Empty(LineRanges.Unmark([R(1, 10)], R(1, 10)));
        Assert.Empty(LineRanges.Unmark([R(2, 4), R(6, 8)], R(1, 9)));
        Assert.Equal([R(1, 3)], LineRanges.Unmark([R(1, 3)], R(5, 6)));
        Assert.Equal([R(1, 2), R(6, 8)], LineRanges.Unmark([R(1, 4), R(6, 8)], R(3, 5)));
    }

    [Theory]
    [InlineData(1, 5, 10, 1, 5)]
    [InlineData(3, 100, 10, 3, 10)]
    [InlineData(10, 10, 10, 10, 10)]
    public void Clamp_cuts_to_the_last_line(int from, int to, int total, int expectedFrom, int expectedTo) =>
        Assert.Equal(R(expectedFrom, expectedTo), LineRanges.Clamp(from, to, total));

    [Theory]
    [InlineData(11, 12, 10)]
    [InlineData(0, 3, 10)]
    [InlineData(5, 4, 10)]
    [InlineData(1, 1, 0)]
    public void Clamp_is_null_when_nothing_is_left(int from, int to, int total) =>
        Assert.Null(LineRanges.Clamp(from, to, total));

    [Fact]
    public void Coverage_counts_lines()
    {
        Assert.Equal(0, LineRanges.Coverage([]));
        Assert.Equal(5 + 1, LineRanges.Coverage([R(1, 5), R(9, 9)]));
        Assert.Equal(LineRanges.MaxLine, LineRanges.Coverage([R(1, LineRanges.MaxLine)]));
    }

    [Theory]
    [InlineData(1, 3, 4, 6, false)]
    [InlineData(1, 3, 5, 6, true)]
    public void IsCanonical_needs_a_gap_between_neighbours(int a, int b, int c, int d, bool canonical) =>
        Assert.Equal(canonical, LineRanges.IsCanonical([R(a, b), R(c, d)], out _));

    [Fact]
    public void IsCanonical_names_the_first_offender()
    {
        Assert.False(LineRanges.IsCanonical([R(1, 2), R(5, 6), R(3, 4)], out int index));
        Assert.Equal(2, index);
        Assert.False(LineRanges.IsCanonical([R(0, 2)], out index));
        Assert.Equal(0, index);
    }

    // ---- the document ----

    private static readonly string Sha40 = new('a', 40);

    private static JsonObject Entry(string path = "src/A.cs", string side = "head", string? repo = null, string? sha = null, string ranges = "[[1,3],[5,6]]")
    {
        var o = new JsonObject { ["path"] = path, ["side"] = side, ["repo"] = repo, ["sha"] = sha, ["ranges"] = JsonNode.Parse(ranges) };
        return o;
    }

    private static bool Parses(JsonNode? node) => ReviewedRanges.TryParse(node, out _, out _);

    [Fact]
    public void An_absent_member_is_the_empty_set_and_a_valid_document_round_trips()
    {
        Assert.True(ReviewedRanges.TryParse(null, out ReviewedRanges? none, out _));
        Assert.Equal(0, none.Files);

        var doc = new JsonArray(
            Entry(),
            Entry("src/A.cs", "base"),
            Entry("docs/N.md", "head", "other-org/other-repo", Sha40, "[[2,2]]"),
            Entry("docs/N.md", "head", "other-org/other-repo", new string('b', 64), "[[1,9]]"));
        Assert.True(ReviewedRanges.TryParse(doc, out ReviewedRanges? parsed, out string error), error);
        Assert.Equal(4, parsed.Files);
        Assert.Equal(6, parsed.RangeCount);
        Assert.Equal(5 + 5 + 1 + 9, parsed.Lines);
        Assert.True(ReviewedRanges.TryParse(parsed.ToJson(), out ReviewedRanges? again, out _));
        Assert.True(JsonNode.DeepEquals(parsed.ToJson(), again.ToJson()));
    }

    public static TheoryData<string> BadDocuments() => new()
    {
        "{}",
        "[1]",
        """[{"path":"a.cs","side":"head","ranges":[[1,2]],"extra":1}]""",
        """[{"side":"head","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"both","ranges":[[1,2]]}]""",
        """[{"path":"/abs.cs","side":"head","ranges":[[1,2]]}]""",
        """[{"path":"a/../b.cs","side":"head","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[]}]""",
        """[{"path":"a.cs","side":"head"}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1,2,3]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[["1",2]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1.5,2]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[0,2]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[3,2]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1,10000001]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1,99999999999]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[5,6],[1,2]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1,3],[3,5]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1,3],[4,5]]}]""",
        """[{"path":"a.cs","side":"head","repo":"o/r","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","sha":"a","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","repo":"O/R","sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","repo":"o/..","sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","repo":"o","sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"base","repo":"o/r","sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","repo":"o/r","sha":"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","repo":"o/r","sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","ranges":[[1,2]]},{"path":"a.cs","side":"head","repo":null,"sha":null,"ranges":[[4,5]]}]""",
        """[{"path":7,"side":"head","ranges":[[1,2]]}]""",
        """[{"path":"a.cs","side":"head","repo":5,"sha":null,"ranges":[[1,2]]}]""",
    };

    [Theory]
    [MemberData(nameof(BadDocuments))]
    public void A_bad_document_is_refused(string json) => Assert.False(Parses(JsonNode.Parse(json)));

    [Fact]
    public void The_caps_hold_at_their_boundaries()
    {
        static JsonObject FileWith(string path, int ranges) =>
            Entry(path, ranges: "[" + string.Join(",", Enumerable.Range(0, ranges).Select(i => $"[{(i * 2) + 1},{(i * 2) + 1}]")) + "]");

        Assert.True(Parses(new JsonArray(FileWith("a.cs", LineRanges.MaxRangesPerFile))));
        Assert.False(Parses(new JsonArray(FileWith("a.cs", LineRanges.MaxRangesPerFile + 1))));

        JsonArray manyFiles = new([.. Enumerable.Range(0, LineRanges.MaxFiles).Select(i => FileWith($"f{i}.cs", 1))]);
        Assert.True(Parses(manyFiles));
        manyFiles.Add(FileWith("one-more.cs", 1));
        Assert.False(Parses(manyFiles));

        // 20000 ranges in total: 10 files of 2000 pass, an eleventh range anywhere does not.
        JsonArray total = new([.. Enumerable.Range(0, 10).Select(i => FileWith($"t{i}.cs", 2000))]);
        Assert.True(Parses(total));
        total.Add(FileWith("extra.cs", 1));
        Assert.False(Parses(total));
    }

    [Fact]
    public void Marking_stops_at_the_caps_and_leaves_the_set_unchanged()
    {
        var set = new ReviewedRanges();
        var key = new RangeKey("a.cs", "head", null, null);
        for (int i = 0; i < LineRanges.MaxRangesPerFile; i++)
        {
            Assert.True(set.TryMark(key, new LineSpan((i * 2) + 1, (i * 2) + 1)));
        }

        Assert.False(set.TryMark(key, new LineSpan((LineRanges.MaxRangesPerFile * 2) + 2, (LineRanges.MaxRangesPerFile * 2) + 2)));
        Assert.Equal(LineRanges.MaxRangesPerFile, set.RangeCount);
        Assert.True(set.TryMark(key, new LineSpan(1, 3)));
        Assert.True(set.TryUnmark(key, new LineSpan(1, LineRanges.MaxLine)));
        Assert.Equal(0, set.Files);

        for (int i = 0; i < LineRanges.MaxFiles; i++)
        {
            Assert.True(set.TryMark(new RangeKey($"f{i}.cs", "head", null, null), new LineSpan(1, 1)));
        }

        Assert.False(set.TryMark(new RangeKey("more.cs", "head", null, null), new LineSpan(1, 1)));
        Assert.True(set.TryMark(new RangeKey("f0.cs", "head", null, null), new LineSpan(5, 5)));
    }

    [Fact]
    public void Unmarking_to_nothing_removes_the_entry()
    {
        var set = new ReviewedRanges();
        var key = new RangeKey("a.cs", "base", null, null);
        Assert.True(set.TryMark(key, new LineSpan(2, 9)));
        Assert.True(set.TryUnmark(key, new LineSpan(1, 20)));
        Assert.Equal(0, set.Files);
        Assert.Empty(set.ToJson());
        Assert.True(set.TryUnmark(key, new LineSpan(1, 2)));
    }
}
