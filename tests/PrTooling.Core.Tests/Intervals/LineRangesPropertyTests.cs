using System.Text.Json.Nodes;
using PrTooling.Core.Intervals;

namespace PrTooling.Core.Tests.Intervals;

/// <summary>
/// Property and adversarial tests for <see cref="LineRanges"/> and <see cref="ReviewedRanges"/>. No property library is
/// referenced by the repo, so these use seeded <see cref="Random"/> generators with fixed seeds and many iterations; every
/// failure message carries the seed and iteration so a case can be replayed.
/// </summary>
public sealed class LineRangesPropertyTests
{
    private const int Universe = 200;
    private const int Iterations = 3000;

    private static LineSpan R(int from, int to) => new(from, to);

    private static string Where(int seed, int iteration) => $"seed {seed}, iteration {iteration}";

    /// <summary>The naive reference: one flag per line of a small window starting at <c>offset + 1</c>.</summary>
    private sealed class Model(int offset = 0)
    {
        public bool[] Lines { get; } = new bool[Universe + 2];

        public void Mark(LineSpan r) => Set(r, true);

        public void Unmark(LineSpan r) => Set(r, false);

        public Model Clone()
        {
            var copy = new Model(offset);
            Lines.CopyTo(copy.Lines, 0);
            return copy;
        }

        public long Popcount => Lines.Count(b => b);

        public int Runs => ToSpans().Count;

        public List<LineSpan> ToSpans()
        {
            var spans = new List<LineSpan>();
            for (int i = 1; i <= Universe; i++)
            {
                if (!Lines[i])
                {
                    continue;
                }

                int start = i;
                while (i + 1 <= Universe && Lines[i + 1])
                {
                    i++;
                }

                spans.Add(R(offset + start, offset + i));
            }

            return spans;
        }

        public bool Equivalent(Model other) => Lines.SequenceEqual(other.Lines);

        private void Set(LineSpan r, bool value)
        {
            for (int l = r.From - offset; l <= r.To - offset; l++)
            {
                Lines[l] = value;
            }
        }
    }

    private static readonly int[] Offsets = [0, LineRanges.MaxLine - Universe];

    private static LineSpan RandomSpan(Random random, int offset, int maxLength = Universe)
    {
        int from = random.Next(1, Universe + 1);
        int length = random.Next(0, Math.Min(maxLength, Universe - from + 1));
        // Favour short spans so that adjacency and splits are common.
        if (random.Next(3) != 0)
        {
            length = Math.Min(length, random.Next(0, 4));
        }

        return R(offset + from, offset + from + length);
    }

    private static void AssertCanonical(IReadOnlyList<LineSpan> spans, string where)
    {
        Assert.True(LineRanges.IsCanonical(spans, out int bad), $"{where}: not canonical at {bad}: {string.Join(",", spans)}");
        for (int i = 1; i < spans.Count; i++)
        {
            Assert.True((long)spans[i - 1].To + 1 < spans[i].From, $"{where}: neighbours touch or overlap: {spans[i - 1]} {spans[i]}");
        }
    }

    // ---- LineRanges ----

    [Fact]
    public void Normalize_is_idempotent_canonical_and_equal_to_the_model()
    {
        const int Seed = 20261211;
        var random = new Random(Seed);
        foreach (int offset in Offsets)
        {
            for (int i = 0; i < Iterations; i++)
            {
                string where = Where(Seed, i) + $", offset {offset}";
                LineSpan[] input = [.. Enumerable.Range(0, random.Next(0, 12)).Select(_ => RandomSpan(random, offset))];
                var model = new Model(offset);
                foreach (LineSpan r in input)
                {
                    model.Mark(r);
                }

                IReadOnlyList<LineSpan> once = LineRanges.Normalize(input);
                AssertCanonical(once, where);
                Assert.Equal(model.ToSpans(), once);
                Assert.Equal(once, LineRanges.Normalize(once));
                Assert.Equal(once, LineRanges.Normalize(once.Reverse()));
                Assert.Equal(model.Popcount, LineRanges.Coverage(once));
                Assert.Equal(once, LineRanges.Normalize([.. input, .. input]));
            }
        }
    }

    [Fact]
    public void Random_op_sequences_agree_with_a_bitset_model_at_every_step()
    {
        const int Seed = 20261212;
        var random = new Random(Seed);
        foreach (int offset in Offsets)
        {
            for (int i = 0; i < 400; i++)
            {
                var model = new Model(offset);
                IReadOnlyList<LineSpan> actual = [];
                for (int step = 0; step < 40; step++)
                {
                    string where = Where(Seed, i) + $", offset {offset}, step {step}";
                    LineSpan span = RandomSpan(random, offset);
                    Model before = model.Clone();
                    IReadOnlyList<LineSpan> beforeSpans = actual;
                    bool mark = random.Next(2) == 0;
                    if (mark)
                    {
                        model.Mark(span);
                        actual = LineRanges.Mark(actual, span);
                        Assert.Equal(actual, LineRanges.Mark(actual, span));
                    }
                    else
                    {
                        model.Unmark(span);
                        actual = LineRanges.Unmark(actual, span);
                        Assert.Equal(actual, LineRanges.Unmark(actual, span));
                    }

                    AssertCanonical(actual, where);
                    Assert.Equal(model.ToSpans(), actual);
                    Assert.Equal(model.Popcount, LineRanges.Coverage(actual));
                    Assert.Equal(before.ToSpans(), beforeSpans);
                }
            }
        }
    }

    [Fact]
    public void Unmark_of_a_subset_removes_exactly_it_and_mark_unmark_round_trips_only_without_overlap()
    {
        const int Seed = 20261213;
        var random = new Random(Seed);
        int disjoint = 0;
        int overlapping = 0;
        for (int i = 0; i < Iterations; i++)
        {
            string where = Where(Seed, i);
            var model = new Model();
            foreach (LineSpan r in Enumerable.Range(0, random.Next(0, 8)).Select(_ => RandomSpan(random, 0)))
            {
                model.Mark(r);
            }

            List<LineSpan> state = model.ToSpans();
            LineSpan range = RandomSpan(random, 0);
            bool overlaps = Enumerable.Range(range.From, range.To - range.From + 1).Any(l => model.Lines[l]);

            // The law: Unmark(Mark(S, R), R) = Unmark(S, R) always; it equals S exactly when R and S share no line.
            IReadOnlyList<LineSpan> roundTrip = LineRanges.Unmark(LineRanges.Mark(state, range), range);
            Assert.Equal(LineRanges.Unmark(state, range), roundTrip);
            if (overlaps)
            {
                overlapping++;
                Assert.NotEqual(state, roundTrip);
            }
            else
            {
                disjoint++;
                Assert.True(state.SequenceEqual(roundTrip), where + ": a disjoint mark then unmark must restore the state");
            }

            // Mark(Unmark(S, R), R) = Mark(S, R): re-marking restores the union.
            Assert.Equal(LineRanges.Mark(state, range), LineRanges.Mark(LineRanges.Unmark(state, range), range));

            // Unmarking a subset of the state removes exactly those lines.
            if (state.Count > 0)
            {
                LineSpan host = state[random.Next(state.Count)];
                int from = random.Next(host.From, host.To + 1);
                var subset = R(from, random.Next(from, host.To + 1));
                Model expected = model.Clone();
                expected.Unmark(subset);
                IReadOnlyList<LineSpan> after = LineRanges.Unmark(state, subset);
                Assert.Equal(expected.ToSpans(), after);
                Assert.Equal(LineRanges.Coverage(state) - (subset.To - subset.From + 1), LineRanges.Coverage(after));
            }
        }

        Assert.True(disjoint > 200 && overlapping > 200, $"generator is unbalanced: {disjoint} disjoint, {overlapping} overlapping");
    }

    [Fact]
    public void Union_is_commutative_associative_idempotent_and_has_the_empty_identity()
    {
        const int Seed = 20261214;
        var random = new Random(Seed);
        static IReadOnlyList<LineSpan> Union(IReadOnlyList<LineSpan> a, IReadOnlyList<LineSpan> b) => LineRanges.Normalize([.. a, .. b]);
        IReadOnlyList<LineSpan> Gen() => LineRanges.Normalize([.. Enumerable.Range(0, random.Next(0, 6)).Select(_ => RandomSpan(random, 0))]);
        for (int i = 0; i < Iterations; i++)
        {
            string where = Where(Seed, i);
            IReadOnlyList<LineSpan> a = Gen();
            IReadOnlyList<LineSpan> b = Gen();
            IReadOnlyList<LineSpan> c = Gen();
            Assert.True(Union(a, b).SequenceEqual(Union(b, a)), where + ": commutative");
            Assert.True(Union(Union(a, b), c).SequenceEqual(Union(a, Union(b, c))), where + ": associative");
            Assert.True(Union(a, a).SequenceEqual(a), where + ": idempotent");
            Assert.True(Union(a, []).SequenceEqual(a), where + ": identity");

            // Marking range-by-range reaches the same set whatever the order.
            IReadOnlyList<LineSpan> viaMark = b.Aggregate(a, LineRanges.Mark);
            Assert.True(viaMark.SequenceEqual(Union(a, b)), where + ": mark fold equals union");
            IReadOnlyList<LineSpan> reversed = b.Reverse().Aggregate(a, LineRanges.Mark);
            Assert.True(viaMark.SequenceEqual(reversed), where + ": mark order");
        }
    }

    [Fact]
    public void Clamp_matches_the_naive_definition_across_the_whole_long_range()
    {
        const int Seed = 20261215;
        var random = new Random(Seed);
        long[] edges = [long.MinValue, -1, 0, 1, 2, 9, 10, 11, LineRanges.MaxLine, LineRanges.MaxLine + 1L, int.MaxValue, (long)int.MaxValue + 1, long.MaxValue];
        for (int i = 0; i < Iterations; i++)
        {
            long from = random.Next(3) == 0 ? edges[random.Next(edges.Length)] : random.Next(-3, 15);
            long to = random.Next(3) == 0 ? edges[random.Next(edges.Length)] : random.Next(-3, 15);
            int total = random.Next(3) == 0 ? new[] { 0, 1, int.MaxValue, LineRanges.MaxLine }[random.Next(4)] : random.Next(0, 12);

            LineSpan? expected = from >= 1 && from <= to && from <= total ? R((int)from, (int)Math.Min(to, total)) : null;
            Assert.True(expected == LineRanges.Clamp(from, to, total), $"{Where(Seed, i)}: Clamp({from},{to},{total})");
        }
    }

    [Fact]
    public void Boundaries_at_line_one_and_the_largest_line()
    {
        const int Max = LineRanges.MaxLine;
        Assert.Equal([R(1, 1)], LineRanges.Mark([], R(1, 1)));
        Assert.Equal([R(Max, Max)], LineRanges.Mark([], R(Max, Max)));
        Assert.Equal([R(1, Max)], LineRanges.Mark([R(1, 1)], R(2, Max)));
        Assert.Equal([R(1, Max)], LineRanges.Mark([R(Max, Max)], R(1, Max - 1)));
        Assert.Equal([R(1, 1), R(Max, Max)], LineRanges.Mark([R(1, 1)], R(Max, Max)));
        Assert.Equal([R(2, Max)], LineRanges.Unmark([R(1, Max)], R(1, 1)));
        Assert.Equal([R(1, Max - 1)], LineRanges.Unmark([R(1, Max)], R(Max, Max)));
        Assert.Equal([R(1, 1), R(3, Max)], LineRanges.Unmark([R(1, Max)], R(2, 2)));
        Assert.Equal([R(1, Max / 2 - 1), R(Max / 2 + 1, Max)], LineRanges.Unmark([R(1, Max)], R(Max / 2, Max / 2)));
        Assert.Empty(LineRanges.Unmark([R(1, Max)], R(1, Max)));
        Assert.Equal(Max, LineRanges.Coverage([R(1, Max)]));
        Assert.Equal(Max - 1, LineRanges.Coverage(LineRanges.Unmark([R(1, Max)], R(Max / 3, Max / 3))));
        Assert.Equal(2, LineRanges.Coverage([R(1, 1), R(Max, Max)]));

        // Invalid arguments are refused, never wrapped around.
        Assert.Throws<ArgumentException>(() => LineRanges.Mark([], R(0, 1)));
        Assert.Throws<ArgumentException>(() => LineRanges.Mark([], R(1, Max + 1)));
        Assert.Throws<ArgumentException>(() => LineRanges.Mark([], R(int.MaxValue, int.MaxValue)));
        Assert.Throws<ArgumentException>(() => LineRanges.Mark([], R(int.MinValue, 1)));
        Assert.Throws<ArgumentException>(() => LineRanges.Unmark([R(1, 3)], R(0, 1)));
        Assert.Throws<ArgumentException>(() => LineRanges.Unmark([R(1, 3)], R(3, 2)));
        Assert.Throws<ArgumentException>(() => LineRanges.Unmark([R(1, 3)], R(1, Max + 1)));
        Assert.False(LineRanges.IsCanonical([R(int.MaxValue, int.MaxValue)], out _));
        Assert.False(LineRanges.IsCanonical([R(int.MinValue, 0)], out _));
        Assert.False(LineRanges.IsCanonical([R(1, Max), R(Max, Max)], out _));
    }

    [Fact]
    public void IsCanonical_agrees_with_normalize_on_random_lists()
    {
        const int Seed = 20261216;
        var random = new Random(Seed);
        int canonical = 0;
        for (int i = 0; i < Iterations; i++)
        {
            LineSpan[] list = [.. Enumerable.Range(0, random.Next(0, 5)).Select(_ => RandomSpan(random, 0, 6))];
            bool expected = list.Select((r, idx) => idx == 0 || list[idx - 1].To + 1 < r.From).All(b => b);
            bool actual = LineRanges.IsCanonical(list, out int index);
            Assert.True(expected == actual, $"{Where(Seed, i)}: {string.Join(",", list)}");
            Assert.Equal(actual, index == -1);
            if (actual)
            {
                canonical++;
                Assert.Equal(list, LineRanges.Normalize(list));
            }
        }

        Assert.True(canonical > 100, "generator never produced canonical lists");
    }

    // ---- ReviewedRanges: model, caps ----

    private static RangeKey Key(int i, string side = "head") => new($"f{i}.cs", side, null, null);

    [Fact]
    public void The_keyed_set_agrees_with_a_model_for_random_ops_over_several_keys_and_sides()
    {
        const int Seed = 20261217;
        var random = new Random(Seed);
        RangeKey[] keys =
        [
            Key(0), Key(0, "base"), Key(1),
            new("docs/N.md", "head", "other-org/other-repo", new string('a', 40)),
            new("docs/N.md", "head", "other-org/other-repo", new string('b', 64)),
        ];
        for (int i = 0; i < 200; i++)
        {
            var set = new ReviewedRanges();
            var models = keys.ToDictionary(k => k, _ => new Model());
            for (int step = 0; step < 60; step++)
            {
                string where = Where(Seed, i) + $", step {step}";
                RangeKey key = keys[random.Next(keys.Length)];
                LineSpan span = RandomSpan(random, 0);
                if (random.Next(5) < 3)
                {
                    Assert.True(set.TryMark(key, span), where);
                    models[key].Mark(span);
                }
                else
                {
                    Assert.True(set.TryUnmark(key, span), where);
                    models[key].Unmark(span);
                }

                foreach ((RangeKey k, Model m) in models)
                {
                    Assert.Equal(m.ToSpans(), set.Get(k));
                }

                Assert.Equal(models.Values.Count(m => m.Popcount > 0), set.Files);
                Assert.Equal(models.Values.Sum(m => (long)m.Runs), set.RangeCount);
                Assert.Equal(models.Values.Sum(m => m.Popcount), set.Lines);
            }

            // Keys never merge: the document round-trips and keeps every key apart.
            Assert.True(ReviewedRanges.TryParse(set.ToJson(), out ReviewedRanges? again, out string error), $"{Where(Seed, i)}: {error}");
            Assert.True(JsonNode.DeepEquals(set.ToJson(), again.ToJson()), Where(Seed, i));
        }
    }

    /// <summary>Applies one op to the model and says whether the documented caps allow it.</summary>
    private static bool ModelAllows(Dictionary<RangeKey, Model> models, RangeKey key, LineSpan span, bool mark, out Model after)
    {
        Model before = models.TryGetValue(key, out Model? m) ? m : new Model();
        after = before.Clone();
        if (mark)
        {
            after.Mark(span);
        }
        else
        {
            if (before.Popcount == 0)
            {
                return true;
            }

            after.Unmark(span);
        }

        int total = models.Values.Sum(x => x.Runs) - before.Runs + after.Runs;
        bool newFile = mark && before.Popcount == 0 && models.Count(x => x.Value.Popcount > 0) >= LineRanges.MaxFiles;
        return after.Runs <= LineRanges.MaxRangesPerFile && !newFile && total <= LineRanges.MaxRangesTotal;
    }

    private static string Snapshot(ReviewedRanges set) => set.ToJson().ToJsonString();

    [Fact]
    public void A_refused_op_leaves_the_state_unchanged_and_acceptance_matches_the_caps_exactly_per_file()
    {
        // One key, a universe wide enough to pass 2000 runs: single odd lines make a run each.
        const int Seed = 20261218;
        var random = new Random(Seed);
        var set = new ReviewedRanges();
        RangeKey key = Key(0);
        var lines = new bool[5000];
        int refused = 0;
        for (int i = 0; i < 12000; i++)
        {
            int line = random.Next(0, 2250) * 2 + 1;
            bool mark = random.Next(25) != 0;
            int to = random.Next(40) == 0 ? Math.Min(4499, line + random.Next(0, 3)) : line;
            if (!mark)
            {
                line = random.Next(1, 4500);
                to = Math.Min(4499, line + random.Next(0, 3));
            }

            string before = Snapshot(set);
            bool[] copy = (bool[])lines.Clone();
            for (int l = line; l <= to; l++)
            {
                copy[l] = mark;
            }

            int runs = Enumerable.Range(1, 4499).Count(l => copy[l] && !copy[l - 1]);
            bool expected = runs <= LineRanges.MaxRangesPerFile;
            bool accepted = mark ? set.TryMark(key, R(line, to)) : set.TryUnmark(key, R(line, to));
            Assert.True(expected == accepted, $"{Where(Seed, i)}: runs after {runs}");
            if (accepted)
            {
                lines = copy;
            }
            else
            {
                refused++;
                Assert.Equal(before, Snapshot(set));
            }

            Assert.True(set.RangeCount <= LineRanges.MaxRangesPerFile, Where(Seed, i));
            Assert.Equal(lines.Count(b => b), set.Lines);
        }

        Assert.True(refused > 0, "never reached the cap; the test proves nothing");
    }

    [Fact]
    public void The_file_and_total_caps_are_exact_and_refusals_change_nothing()
    {
        const int Seed = 20261219;
        var random = new Random(Seed);
        var set = new ReviewedRanges();
        var models = new Dictionary<RangeKey, Model>();
        RangeKey[] pool = [.. Enumerable.Range(0, 520).Select(i => Key(i))];
        int refused = 0;
        for (int i = 0; i < 4000; i++)
        {
            RangeKey key = pool[random.Next(pool.Length)];
            LineSpan span = RandomSpan(random, 0, 3);
            bool mark = random.Next(6) != 0;
            string before = Snapshot(set);
            bool expected = ModelAllows(models, key, span, mark, out Model after);
            bool accepted = mark ? set.TryMark(key, span) : set.TryUnmark(key, span);
            Assert.True(expected == accepted, $"{Where(Seed, i)}: expected {expected}");
            if (accepted)
            {
                if (after.Popcount == 0)
                {
                    models.Remove(key);
                }
                else
                {
                    models[key] = after;
                }
            }
            else
            {
                refused++;
                Assert.Equal(before, Snapshot(set));
            }

            Assert.True(set.Files <= LineRanges.MaxFiles && set.RangeCount <= LineRanges.MaxRangesTotal, Where(Seed, i));
        }

        Assert.True(refused > 0 && set.Files == LineRanges.MaxFiles, $"file cap not reached: {set.Files} files, {refused} refused");
    }

    [Fact]
    public void The_total_cap_is_exact_across_files()
    {
        var set = new ReviewedRanges();
        // 10 files x 2000 singles = 20000 ranges, then nothing more fits anywhere, not even a new line in an existing file's gap.
        for (int f = 0; f < 10; f++)
        {
            for (int i = 0; i < LineRanges.MaxRangesPerFile; i++)
            {
                Assert.True(set.TryMark(Key(f), R((i * 2) + 1, (i * 2) + 1)));
            }
        }

        string full = Snapshot(set);
        Assert.Equal(LineRanges.MaxRangesTotal, set.RangeCount);
        Assert.False(set.TryMark(Key(10), R(1, 1)));
        Assert.False(set.TryMark(Key(3), R(5000, 5000)));
        Assert.Equal(full, Snapshot(set));

        // A mark that merges neighbours reduces the count and is allowed at the cap; one that adds a range is not.
        Assert.True(set.TryMark(Key(3), R(1, 3)));
        Assert.Equal(LineRanges.MaxRangesTotal - 1, set.RangeCount);
        Assert.True(set.TryMark(Key(10), R(1, 1)));
        Assert.False(set.TryMark(Key(10), R(5, 5)));
    }

    [Fact]
    public void An_unmark_that_splits_past_a_cap_is_refused_and_leaves_the_state_unchanged()
    {
        var set = new ReviewedRanges();
        RangeKey key = Key(0);
        for (int i = 0; i < LineRanges.MaxRangesPerFile - 1; i++)
        {
            Assert.True(set.TryMark(key, R((i * 2) + 1, (i * 2) + 1)));
        }

        Assert.True(set.TryMark(key, R(10_001, 10_005)));
        string before = Snapshot(set);
        Assert.Equal(LineRanges.MaxRangesPerFile, set.RangeCount);

        Assert.False(set.TryUnmark(key, R(10_003, 10_003)));
        Assert.Equal(before, Snapshot(set));
        // Trimming an end, removing a whole single, or splitting nothing is fine.
        Assert.True(set.TryUnmark(key, R(10_001, 10_001)));
        Assert.True(set.TryUnmark(key, R(1, 1)));
        Assert.True(set.TryUnmark(key, R(10_005, 10_005)));
        Assert.Equal(LineRanges.MaxRangesPerFile - 1, set.RangeCount);
    }

    [Fact]
    public void Huge_and_single_line_ranges_stay_correct_for_the_keyed_set()
    {
        var set = new ReviewedRanges();
        RangeKey key = Key(0);
        Assert.True(set.TryMark(key, R(1, LineRanges.MaxLine)));
        Assert.Equal(LineRanges.MaxLine, set.Lines);
        Assert.True(set.TryUnmark(key, R(LineRanges.MaxLine, LineRanges.MaxLine)));
        Assert.True(set.TryUnmark(key, R(1, 1)));
        Assert.Equal(LineRanges.MaxLine - 2, set.Lines);
        Assert.Equal([R(2, LineRanges.MaxLine - 1)], set.Get(key));
        Assert.True(set.TryMark(key, R(1, 1)));
        Assert.True(set.TryMark(key, R(LineRanges.MaxLine, LineRanges.MaxLine)));
        Assert.Equal([R(1, LineRanges.MaxLine)], set.Get(key));
        Assert.True(set.TryUnmark(key, R(1, LineRanges.MaxLine)));
        Assert.Equal(0, set.Files);
        Assert.Throws<ArgumentException>(() => set.TryMark(key, R(0, 0)));
        Assert.Throws<ArgumentException>(() => set.TryMark(key, R(1, LineRanges.MaxLine + 1)));
        Assert.Equal(0, set.Files);
    }

    // ---- the strict reader ----

    private static readonly string[] Paths = ["a.cs", "src/A.cs", "src/deep/dir/B.ts", "docs/Notes.md", "x y.txt"];

    private static JsonArray RandomCanonicalDocument(Random random, out ReviewedRanges set)
    {
        set = new ReviewedRanges();
        int entries = random.Next(0, 6);
        for (int e = 0; e < entries; e++)
        {
            string path = Paths[random.Next(Paths.Length)];
            RangeKey key = random.Next(3) switch
            {
                0 => new RangeKey(path, "head", null, null),
                1 => new RangeKey(path, "base", null, null),
                _ => new RangeKey(path, "head", random.Next(2) == 0 ? "other-org/other-repo" : "o1/r.2_x-y", random.Next(2) == 0 ? new string((char)('a' + random.Next(6)), 40) : new string('1', 64)),
            };
            for (int r = random.Next(1, 6); r > 0; r--)
            {
                int offset = random.Next(4) == 0 ? LineRanges.MaxLine - Universe : 0;
                Assert.True(set.TryMark(key, RandomSpan(random, offset, 12)));
            }
        }

        return set.ToJson();
    }

    [Fact]
    public void The_reader_round_trips_any_canonical_state_through_a_document_and_through_text()
    {
        const int Seed = 20261220;
        var random = new Random(Seed);
        for (int i = 0; i < Iterations; i++)
        {
            string where = Where(Seed, i);
            JsonArray doc = RandomCanonicalDocument(random, out ReviewedRanges original);
            Assert.True(ReviewedRanges.TryParse(doc, out ReviewedRanges? parsed, out string error), $"{where}: {error}");
            Assert.True(JsonNode.DeepEquals(doc, parsed.ToJson()), where);
            Assert.Equal(original.Files, parsed.Files);
            Assert.Equal(original.Lines, parsed.Lines);

            // The writer's text is what the store reads back.
            JsonNode fromText = JsonNode.Parse(doc.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }))!;
            Assert.True(ReviewedRanges.TryParse(fromText, out ReviewedRanges? again, out error), $"{where}: {error}");
            Assert.True(JsonNode.DeepEquals(doc, again.ToJson()), where);
        }
    }

    private static JsonArray Base() => new(
        Entry("a.cs", "head", null, null, [[1, 3], [5, 6], [9, 9]]),
        Entry("b.cs", "head", "other-org/other-repo", new string('a', 40), [[2, 2], [7, 8]]));

    private static JsonObject Entry(string path, string side, string? repo, string? sha, int[][] ranges) => new()
    {
        ["path"] = path,
        ["side"] = side,
        ["repo"] = repo,
        ["sha"] = sha,
        ["ranges"] = new JsonArray([.. ranges.Select(p => (JsonNode)new JsonArray(p[0], p[1]))]),
    };

    private static JsonArray RangesOf(JsonArray doc, int entry) => doc[entry]!["ranges"]!.AsArray();

    public static TheoryData<string> Mutations() => new()
    {
        "swap-neighbours", "overlap-by-one", "overlap-contained", "adjacent", "duplicate-range", "from-after-to", "zero-from", "negative-from",
        "to-above-max", "to-huge", "empty-ranges", "missing-ranges", "ranges-object", "ranges-string", "ranges-null", "pair-empty", "pair-one", "pair-three",
        "pair-object", "from-string", "to-string", "from-fraction", "from-bool", "from-null", "to-big-long", "to-double-exponent",
        "duplicate-key-same-ranges", "duplicate-key-other-ranges", "extra-member", "path-number", "path-null", "path-array", "path-empty", "path-absolute", "path-dotdot",
        "path-backslash", "path-nul", "side-number", "side-missing", "side-unknown", "side-upper", "repo-without-sha", "sha-without-repo", "repo-upper", "repo-number",
        "repo-bad-shape", "repo-dotdot", "sha-short", "sha-upper", "sha-non-hex", "sha-length-41", "sha-number", "base-with-repo", "entry-null", "entry-number", "entry-array",
        "root-object", "root-string", "too-many-ranges-per-file", "too-many-files", "too-many-total",
    };

    private static void Apply(string mutation, JsonArray doc)
    {
        JsonObject first = doc[0]!.AsObject();
        JsonObject second = doc[1]!.AsObject();
        JsonArray r0 = RangesOf(doc, 0);
        JsonArray Pair(int i) => r0[i]!.AsArray();
        void SetPair(int i, JsonNode? from, JsonNode? to)
        {
            r0[i] = new JsonArray(from, to);
        }

        switch (mutation)
        {
            case "swap-neighbours": (r0[0], r0[1]) = (r0[1]!.DeepClone(), r0[0]!.DeepClone()); break;
            case "overlap-by-one": SetPair(1, Pair(0)[1]!.GetValue<int>(), 6); break;
            case "overlap-contained": SetPair(1, 2, 2); break;
            case "adjacent": SetPair(1, 4, 6); break;
            case "duplicate-range": r0.Insert(1, r0[0]!.DeepClone()); break;
            case "from-after-to": SetPair(1, 6, 5); break;
            case "zero-from": SetPair(0, 0, 3); break;
            case "negative-from": SetPair(0, -4, 3); break;
            case "to-above-max": SetPair(2, 9, LineRanges.MaxLine + 1); break;
            case "to-huge": SetPair(2, 9, long.MaxValue); break;
            case "empty-ranges": first["ranges"] = new JsonArray(); break;
            case "missing-ranges": first.Remove("ranges"); break;
            case "ranges-object": first["ranges"] = new JsonObject(); break;
            case "ranges-string": first["ranges"] = "[[1,2]]"; break;
            case "ranges-null": first["ranges"] = null; break;
            case "pair-empty": r0[0] = new JsonArray(); break;
            case "pair-one": r0[0] = new JsonArray(1); break;
            case "pair-three": r0[0] = new JsonArray(1, 2, 3); break;
            case "pair-object": r0[0] = new JsonObject { ["from"] = 1, ["to"] = 2 }; break;
            case "from-string": SetPair(0, "1", 3); break;
            case "to-string": SetPair(0, 1, "3"); break;
            case "from-fraction": SetPair(0, 1.5, 3); break;
            case "from-bool": SetPair(0, true, 3); break;
            case "from-null": SetPair(0, null, 3); break;
            case "to-big-long": SetPair(0, 1, 4_294_967_299L); break;
            case "to-double-exponent": SetPair(0, 1, 3e12); break;
            case "duplicate-key-same-ranges": doc.Add(first.DeepClone()); break;
            case "duplicate-key-other-ranges": { JsonObject dup = first.DeepClone().AsObject(); dup["ranges"] = new JsonArray(new JsonArray(20, 21)); doc.Add(dup); break; }
            case "extra-member": first["note"] = "x"; break;
            case "path-number": first["path"] = 7; break;
            case "path-null": first["path"] = null; break;
            case "path-array": first["path"] = new JsonArray("a.cs"); break;
            case "path-empty": first["path"] = string.Empty; break;
            case "path-absolute": first["path"] = "/etc/passwd"; break;
            case "path-dotdot": first["path"] = "a/../../b.cs"; break;
            case "path-backslash": first["path"] = "a\\b.cs"; break;
            case "path-nul": first["path"] = "a\0b.cs"; break;
            case "side-number": first["side"] = 1; break;
            case "side-missing": first.Remove("side"); break;
            case "side-unknown": first["side"] = "both"; break;
            case "side-upper": first["side"] = "HEAD"; break;
            case "repo-without-sha": first["repo"] = "o/r"; break;
            case "sha-without-repo": first["sha"] = new string('a', 40); break;
            case "repo-upper": second["repo"] = "Other-Org/Other-Repo"; break;
            case "repo-number": second["repo"] = 5; break;
            case "repo-bad-shape": second["repo"] = "not-a-repo"; break;
            case "repo-dotdot": second["repo"] = "o/.."; break;
            case "sha-short": second["sha"] = new string('a', 39); break;
            case "sha-upper": second["sha"] = new string('A', 40); break;
            case "sha-non-hex": second["sha"] = new string('g', 40); break;
            case "sha-length-41": second["sha"] = new string('a', 41); break;
            case "sha-number": second["sha"] = 12345; break;
            case "base-with-repo": second["side"] = "base"; break;
            case "entry-null": doc[1] = null; break;
            case "entry-number": doc[1] = 7; break;
            case "entry-array": doc[1] = new JsonArray(); break;
            case "too-many-ranges-per-file": first["ranges"] = new JsonArray([.. Enumerable.Range(0, LineRanges.MaxRangesPerFile + 1).Select(i => (JsonNode)new JsonArray((i * 2) + 1, (i * 2) + 1))]); break;
            case "too-many-files": for (int i = 0; i < LineRanges.MaxFiles - 1; i++) { doc.Add(Entry($"extra{i}.cs", "head", null, null, [[1, 1]])); } break;
            case "too-many-total":
                doc.Clear();
                for (int f = 0; f < 11; f++)
                {
                    doc.Add(Entry($"t{f}.cs", "head", null, null, [.. Enumerable.Range(0, f == 10 ? 1 : LineRanges.MaxRangesPerFile).Select(i => new[] { (i * 2) + 1, (i * 2) + 1 })]));
                }

                break;
            default: throw new ArgumentOutOfRangeException(nameof(mutation), mutation, null);
        }
    }

    [Theory]
    [MemberData(nameof(Mutations))]
    public void Every_mutation_of_a_canonical_document_is_refused(string mutation)
    {
        Assert.True(ReviewedRanges.TryParse(Base(), out _, out string baseline), baseline);
        JsonNode doc = Base();
        if (mutation is "root-object")
        {
            doc = new JsonObject { ["x"] = 1 };
        }
        else if (mutation is "root-string")
        {
            doc = JsonValue.Create("[]")!;
        }
        else
        {
            Apply(mutation, (JsonArray)doc);
        }

        Assert.False(ReviewedRanges.TryParse(doc, out ReviewedRanges? result, out string error), $"{mutation} was accepted: {doc.ToJsonString()}");
        Assert.Null(result);
        Assert.NotEmpty(error);
        Assert.DoesNotContain("a.cs", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Random_mutations_of_random_canonical_documents_are_refused_and_never_throw()
    {
        // Break one random range list of a random canonical document in each way that makes it non-canonical, many times over.
        const int Seed = 20261221;
        var random = new Random(Seed);
        int attempted = 0;
        for (int i = 0; i < Iterations; i++)
        {
            string where = Where(Seed, i);
            JsonArray doc = RandomCanonicalDocument(random, out _);
            if (doc.Count == 0)
            {
                continue;
            }

            JsonObject entry = doc[random.Next(doc.Count)]!.AsObject();
            JsonArray ranges = entry["ranges"]!.AsArray();
            int at = random.Next(ranges.Count);
            int from = ranges[at]![0]!.GetValue<int>();
            int to = ranges[at]![1]!.GetValue<int>();
            switch (random.Next(7))
            {
                case 0 when ranges.Count > 1:
                    int j = random.Next(ranges.Count - 1);
                    (ranges[j], ranges[j + 1]) = (ranges[j + 1]!.DeepClone(), ranges[j]!.DeepClone());
                    break;
                case 1 when at > 0:
                    ranges[at] = new JsonArray(random.Next(2) == 0 ? ranges[at - 1]![1]!.GetValue<int>() : ranges[at - 1]![1]!.GetValue<int>() + 1, to);
                    break;
                case 2:
                    ranges.Insert(at, ranges[at]!.DeepClone());
                    break;
                case 3:
                    ranges[at] = new JsonArray(to + 1, from > 1 ? from : to);
                    if (to + 1 <= to)
                    {
                        continue;
                    }

                    break;
                case 4:
                    ranges[at] = new JsonArray(random.Next(2) == 0 ? 0 : from, random.Next(2) == 0 ? LineRanges.MaxLine + 1 : to);
                    if (ranges[at]![0]!.GetValue<int>() == from && ranges[at]![1]!.GetValue<int>() == to)
                    {
                        ranges[at] = new JsonArray(0, to);
                    }

                    break;
                case 5:
                    doc.Add(doc[random.Next(doc.Count)]!.DeepClone());
                    break;
                default:
                    entry["ranges"] = new JsonArray();
                    break;
            }

            attempted++;
            bool accepted = false;
            try
            {
                accepted = ReviewedRanges.TryParse(doc, out _, out _);
            }
            catch (Exception ex)
            {
                Assert.Fail($"{where}: {ex.GetType().Name} on {doc.ToJsonString()}");
            }

            Assert.False(accepted, $"{where}: accepted {doc.ToJsonString()}");
        }

        Assert.True(attempted > 1000, $"only {attempted} mutations applied");
    }

    [Fact]
    public void A_document_text_with_a_repeated_member_name_is_never_accepted()
    {
        // Duplicate JSON member names cannot be represented in the DOM. Whatever the runtime does, it must not
        // produce a document the reader accepts with a silently chosen value.
        const string Text = """[{"path":"a.cs","side":"head","path":"b.cs","ranges":[[1,2]]}]""";
        // JsonNode parses objects lazily: the reader must report it as invalid, not throw.
        bool accepted = ReviewedRanges.TryParse(JsonNode.Parse(Text), out _, out string error);

        Assert.False(accepted);
        Assert.NotEmpty(error);
    }
}
