using System.Text.Json;
using PrTooling.Core.Validation;
using PrTooling.Core.Validation.Schema;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// RA-4 for the evaluator's regex dialect: every schema pattern gives ajv 8's result on the committed
/// vectors (<c>schema-pattern-vectors.json</c>, checked with <c>check-pattern-vectors.cjs</c>), and the
/// translator gives ECMA <c>u</c>-mode semantics where .NET differs, or refuses the pattern.
/// </summary>
public sealed class EcmaPatternTests
{
    private static readonly Lazy<IReadOnlyList<PatternVector>> Vectors = new(LoadVectors);

    public static TheoryData<int> Indexes()
    {
        var data = new TheoryData<int>();
        for (int i = 0; i < Vectors.Value.Count; i++)
        {
            data.Add(i);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Indexes))]
    public void Each_schema_pattern_gives_the_ajv_result(int index)
    {
        PatternVector v = Vectors.Value[index];

        Assert.True(v.Valid == EcmaPattern.Translate(v.Pattern).IsMatch(v.Input), $"{v.Location} {JsonSerializer.Serialize(v.Input)}: expected {v.Valid}");
    }

    [Fact]
    public void Vectors_cover_every_pattern_in_both_schemas()
    {
        var expected = new HashSet<(string, string, string)>();
        foreach ((string id, string file) in new[] { (DocumentStages.PrStorySchemaId, "prstory.v1.schema.json"), (DocumentStages.ReviewStateSchemaId, "reviewstate.v1.schema.json") })
        {
            using JsonDocument schema = JsonDocument.Parse(TestRepo.ReadSchemaBytes(file));
            CollectPatterns(id, schema.RootElement, string.Empty, expected);
        }

        // The recorded pattern must still be the schema's, so a schema edit without new vectors fails here.
        var covered = Vectors.Value.Select(v => (v.Schema, v.Location, v.Pattern)).ToHashSet();
        Assert.Equal(14, expected.Count);
        Assert.Subset(covered, expected);
        Assert.Subset(expected, covered);
    }

    [Fact]
    public void Vectors_include_the_trailing_lf_and_line_separator_cases_for_every_pattern()
    {
        // Elrond's "a\n" vectors and the PS-R1 U+2028 vectors, for each pattern.
        foreach (IGrouping<string, PatternVector> group in Vectors.Value.GroupBy(v => v.Schema + v.Location))
        {
            Assert.Contains(group, v => v.Input.EndsWith('\n') && v.Input.Length > 1 && !v.Valid);
            Assert.Contains(group, v => v.Input.Contains('\u2028', StringComparison.Ordinal));
            Assert.Contains(group, v => v.Valid);
        }
    }

    [Theory]
    [InlineData("^a$", "a", true)]
    [InlineData("^a$", "a\n", false)]
    [InlineData("a$", "a\nb", false)]
    [InlineData("^.$", "\u2028", false)]
    [InlineData("^.$", "\u2029", false)]
    [InlineData("^.$", "\n", false)]
    [InlineData("^.$", "\r", false)]
    [InlineData("^.$", "\u0085", true)]
    [InlineData("^.$", "\U0001F600", true)]
    [InlineData("^..$", "\U0001F600", false)]
    [InlineData("^[^x]$", "\U0001F600", true)]
    [InlineData("^[^x]{2}$", "\U0001F600\U0001F600", true)]
    [InlineData("^[^x]{2}$", "\U0001F600", false)]
    [InlineData("^[^x]+[^y]$", "\U0001F600", false)]
    [InlineData("^\\s$", "\uFEFF", true)]
    [InlineData("^\\s$", "\u0085", false)]
    [InlineData("^\\s$", "\u00A0", true)]
    [InlineData("^\\S$", "\u0085", true)]
    [InlineData("^[\\s\\S]$", "\U0001F600", true)]
    [InlineData("^\\d$", "\u0661", false)]
    [InlineData("^\\w$", "\u00E9", false)]
    [InlineData("^\\W$", "\u00E9", true)]
    [InlineData("^(?:ab|cd)+$", "abcd", true)]
    [InlineData("^(ab|cd)?$", "", true)]
    [InlineData("^(?!x)[a-z]$", "x", false)]
    [InlineData("^(?=a)[a-z]$", "a", true)]
    [InlineData("^a{2,3}$", "aaaa", false)]
    [InlineData("^a{2,}$", "aaaa", true)]
    [InlineData("^a{2}?$", "aa", true)]
    [InlineData("^\\u0041\\x42\\u{43}$", "ABC", true)]
    [InlineData("^[\\-a]$", "-", true)]
    [InlineData("^[a-]$", "-", true)]
    [InlineData("^[\\b]$", "\b", true)]
    [InlineData("^\\/\\.\\*$", "/.*", true)]
    [InlineData("^\\0$", "\0", true)]
    [InlineData("^[^]$", "a", true)]
    [InlineData("^[]$", "a", false)]
    [InlineData("b", "abc", true)]
    public void Translation_has_ecma_u_mode_semantics(string pattern, string input, bool matches)
    {
        Assert.Equal(matches, EcmaPattern.Translate(pattern).IsMatch(input));
    }

    [Theory]
    [InlineData("\\b")]
    [InlineData("\\B")]
    [InlineData("(a)\\1")]
    [InlineData("(?<n>a)")]
    [InlineData("(?<=a)b")]
    [InlineData("(?<!a)b")]
    [InlineData("\\p{L}")]
    [InlineData("\\cA")]
    [InlineData("\\k<n>")]
    [InlineData("\\e")]
    [InlineData("(?=a)*")]
    [InlineData("(?!a){2}")]
    [InlineData("a**")]
    [InlineData("{")]
    [InlineData("}")]
    [InlineData("]")]
    [InlineData("a{2,1}")]
    [InlineData("a{,1}")]
    [InlineData("(a")]
    [InlineData("a)")]
    [InlineData("[a")]
    [InlineData("[z-a]")]
    [InlineData("[\\s-a]")]
    [InlineData("[a-\\d]")]
    [InlineData("\\u{1F600}")]
    [InlineData("\\uD83D\\uDE00")]
    [InlineData("[\\uD800-\\uDBFF]")]
    [InlineData("[\\u{10000}-\\u{10FFFF}]")]
    [InlineData("\\u{110000}")]
    [InlineData("\\x4")]
    [InlineData("\\00")]
    [InlineData("a\\")]
    [InlineData("*a")]
    public void Unsupported_or_invalid_patterns_are_refused(string pattern)
    {
        Assert.Throws<SchemaLoadException>(() => EcmaPattern.Translate(pattern));
    }

    [Fact]
    public void Dollar_is_translated_to_end_of_input()
    {
        Assert.EndsWith(@"\z", EcmaPattern.Translate("^a$").DotnetPattern, StringComparison.Ordinal);
    }

    [Fact]
    public void Supplementary_code_points_fold_to_one_unit()
    {
        // A Fact, not InlineData: theory data with unpaired surrogates does not survive serialisation.
        (string Input, string Folded)[] rows =
        [
            ("abc", "abc"),
            ("a\U0001F600b", "a\ud800b"),
            ("\U0001F600\U0001F600", "\ud800\ud800"),
            ("\ud800", "\ud800"),
            ("\udc00\ud800", "\udc00\ud800"),
            ("a\ud83d", "a\ud83d"),
        ];
        Assert.All(rows, r => Assert.Equal(r.Folded, EcmaPattern.FoldSupplementary(r.Input)));
    }

    [Fact]
    public void An_unpaired_surrogate_is_one_code_point()
    {
        Assert.True(EcmaPattern.Translate("^[^x]$").IsMatch("\ud800"));
        Assert.True(EcmaPattern.Translate("^.$").IsMatch("\udc00"));
        Assert.False(EcmaPattern.Translate("^[a-z]$").IsMatch("\ud800"));
        Assert.False(EcmaPattern.Translate("^..$").IsMatch("\ud83d\ude00"));
    }

    private static void CollectPatterns(string id, JsonElement element, string pointer, HashSet<(string, string, string)> found)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty p in element.EnumerateObject())
            {
                if (p.Name == "pattern" && p.Value.ValueKind == JsonValueKind.String)
                {
                    found.Add((id, pointer, p.Value.GetString()!));
                }

                CollectPatterns(id, p.Value, pointer + "/" + SchemaSet.Escape(p.Name), found);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (JsonElement item in element.EnumerateArray())
            {
                CollectPatterns(id, item, pointer + "/" + i++, found);
            }
        }
    }

    private static List<PatternVector> LoadVectors()
    {
        string file = Path.Combine(TestRepo.Root, "tests", "PrTooling.Core.Tests", "Validation", "schema-pattern-vectors.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(file));
        var vectors = new List<PatternVector>();
        foreach (JsonElement p in doc.RootElement.GetProperty("patterns").EnumerateArray())
        {
            string schema = p.GetProperty("schema").GetString()!;
            string location = p.GetProperty("location").GetString()!;
            string pattern = p.GetProperty("pattern").GetString()!;
            foreach (JsonElement v in p.GetProperty("vectors").EnumerateArray())
            {
                // Fail closed on an entry that has neither form.
                string input = v.TryGetProperty("units", out JsonElement units)
                    ? new string(units.EnumerateArray().Select(u => (char)u.GetUInt16()).ToArray())
                    : v.GetProperty("input").GetString()!;
                vectors.Add(new PatternVector(schema, location, pattern, input, v.GetProperty("valid").GetBoolean()));
            }
        }

        Assert.True(vectors.Count > 300);
        return vectors;
    }

    private sealed record PatternVector(string Schema, string Location, string Pattern, string Input, bool Valid);
}
