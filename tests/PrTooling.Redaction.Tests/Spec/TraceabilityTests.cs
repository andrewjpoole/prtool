using System.Reflection;
using System.Text.RegularExpressions;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>One row of the Spec/TRACEABILITY.md case table.</summary>
internal sealed record TraceabilityRow(int Case, string Clause, string Status, IReadOnlyList<(string Class, string Method)> Tests, int SourceLine);

/// <summary>
/// Parses the case table in Spec/TRACEABILITY.md. Fail closed (retro RA-3): every line between the
/// "## Case table" heading and the next heading is the header, the separator, a row or blank. Anything
/// else, an unknown status or a malformed test reference is a <see cref="FormatException"/>.
/// </summary>
internal static partial class TraceabilityTable
{
    public const string PendingWiR2 = "pending-WI-R2";
    public const string OracleWiR3b = "oracle-WI-R3b";
    public const string NoTests = "none (WI-R3b)";

    public static IReadOnlySet<string> Statuses { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "implemented", "gap-filled", PendingWiR2, OracleWiR3b, "skipped-WI-08", "skipped-WI-09",
    };

    private const string Header = "| Case | Clause | Status | Tests |";
    private const string Separator = "|---|---|---|---|";

    [GeneratedRegex(@"^`([A-Za-z][A-Za-z0-9_]*)\.([A-Za-z][A-Za-z0-9_]*)`$")]
    private static partial Regex TestReference();

    [GeneratedRegex(@"^[1-9][0-9]*$")]
    private static partial Regex CaseNumber();

    public static IReadOnlyList<TraceabilityRow> Parse(string markdown)
    {
        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int start = Array.IndexOf(lines, "## Case table");
        if (start < 0)
        {
            throw new FormatException("no '## Case table' heading");
        }

        var rows = new List<TraceabilityRow>();
        int state = 0; // 0: expect header, 1: expect separator, 2: rows
        for (int i = start + 1; i < lines.Length && !lines[i].StartsWith('#'); i++)
        {
            string line = lines[i];
            int n = i + 1;
            if (line.Length == 0)
            {
                continue;
            }

            switch (state)
            {
                case 0 when line == Header:
                    state = 1;
                    continue;
                case 1 when line == Separator:
                    state = 2;
                    continue;
                case 2:
                    rows.Add(ParseRow(line, n));
                    continue;
                default:
                    throw new FormatException($"line {n}: expected the case table {(state == 0 ? "header" : "separator")}");
            }
        }

        if (state != 2 || rows.Count == 0)
        {
            throw new FormatException("the case table has no rows");
        }

        return rows;
    }

    private static TraceabilityRow ParseRow(string line, int n)
    {
        if (!line.StartsWith("| ", StringComparison.Ordinal) || !line.EndsWith(" |", StringComparison.Ordinal))
        {
            throw new FormatException($"line {n}: not a table row");
        }

        string[] cells = line[2..^2].Split(" | ");
        if (cells.Length != 4)
        {
            throw new FormatException($"line {n}: expected 4 cells, found {cells.Length}");
        }

        if (!CaseNumber().IsMatch(cells[0]))
        {
            throw new FormatException($"line {n}: case '{cells[0]}' is not a case number");
        }

        if (cells[1].Trim().Length == 0)
        {
            throw new FormatException($"line {n}: empty clause");
        }

        if (!Statuses.Contains(cells[2]))
        {
            throw new FormatException($"line {n}: unknown status '{cells[2]}'");
        }

        var tests = new List<(string, string)>();
        if (cells[3] != NoTests)
        {
            foreach (string reference in cells[3].Split("<br>"))
            {
                Match m = TestReference().Match(reference);
                if (!m.Success)
                {
                    throw new FormatException($"line {n}: '{reference}' is not a `Class.Method` test reference");
                }

                tests.Add((m.Groups[1].Value, m.Groups[2].Value));
            }
        }

        return new TraceabilityRow(int.Parse(cells[0], System.Globalization.CultureInfo.InvariantCulture), cells[1], cells[2], tests, n);
    }
}

/// <summary>
/// Enforces Spec/TRACEABILITY.md against redaction-spec §8 and the test sources (WI-R3a): every §8
/// case has exactly one row, and every row's tests exist and match its status.
/// </summary>
public sealed partial class TraceabilityTests
{
    /// <summary>The §8 cases that need WI-R2 detectors (design review c31282c6, "CONTRACT: REDACTION CATEGORIES"); WI-R3b writes them.</summary>
    private static readonly int[] WiR2Cases = [7, 10, 11, 12, 13, 18, 20, 21, 22, 23, 24, 25, 26, 27, 28, 35];

    /// <summary>The cases still pending a WI-R2 detector: none since WI-R3b.</summary>
    private static readonly int[] PendingCases = [];

    private static readonly Assembly ThisAssembly = typeof(TraceabilityTests).Assembly;

    [GeneratedRegex(@"^([0-9]+)\. ", RegexOptions.Multiline)]
    private static partial Regex NumberedCase();

    private static string RepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir.FullName;
    }

    /// <summary>The numbered cases of redaction-spec §8: from the "## 8." heading to the next "## " heading.</summary>
    internal static int[] SpecCases(string spec)
    {
        int start = spec.IndexOf("\n## 8. ", StringComparison.Ordinal);
        if (start < 0)
        {
            throw new FormatException("redaction-spec has no '## 8.' section");
        }

        int end = spec.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        string section = end < 0 ? spec[start..] : spec[start..end];
        return NumberedCase().Matches(section).Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    }

    private static IReadOnlyList<TraceabilityRow> Rows() =>
        TraceabilityTable.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "tests/PrTooling.Redaction.Tests/Spec/TRACEABILITY.md")));

    private static int[] Cases() => SpecCases(File.ReadAllText(Path.Combine(RepoRoot(), "docs/security/redaction-spec.md")));

    /// <summary>Test methods ([Fact] or [Theory]) of this assembly, by declaring class name.</summary>
    private static ILookup<string, MethodInfo> LocalTests() =>
        ThisAssembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<FactAttribute>() is not null)
            .ToLookup(m => m.DeclaringType!.Name, StringComparer.Ordinal);

    /// <summary>True when a test source file outside this project declares the class and a public test method of that name.</summary>
    private static bool ExistsInOtherTestProject(string className, string method)
    {
        string tests = Path.Combine(RepoRoot(), "tests");
        var declaresClass = new Regex(@"\bclass " + Regex.Escape(className) + @"\b");
        var declaresMethod = new Regex(@"\[(Fact|Theory)\b[\s\S]{0,400}?public (void|async Task) " + Regex.Escape(method) + @"\(");
        return Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}PrTooling.Redaction.Tests{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .Any(text => declaresClass.IsMatch(text) && declaresMethod.IsMatch(text));
    }

    private static bool IsSpecTest(MethodInfo m) => m.DeclaringType!.Namespace == typeof(TraceabilityTests).Namespace;

    [Fact]
    public void Spec_section_8_numbers_its_cases_1_to_n_and_has_at_least_40()
    {
        // Guards the case parser so the coverage check below cannot pass vacuously.
        int[] cases = Cases();

        Assert.True(cases.Length >= 40, $"parsed {cases.Length} §8 cases");
        Assert.Equal(Enumerable.Range(1, cases.Length), cases);
    }

    [Fact]
    public void Every_section_8_case_has_exactly_one_row_and_every_row_is_a_case()
    {
        int[] rowCases = Rows().Select(r => r.Case).ToArray();
        int[] specCases = Cases();

        Assert.Equal(rowCases.Distinct().Count(), rowCases.Length);
        int[] missing = specCases.Except(rowCases).ToArray();
        int[] extra = rowCases.Except(specCases).ToArray();
        Assert.True(missing.Length == 0, $"§8 cases with no row in Spec/TRACEABILITY.md: {string.Join(", ", missing)}");
        Assert.True(extra.Length == 0, $"rows for cases that §8 does not have: {string.Join(", ", extra)}");
    }

    [Fact]
    public void Pending_rows_are_exactly_the_pending_cases_and_list_no_tests()
    {
        IReadOnlyList<TraceabilityRow> rows = Rows();

        Assert.Equal(PendingCases, rows.Where(r => r.Status == TraceabilityTable.PendingWiR2).Select(r => r.Case).Order());
        Assert.All(rows, r => Assert.True((r.Status == TraceabilityTable.PendingWiR2) == (r.Tests.Count == 0), $"case {r.Case}: only pending rows may list no tests"));
    }

    [Fact]
    public void Wi_r3b_oracle_rows_are_exactly_the_wi_r2_cases()
    {
        Assert.Equal(WiR2Cases, Rows().Where(r => r.Status == TraceabilityTable.OracleWiR3b).Select(r => r.Case).Order());
    }

    [Fact]
    public void Every_test_reference_resolves_to_a_test_method()
    {
        ILookup<string, MethodInfo> local = LocalTests();

        var unresolved = Rows()
            .SelectMany(r => r.Tests.Select(t => (r.Case, t.Class, t.Method)))
            .Where(t => !local[t.Class].Any(m => m.Name == t.Method) && !ExistsInOtherTestProject(t.Class, t.Method))
            .Select(t => $"case {t.Case}: {t.Class}.{t.Method}")
            .ToArray();

        Assert.True(unresolved.Length == 0, $"unresolved test references: {string.Join("; ", unresolved)}");
    }

    [Fact]
    public void Status_matches_where_the_tests_live_and_whether_they_are_skipped()
    {
        ILookup<string, MethodInfo> local = LocalTests();
        foreach (TraceabilityRow row in Rows().Where(r => r.Tests.Count > 0))
        {
            MethodInfo[] methods = row.Tests.SelectMany(t => local[t.Class].Where(m => m.Name == t.Method)).ToArray();
            string?[] skips = methods.Select(m => m.GetCustomAttribute<FactAttribute>()!.Skip).ToArray();

            switch (row.Status)
            {
                case "implemented":
                    Assert.False(methods.Any(IsSpecTest), $"case {row.Case}: an implemented row lists a WI-R3a test; use gap-filled");
                    Assert.All(skips, s => Assert.Null(s));
                    break;
                case TraceabilityTable.OracleWiR3b:
                    Assert.True(methods.Length == row.Tests.Count && methods.All(IsSpecTest), $"case {row.Case}: an oracle-WI-R3b row lists only Spec/ tests (RA-6)");
                    Assert.All(skips, s => Assert.Null(s));
                    break;
                case "gap-filled":
                    Assert.True(methods.Any(IsSpecTest), $"case {row.Case}: a gap-filled row must list a Spec/ test");
                    Assert.True(methods.Any(m => !IsSpecTest(m)), $"case {row.Case}: a gap-filled row must list the WI-R1 tests it extends");
                    Assert.All(skips, s => Assert.Null(s));
                    break;
                default:
                    string wi = row.Status["skipped-".Length..];
                    Assert.True(skips.Any(s => s is not null && s.Contains(wi, StringComparison.Ordinal)), $"case {row.Case}: no listed test is skipped for {wi}");
                    Assert.All(skips, s => Assert.True(s is null || s.Contains(wi, StringComparison.Ordinal), $"case {row.Case}: a skip names another WI"));
                    break;
            }
        }
    }

    [Fact]
    public void Every_spec_test_is_listed_in_a_row()
    {
        HashSet<(string, string)> listed = Rows().SelectMany(r => r.Tests).ToHashSet();

        string[] orphans = LocalTests().SelectMany(g => g)
            .Where(m => IsSpecTest(m) && m.DeclaringType != typeof(TraceabilityTests))
            .Where(m => !listed.Contains((m.DeclaringType!.Name, m.Name)))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToArray();

        Assert.True(orphans.Length == 0, $"Spec/ tests no TRACEABILITY.md row lists: {string.Join("; ", orphans)}");
    }

    // ---- parser self-tests (RA-3: an unrecognised input must be refused) ----

    private const string Valid = "## Case table\n\n| Case | Clause | Status | Tests |\n|---|---|---|---|\n| 1 | a clause | implemented | `A.B`<br>`C.D` |\n| 2 | b | pending-WI-R2 | none (WI-R3b) |\n\n## Next\nfree text";

    [Fact]
    public void Parser_reads_a_valid_table()
    {
        IReadOnlyList<TraceabilityRow> rows = TraceabilityTable.Parse(Valid);

        Assert.Equal([1, 2], rows.Select(r => r.Case));
        Assert.Equal([("A", "B"), ("C", "D")], rows[0].Tests);
        Assert.Empty(rows[1].Tests);
    }

    [Theory]
    [InlineData("| 1 | a clause | implemented | `A.B`<br>`C.D` |", "free text in the table")]
    [InlineData("| 2 | b | pending-WI-R2 | none (WI-R3b) |", "| 2 | b | pending | none (WI-R3b) |")]
    [InlineData("| 2 | b | pending-WI-R2 | none (WI-R3b) |", "| 2 | b | implemented | A.B |")]
    [InlineData("| 2 | b | pending-WI-R2 | none (WI-R3b) |", "| 2 | b | implemented | `A.B`, `C.D` |")]
    [InlineData("| 2 | b | pending-WI-R2 | none (WI-R3b) |", "| 2 | b | implemented |")]
    [InlineData("| 2 | b | pending-WI-R2 | none (WI-R3b) |", "| 02 | b | pending-WI-R2 | none (WI-R3b) |")]
    [InlineData("| 2 | b | pending-WI-R2 | none (WI-R3b) |", "| 2 |  | pending-WI-R2 | none (WI-R3b) |")]
    [InlineData("|---|---|---|---|", "|---|---|---|")]
    [InlineData("| Case | Clause | Status | Tests |", "| Case | Status | Tests |")]
    [InlineData("## Case table", "## Cases")]
    public void Parser_refuses_an_unrecognised_line(string original, string replacement) =>
        Assert.Throws<FormatException>(() => TraceabilityTable.Parse(Valid.Replace(original, replacement, StringComparison.Ordinal)));

    [Fact]
    public void Parser_refuses_a_table_with_no_rows() =>
        Assert.Throws<FormatException>(() => TraceabilityTable.Parse("## Case table\n| Case | Clause | Status | Tests |\n|---|---|---|---|\n"));

    [Fact]
    public void Case_parser_reads_only_section_8()
    {
        string spec = "## 7. Other\n\n1. not a case\n\n## 8. Tests (Samwise)\n\n1. first\n2. second\n\n## 9. After\n\n3. not a case";

        Assert.Equal([1, 2], SpecCases(spec));
        Assert.Throws<FormatException>(() => SpecCases("## 7. Only\n1. x"));
    }
}
