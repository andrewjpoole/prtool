using System.Text;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// WI-10, README §1 and §9.2 (duplicate member names are INV-SCHEMA; a root with two or more schemaVersion members
/// never reports INV-VER-1). The duplicate-member cases only test anything while their raw bytes still hold the
/// duplicate, and a JSON tool that reformats a case drops it silently. These tests tie each case name to its bytes:
/// a "-duplicate-member-" case has exactly the duplicate its name says, and no other case has any.
/// </summary>
public sealed class DuplicateMemberCorpusTests
{
    private const string Marker = "-duplicate-member-";

    public static TheoryData<string> CaseNames => new(ValidatorCorpus.CaseNames);

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Duplicate_members_appear_exactly_where_the_case_name_says(string name)
    {
        ValidatorCase c = ValidatorCorpus.Load(name);
        if (c.Malformed)
        {
            // A malformed document cannot be tokenised to the end, so it cannot be scanned; it must not claim a duplicate.
            Assert.DoesNotContain(Marker, name, StringComparison.Ordinal);
            return;
        }

        IReadOnlyList<DuplicateMember> duplicates = DuplicateMemberScanner.Scan(File.ReadAllBytes(c.DocumentPath));

        if (!name.Contains(Marker, StringComparison.Ordinal))
        {
            Assert.Empty(duplicates);
            return;
        }

        DuplicateMember duplicate = Assert.Single(duplicates);
        string variant = name[(name.IndexOf(Marker, StringComparison.Ordinal) + Marker.Length)..];

        // README 9.2 stage 2: a duplicate other than a repeated root schemaVersion is a stage-2 fault, so at an
        // unsupported version stage 1 reports INV-VER-1 and stops (ver-1-duplicate-member-nested-newer-version).
        if (name.StartsWith("ver-1-", StringComparison.Ordinal))
        {
            Assert.Equal("nested-newer-version", variant);
            Assert.NotEqual(string.Empty, duplicate.ObjectPointer);
            Assert.Equal([new ExpectedViolation("INV-VER-1", "/schemaVersion")], c.ExpectedViolations);
            Assert.Contains("\"schemaVersion\": \"2.0\"", File.ReadAllText(c.DocumentPath), StringComparison.Ordinal);
            return;
        }

        Assert.Equal([new ExpectedViolation("INV-SCHEMA", null)], c.ExpectedViolations);
        if (variant.StartsWith("root-version-", StringComparison.Ordinal))
        {
            Assert.Equal((string.Empty, "schemaVersion"), (duplicate.ObjectPointer, duplicate.Name));
            Assert.False(duplicate.FirstNameEscaped);
            AssertRootVersionVariant(variant["root-version-".Length..], duplicate);
        }
        else if (variant == "root-non-version")
        {
            Assert.Equal(string.Empty, duplicate.ObjectPointer);
            Assert.NotEqual("schemaVersion", duplicate.Name);
        }
        else
        {
            Assert.Equal("nested", variant);
            Assert.NotEqual(string.Empty, duplicate.ObjectPointer);
        }
    }

    [Fact]
    public void Root_version_cases_cover_every_ordering_for_both_documents()
    {
        // RA-2: one case per variant. Repeated "1.0" (duplicate detection fires on a supported version), repeated
        // "2.0" (every reading sees 2.0, so only a stage 1 that is silent for any duplicate passes), "2.0" first
        // (first-wins sees 2.0), "1.0" then "2.0" (last-wins sees 2.0), and an escaped second name.
        string[] variants = ["repeated", "repeated-newer", "newer-first", "newer-last", "escaped-name"];
        foreach (string prefix in new[] { "schema", "rs-schema" })
        {
            foreach (string variant in variants)
            {
                Assert.Contains($"{prefix}{Marker}root-version-{variant}", ValidatorCorpus.CaseNames);
            }

            Assert.Contains($"{prefix}{Marker}root-non-version", ValidatorCorpus.CaseNames);
            Assert.Contains($"{prefix}{Marker}nested", ValidatorCorpus.CaseNames);
        }
    }

    [Fact]
    public void Scanner_finds_root_nested_and_escaped_duplicates()
    {
        Assert.Equal([(string.Empty, "a")], Locate("""{"a":1,"a":1}"""));
        Assert.Equal([("/x/1", "b")], Locate("""{"x":[{"b":1},{"b":1,"b":2}]}"""));
        Assert.Equal([("/x/1", "b")], Locate("""{"x":[1,{"b":1,"b":1}]}"""));
        Assert.Equal([(string.Empty, "schemaVersion")], Locate("""{"schemaVersion":"1.0","schemaVersion":"2.0"}"""));
        Assert.Equal([("/a~1b", "c")], Locate("""{"a/b":{"c":[1,{"d":0}],"c":0}}"""));
    }

    [Fact]
    public void Scanner_reports_both_values_and_whether_each_name_was_escaped()
    {
        Assert.Equal(
            [new DuplicateMember(string.Empty, "schemaVersion", false, "1.0", true, "2.0")],
            Scan("""{"schemaVersion":"1.0","schema\u0056ersion":"2.0"}"""));
        Assert.Equal(
            [new DuplicateMember(string.Empty, "a", true, "x\"y", false, "1.5")],
            Scan("""{"\u0061":"x\"y","a":1.5}"""));
        Assert.Equal(
            [new DuplicateMember(string.Empty, "a", false, null, false, "true"), new DuplicateMember(string.Empty, "a", false, null, false, null)],
            Scan("""{"a":{"b":1},"a":true,"a":[]}"""));
    }

    [Fact]
    public void Scanner_tolerates_unpaired_surrogate_escapes()
    {
        // These documents are well formed (README 9.2 stage 2); GetString cannot decode them.
        Assert.Empty(Scan("""{"a":"\ud800","b":"\udc00\ud800"}"""));
        Assert.Equal([(string.Empty, "a")], Locate("""{"a":"\ud800","a":1}"""));
    }

    [Fact]
    public void Scanner_ignores_the_same_name_in_different_objects()
    {
        Assert.Empty(Scan("""{"a":{"a":1},"b":[{"a":1},{"a":1}],"c":{"a":{"a":1}}}"""));
        Assert.Empty(Scan("""{"a":1,"A":1}"""));
    }

    // Each variant is defined by its values and name spelling, not only by where the duplicate is (V10-R2).
    // A supported version has MAJOR 1 (README 9.2 VER-1); "2.0" is the corpus's unsupported value.
    private static void AssertRootVersionVariant(string variant, DuplicateMember duplicate)
    {
        (string? First, string? Second, bool SecondEscaped) expected = variant switch
        {
            "repeated" => ("1.0", "1.0", false),
            "repeated-newer" => ("2.0", "2.0", false),
            "newer-first" => ("2.0", "1.0", false),
            "newer-last" => ("1.0", "2.0", false),
            "escaped-name" => ("1.0", "2.0", true),
            _ => throw new InvalidOperationException($"Unknown root-version variant '{variant}'."),
        };

        Assert.Equal(expected, (duplicate.FirstValue, duplicate.SecondValue, duplicate.SecondNameEscaped));
    }

    private static IReadOnlyList<DuplicateMember> Scan(string json) => DuplicateMemberScanner.Scan(Encoding.UTF8.GetBytes(json));

    private static (string, string)[] Locate(string json) => [.. Scan(json).Select(d => (d.ObjectPointer, d.Name))];
}
