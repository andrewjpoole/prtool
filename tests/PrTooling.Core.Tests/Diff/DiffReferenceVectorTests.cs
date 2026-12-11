using PrTooling.Core.Diff;

namespace PrTooling.Core.Tests.Diff;

/// <summary>WI-02 acceptance (a): the README §4 reference vectors, from the independent reference script.</summary>
public sealed class DiffReferenceVectorTests
{
    private static ParsedDiff ParseReference()
    {
        DiffParseResult result = DiffParser.Parse(File.ReadAllBytes(DiffTestData.ReferenceDiffPath));
        Assert.Empty(result.Errors);
        return result.Diff!;
    }

    [Fact]
    public void Reproduces_the_reference_fingerprint()
    {
        Assert.Equal("dfp1-33c2808ba6f498d32532bea242f2870d9261968e85ad96c8c1381073c12c3e8a", ParseReference().Fingerprint);
    }

    [Theory]
    [InlineData(0, 0, "h1-16dadbb3bc3d5a6e")]
    [InlineData(1, 0, "h1-4f018df856fca1c3")]
    [InlineData(2, 0, "h1-a703b888bf673f14")]
    public void Reproduces_the_reference_hunk_refs(int fileIndex, int hunkIndex, string expected)
    {
        Assert.Equal(expected, ParseReference().Files[fileIndex].Hunks[hunkIndex].Ref);
    }

    [Fact]
    public void Reproduces_the_reference_file_ref_for_the_pure_rename()
    {
        ParsedDiff diff = ParseReference();
        DiffFileEntry rename = diff.Files[3];

        Assert.Equal(("docs/old-name.md", "docs/new-name.md", DiffFileStatus.Renamed), (rename.OldPath, rename.NewPath, rename.Status));
        Assert.Equal("f1-d0914e4f56b28a49", rename.FileRef);
        Assert.Equal([new FileUnit("f1-d0914e4f56b28a49")], diff.FileUnits);
    }

    [Fact]
    public void Reference_diff_has_the_expected_entries_and_units()
    {
        ParsedDiff diff = ParseReference();

        Assert.Equal(
            [
                ("src/Widgets/WidgetService.cs", "src/Widgets/WidgetService.cs", DiffFileStatus.Modified),
                (DiffRefs.DevNull, "src/Widgets/WidgetOptions.cs", DiffFileStatus.Added),
                ("tests/Widgets.Tests/WidgetServiceTests.cs", "tests/Widgets.Tests/WidgetServiceTests.cs", DiffFileStatus.Modified),
                ("docs/old-name.md", "docs/new-name.md", DiffFileStatus.Renamed),
            ],
            diff.Files.Select(f => (f.OldPath, f.NewPath, f.Status)));
        Assert.Equal(1 + 3 + 6 + 7, diff.LineUnits.Count);
    }

    [Fact]
    public void Refs_are_found_by_lookup()
    {
        ParsedDiff diff = ParseReference();

        Assert.True(diff.TryGetHunk("h1-a703b888bf673f14", out DiffFileEntry file, out DiffHunk hunk));
        Assert.Equal(("tests/Widgets.Tests/WidgetServiceTests.cs", 20, 3, 20, 10), (file.NewPath, hunk.OldStart, hunk.OldCount, hunk.NewStart, hunk.NewCount));
        Assert.True(diff.TryGetFileUnit("f1-d0914e4f56b28a49", out DiffFileEntry renamed));
        Assert.Equal("docs/new-name.md", renamed.NewPath);

        Assert.False(diff.TryGetHunk("h1-0000000000000000", out _, out _));
        Assert.False(diff.TryGetFileUnit("f1-0000000000000000", out _));
        // An entry with line units has an f1- ref but no file unit.
        Assert.False(diff.TryGetFileUnit(diff.Files[0].FileRef, out _));
    }
}
