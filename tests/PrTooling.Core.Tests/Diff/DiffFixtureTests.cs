using PrTooling.Core.Diff;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Diff;

/// <summary>
/// WI-02 deliverable fixtures under fixtures/synthetic/diff/ and acceptance (b): line units equal
/// the '+'/'-' lines on every fixture. Every fixture must have an expectation here.
/// </summary>
public sealed class DiffFixtureTests
{
    private const string Null = DiffRefs.DevNull;

    private static readonly Dictionary<string, (string Old, string New, DiffFileStatus Status, int LineUnits)[]> Expected = new(StringComparer.Ordinal)
    {
        ["add.diff"] = [(Null, "src/Greeter.cs", DiffFileStatus.Added, 5)],
        ["delete.diff"] = [("src/Legacy.cs", Null, DiffFileStatus.Deleted, 3)],
        ["rename-with-edits.diff"] = [("src/OldName.cs", "src/NewName.cs", DiffFileStatus.Renamed, 2)],
        ["rename-100.diff"] = [("docs/guide.md", "docs/manual/guide.md", DiffFileStatus.Renamed, 0)],
        ["copy.diff"] =
        [
            ("config/base.json", "config/copy.json", DiffFileStatus.Copied, 0),
            ("config/base.json", "config/edited-copy.json", DiffFileStatus.Copied, 2),
        ],
        ["binary.diff"] =
        [
            ("img/logo.png", "img/logo.png", DiffFileStatus.Binary, 0),
            (Null, "assets/blob.bin", DiffFileStatus.Binary, 0),
            ("assets/old.bin", Null, DiffFileStatus.Binary, 0),
        ],
        ["mode-only.diff"] =
        [
            ("scripts/build.sh", "scripts/build.sh", DiffFileStatus.ModeChanged, 0),
            ("scripts/test.sh", "scripts/test.sh", DiffFileStatus.ModeChanged, 1),
        ],
        ["no-newline-at-eof.diff"] =
        [
            ("notes/both.txt", "notes/both.txt", DiffFileStatus.Modified, 2),
            ("notes/fixed.txt", "notes/fixed.txt", DiffFileStatus.Modified, 2),
            ("notes/context.txt", "notes/context.txt", DiffFileStatus.Modified, 1),
        ],
        ["crlf-content.diff"] = [("win/Program.cs", "win/Program.cs", DiffFileStatus.Modified, 3)],
        ["quoted-paths.diff"] =
        [
            ("docs/with space/café.md", "docs/with space/café.md", DiffFileStatus.Modified, 2),
            ("docs/plain space.md", "docs/plain space.md", DiffFileStatus.Modified, 1),
            ("data/日本.txt", "data/naïve name.txt", DiffFileStatus.Renamed, 0),
            ("bin/résumé tool", "bin/résumé tool", DiffFileStatus.ModeChanged, 0),
            ("odd b/name.txt", "odd b/name.txt", DiffFileStatus.ModeChanged, 0),
        ],
        ["unquoted-utf8-paths.diff"] = [("docs/résumé notes.md", "docs/résumé notes.md", DiffFileStatus.Modified, 2)],
        ["omitted-count.diff"] =
        [
            ("src/one.txt", "src/one.txt", DiffFileStatus.Modified, 2),
            (Null, "src/single.txt", DiffFileStatus.Added, 1),
            ("src/gone.txt", Null, DiffFileStatus.Deleted, 1),
        ],
        ["empty-files.diff"] =
        [
            (Null, "empty/new.txt", DiffFileStatus.Added, 0),
            ("empty/old.txt", Null, DiffFileStatus.Deleted, 0),
        ],
        ["multi-hunk.diff"] = [("src/Calc.cs", "src/Calc.cs", DiffFileStatus.Modified, 4)],
    };

    public static TheoryData<string> Fixtures { get; } = new(DiffTestData.FixtureNames);

    [Fact]
    public void Every_fixture_has_an_expectation_and_every_expectation_a_fixture()
    {
        Assert.Equal(Expected.Keys.Order(StringComparer.Ordinal), DiffTestData.FixtureNames);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_parses_to_the_expected_entries_units_and_refs(string fixture) => Validator.CaseChecks.RunAll(
        $"fixture '{fixture}'",
        ("expected file entries", () => ParsesToTheExpectedFileEntries(fixture)),
        ("line units equal the plus and minus lines", () => LineUnitsEqualThePlusAndMinusLines(fixture)),
        ("file units are exactly the entries without line units", () => FileUnitsAreExactlyTheEntriesWithoutLineUnits(fixture)),
        ("refs have the v1 shape and are unique", () => RefsHaveTheV1ShapeAndAreUnique(fixture)));

    private static void ParsesToTheExpectedFileEntries(string fixture)
    {
        DiffParseResult result = DiffParser.Parse(DiffTestData.Fixture(fixture));

        Assert.Empty(result.Errors);
        Assert.Equal(Expected[fixture], result.Diff!.Files.Select(f => (f.OldPath, f.NewPath, f.Status, f.LineUnitCount)));
    }

    private static void LineUnitsEqualThePlusAndMinusLines(string fixture)
    {
        byte[] bytes = DiffTestData.Fixture(fixture);
        ParsedDiff diff = DiffParser.Parse(bytes).Diff!;

        Assert.Equal(DiffTestData.CountPlusMinusLines(bytes), diff.LineUnits.Count);
    }

    private static void FileUnitsAreExactlyTheEntriesWithoutLineUnits(string fixture)
    {
        ParsedDiff diff = DiffParser.Parse(DiffTestData.Fixture(fixture)).Diff!;

        Assert.Equal(
            diff.Files.Where(f => f.LineUnitCount == 0).Select(f => new FileUnit(f.FileRef)),
            diff.FileUnits);
    }

    private static void RefsHaveTheV1ShapeAndAreUnique(string fixture)
    {
        ParsedDiff diff = DiffParser.Parse(DiffTestData.Fixture(fixture)).Diff!;
        string[] refs = diff.Files.Select(f => f.FileRef).Concat(diff.Files.SelectMany(f => f.Hunks).Select(h => h.Ref)).ToArray();

        Assert.All(refs, r => Assert.Matches("^(h1|f1)-[0-9a-f]{16}$", r));
        Assert.Equal(refs.Length, refs.Distinct(StringComparer.Ordinal).Count());
        Assert.Matches("^dfp1-[0-9a-f]{64}$", diff.Fingerprint);
    }

    [Fact]
    public void Crlf_content_keeps_cr_as_content_and_numbers_lines_by_lf()
    {
        ParsedDiff diff = DiffParser.Parse(DiffTestData.Fixture("crlf-content.diff")).Diff!;

        Assert.Equal(
            [new LineUnit(diff.Files[0].Hunks[0].Ref, Side.Base, 2), new LineUnit(diff.Files[0].Hunks[0].Ref, Side.Head, 2), new LineUnit(diff.Files[0].Hunks[0].Ref, Side.Head, 3)],
            diff.LineUnits);
    }

    [Fact]
    public void No_newline_markers_are_kept_in_the_shape_but_are_not_units()
    {
        ParsedDiff diff = DiffParser.Parse(DiffTestData.Fixture("no-newline-at-eof.diff")).Diff!;

        Assert.Equal(
            [DiffLineKind.Context, DiffLineKind.Deleted, DiffLineKind.NoNewlineMarker, DiffLineKind.Added, DiffLineKind.NoNewlineMarker],
            diff.Files[0].Hunks[0].Lines.Select(l => l.Kind));
        Assert.Equal(
            [DiffLineKind.Added, DiffLineKind.Context, DiffLineKind.Context, DiffLineKind.NoNewlineMarker],
            diff.Files[2].Hunks[0].Lines.Select(l => l.Kind));
        DiffLine marker = diff.Files[0].Hunks[0].Lines[2];
        Assert.Equal((null, null), (marker.BaseLine, marker.HeadLine));
    }

    [Fact]
    public void Omitted_counts_default_to_one_and_zero_ranges_are_empty_spans()
    {
        ParsedDiff diff = DiffParser.Parse(DiffTestData.Fixture("omitted-count.diff")).Diff!;
        DiffHunk modified = diff.Files[0].Hunks[0];
        DiffHunk added = diff.Files[1].Hunks[0];

        Assert.Equal((3, 1, 3, 1), (modified.OldStart, modified.OldCount, modified.NewStart, modified.NewCount));
        Assert.Equal(DiffRefs.HunkRef("src/one.txt", "src/one.txt", 3, 1, 3, 1), modified.Ref);
        Assert.Equal((0, 0, 1, 1), (added.OldStart, added.OldCount, added.NewStart, added.NewCount));
        Assert.False(added.TryGetSpan(Side.Base, out _, out _));
        Assert.True(added.TryGetSpan(Side.Head, out int start, out int end));
        Assert.Equal((1, 1), (start, end));
    }

    [Fact]
    public void Binary_patch_payload_is_skipped()
    {
        ParsedDiff diff = DiffParser.Parse(DiffTestData.Fixture("binary.diff")).Diff!;

        Assert.All(diff.Files, f => Assert.Empty(f.Hunks));
        Assert.Equal(3, diff.FileUnits.Count);
    }
}
