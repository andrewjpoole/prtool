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
        IReadOnlyList<DuplicateMember> duplicates = DuplicateMemberScanner.Scan(File.ReadAllBytes(c.DocumentPath));

        if (!name.Contains(Marker, StringComparison.Ordinal))
        {
            Assert.Empty(duplicates);
            return;
        }

        DuplicateMember duplicate = Assert.Single(duplicates);
        Assert.Equal([new ExpectedViolation("INV-SCHEMA", null)], c.ExpectedViolations);

        string variant = name[(name.IndexOf(Marker, StringComparison.Ordinal) + Marker.Length)..];
        if (variant.StartsWith("root-version-", StringComparison.Ordinal))
        {
            Assert.Equal(new DuplicateMember(string.Empty, "schemaVersion"), duplicate);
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
        // RA-2: one case per variant. Repeated "1.0" (a naive reader sees a valid document), "2.0" first
        // (first-wins sees 2.0), "1.0" then "2.0" (last-wins sees 2.0), and an escaped second name.
        string[] variants = ["repeated", "newer-first", "newer-last", "escaped-name"];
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
        Assert.Equal([new DuplicateMember(string.Empty, "a")], Scan("""{"a":1,"a":1}"""));
        Assert.Equal([new DuplicateMember("/x/1", "b")], Scan("""{"x":[{"b":1},{"b":1,"b":2}]}"""));
        Assert.Equal([new DuplicateMember(string.Empty, "schemaVersion")], Scan("""{"schemaVersion":"1.0","schemaVersion":"2.0"}"""));
        Assert.Equal([new DuplicateMember("/a~1b", "c")], Scan("""{"a/b":{"c":[1,{"d":0}],"c":0}}"""));
    }

    [Fact]
    public void Scanner_ignores_the_same_name_in_different_objects()
    {
        Assert.Empty(Scan("""{"a":{"a":1},"b":[{"a":1},{"a":1}],"c":{"a":{"a":1}}}"""));
        Assert.Empty(Scan("""{"a":1,"A":1}"""));
    }

    private static IReadOnlyList<DuplicateMember> Scan(string json) => DuplicateMemberScanner.Scan(Encoding.UTF8.GetBytes(json));
}
