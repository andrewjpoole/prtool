using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Model;

/// <summary>
/// RA-4 for schema <c>$defs/path</c>. The committed vectors (<c>path-pattern-vectors.json</c>) carry
/// the ECMA-262 result for each input, checked with ajv 8 (unicodeRegExp on and off) and RegExp in u
/// and non-u modes. Every Core consumer of the rule must give the same result: RepoPath, the diff
/// parser (which calls RepoPath), and a .NET copy of the schema pattern anchored with <c>\z</c>.
/// </summary>
public sealed class PathPatternVectorTests
{
    private static readonly Lazy<IReadOnlyList<(string Input, bool Valid, string Note)>> Vectors = new(Load);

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
    public void Every_consumer_of_the_path_rule_gives_the_ecma_result(int index) => Validator.CaseChecks.RunAll(
        $"vector #{index} ({Vectors.Value[index].Note})",
        ("RepoPath", () => RepoPathGivesTheEcmaResult(index)),
        ("dotnet copy anchored with \\z", () => DotnetCopyGivesTheEcmaResult(index)),
        ("diff parser", () => DiffParserGivesTheEcmaResult(index)));

    private static void RepoPathGivesTheEcmaResult(int index)
    {
        (string input, bool valid, string note) = Vectors.Value[index];

        Assert.True(valid == RepoPath.IsValid(input), $"{note}: expected {valid}");
    }

    private static void DotnetCopyGivesTheEcmaResult(int index)
    {
        (string input, bool valid, string note) = Vectors.Value[index];

        Assert.True(valid == DotnetPort().IsMatch(input), $"{note}: expected {valid}");
    }

    private static void DiffParserGivesTheEcmaResult(int index)
    {
        // WI-04 (iii): the parser's path rule is RepoPath. Each vector is written C-quoted, as git
        // writes a path with special characters, on a mode-change entry that is otherwise valid.
        (string input, bool valid, string note) = Vectors.Value[index];
        string quoted = Quote(input);
        string diff = $"diff --git \"a/{quoted}\" \"b/{quoted}\"\nold mode 100644\nnew mode 100755\n";

        DiffParseResult result = DiffParser.Parse(Encoding.UTF8.GetBytes(diff));

        Assert.True(valid == result.Succeeded, $"{note}: expected {valid}");
        if (valid)
        {
            Assert.Equal(input, Assert.Single(result.Diff!.Files).NewPath);
        }
        else
        {
            Assert.Equal((DiffParser.ErrorCode, 1), (result.Errors[0].Code, result.Errors[0].DiffLineNumber));
        }
    }

    [Fact]
    public void A_dotnet_copy_ending_in_dollar_accepts_a_trailing_lf_so_the_copy_must_end_with_z()
    {
        // Elrond (PS re-review A1): .NET '$' also matches before a final LF; ECMA's does not.
        var dollar = new Regex(SchemaPattern(), RegexOptions.CultureInvariant);
        string[] trailingLf = [.. Vectors.Value.Where(v => !v.Valid && dollar.IsMatch(v.Input)).Select(v => v.Input)];

        Assert.Equal(["a\n", "a/b\n"], trailingLf);
        Assert.All(trailingLf, v => Assert.DoesNotMatch(DotnetPort(), v));
    }

    [Fact]
    public void Vectors_cover_each_clause_and_each_known_engine_divergence()
    {
        // RA-2: one reject vector per clause of the pattern, plus the PS-R1 (U+2028/U+2029) and
        // trailing-LF vectors where engines are known to differ.
        HashSet<string> rejected = [.. Vectors.Value.Where(v => !v.Valid).Select(v => v.Input)];
        string[] required =
        [
            "", "/a", "a/", "a//b", ".", "..", "a/./b", "a/../b", "a\\b", "a\u0000b", "a\u001f", "a\u007f",
            "a\n", "a/\n", ".\n", "a/..\n", "a\u2028/", "a\u2028//b", "a\u2028/..", "a\u2029/./b",
        ];
        Assert.All(required, r => Assert.Contains(r, rejected));

        HashSet<string> accepted = [.. Vectors.Value.Where(v => v.Valid).Select(v => v.Input)];
        Assert.All(["a\u2028b", "\u2028", "a b", "..a", "a/.b", "x\u0080"], a => Assert.Contains(a, accepted));
    }

    private static string SchemaPattern()
    {
        using JsonDocument schema = JsonDocument.Parse(TestRepo.ReadSchemaBytes("prstory.v1.schema.json"));
        return schema.RootElement.GetProperty("$defs").GetProperty("path").GetProperty("pattern").GetString()!;
    }

    private static Regex DotnetPort()
    {
        // RA-4: a .NET copy of a schema regex ends with \z, never '$'.
        string pattern = SchemaPattern();
        Assert.EndsWith("+$", pattern, StringComparison.Ordinal);
        return new Regex(pattern[..^1] + @"\z", RegexOptions.CultureInvariant);
    }

    private static List<(string, bool, string)> Load()
    {
        string file = Path.Combine(TestRepo.Root, "tests", "PrTooling.Core.Tests", "Model", "path-pattern-vectors.json");
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(file));
        var vectors = new List<(string, bool, string)>();
        foreach (JsonElement v in doc.RootElement.GetProperty("vectors").EnumerateArray())
        {
            vectors.Add((v.GetProperty("input").GetString()!, v.GetProperty("valid").GetBoolean(), v.GetProperty("note").GetString()!));
        }

        Assert.NotEmpty(vectors);
        return vectors;
    }

    // git's C-style quoting: '"' and '\' escaped, control characters as named or octal escapes, every
    // other character as literal UTF-8.
    private static string Quote(string path)
    {
        var sb = new StringBuilder();
        foreach (char c in path)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append(@"\\");
                    break;
                case '\t':
                    sb.Append(@"\t");
                    break;
                case '\n':
                    sb.Append(@"\n");
                    break;
                case < ' ' or '\u007f':
                    sb.Append('\\').Append(Convert.ToString(c, 8).PadLeft(3, '0'));
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }

        return sb.ToString();
    }
}
