using PrTooling.Core.Diff;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Diff;

/// <summary>README §3 numbering and §4 content-blindness, determinism and status precedence.</summary>
public sealed class DiffSemanticsTests
{
    private const string Modified = """
        diff --git a/f.txt b/f.txt
        index 1111111..2222222 100644
        --- a/f.txt
        +++ b/f.txt
        @@ -10,5 +10,6 @@ fn context
         c1
        -d1
        +a1
        +a2
         c2
        -d2
         c3
        +a3

        """;

    private static ParsedDiff Parse(string text)
    {
        DiffParseResult result = DiffParser.Parse(DiffTestData.Utf8(text));
        Assert.Empty(result.Errors);
        return result.Diff!;
    }

    [Fact]
    public void Lines_are_numbered_per_side_from_the_hunk_starts()
    {
        DiffHunk hunk = Parse(Modified).Files[0].Hunks[0];

        Assert.Equal(
            [
                new DiffLine(DiffLineKind.Context, 10, 10, 6),
                new DiffLine(DiffLineKind.Deleted, 11, null, 7),
                new DiffLine(DiffLineKind.Added, null, 11, 8),
                new DiffLine(DiffLineKind.Added, null, 12, 9),
                new DiffLine(DiffLineKind.Context, 12, 13, 10),
                new DiffLine(DiffLineKind.Deleted, 13, null, 11),
                new DiffLine(DiffLineKind.Context, 14, 14, 12),
                new DiffLine(DiffLineKind.Added, null, 15, 13),
            ],
            hunk.Lines);
        Assert.True(hunk.TryGetSpan(Side.Base, out int bs, out int be));
        Assert.True(hunk.TryGetSpan(Side.Head, out int hs, out int he));
        Assert.Equal((10, 14, 10, 15), (bs, be, hs, he));
    }

    [Fact]
    public void Line_units_are_one_per_deleted_and_added_line()
    {
        ParsedDiff diff = Parse(Modified);
        string r = diff.Files[0].Hunks[0].Ref;

        Assert.Equal(
            [
                new LineUnit(r, Side.Base, 11),
                new LineUnit(r, Side.Head, 11),
                new LineUnit(r, Side.Head, 12),
                new LineUnit(r, Side.Base, 13),
                new LineUnit(r, Side.Head, 15),
            ],
            diff.LineUnits);
        Assert.Empty(diff.FileUnits);
    }

    [Fact]
    public void Parsing_is_deterministic()
    {
        ParsedDiff first = Parse(Modified);
        ParsedDiff second = Parse(Modified);

        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(first.LineUnits, second.LineUnits);
    }

    [Fact]
    public void Editing_line_content_in_place_changes_no_ref_or_fingerprint()
    {
        string edited = Modified
            .Replace("c1", "completely different context", StringComparison.Ordinal)
            .Replace("-d1", "-a deleted line that now reads otherwise", StringComparison.Ordinal)
            .Replace("+a2", "+hunter2", StringComparison.Ordinal);

        ParsedDiff original = Parse(Modified);
        ParsedDiff changed = Parse(edited);

        Assert.Equal(original.Fingerprint, changed.Fingerprint);
        Assert.Equal(original.Files[0].Hunks[0].Ref, changed.Files[0].Hunks[0].Ref);
        Assert.Equal(original.Files[0].FileRef, changed.Files[0].FileRef);
    }

    [Fact]
    public void Function_context_after_the_header_is_not_hashed()
    {
        ParsedDiff original = Parse(Modified);
        ParsedDiff without = Parse(Modified.Replace(" @@ fn context", " @@", StringComparison.Ordinal));

        Assert.Equal(original.Fingerprint, without.Fingerprint);
        Assert.Equal(original.Files[0].Hunks[0].Ref, without.Files[0].Hunks[0].Ref);
    }

    [Fact]
    public void Changing_the_line_kind_sequence_changes_only_the_fingerprint()
    {
        // Same header counts, different shape: swap the order of one '+' and one context line.
        string reshaped = Modified.Replace(" c3\n+a3\n", "+a3\n c3\n", StringComparison.Ordinal);

        ParsedDiff original = Parse(Modified);
        ParsedDiff changed = Parse(reshaped);

        Assert.NotEqual(original.Fingerprint, changed.Fingerprint);
        Assert.Equal(original.Files[0].Hunks[0].Ref, changed.Files[0].Hunks[0].Ref);
    }

    [Fact]
    public void Moving_a_hunk_changes_its_ref()
    {
        ParsedDiff original = Parse(Modified);
        ParsedDiff moved = Parse(Modified.Replace("@@ -10,5 +10,6 @@", "@@ -10,5 +12,6 @@", StringComparison.Ordinal));

        Assert.NotEqual(original.Files[0].Hunks[0].Ref, moved.Files[0].Hunks[0].Ref);
        Assert.NotEqual(original.Fingerprint, moved.Fingerprint);
    }

    [Fact]
    public void Hunk_ref_matches_the_documented_preimage()
    {
        Assert.Equal(
            "h1-16dadbb3bc3d5a6e",
            DiffRefs.HunkRef("src/Widgets/WidgetService.cs", "src/Widgets/WidgetService.cs", 10, 6, 10, 8));
        Assert.Equal("f1-d0914e4f56b28a49", DiffRefs.FileRef("docs/old-name.md", "docs/new-name.md", DiffFileStatus.Renamed));
    }

    [Fact]
    public void Status_precedence_is_binary_then_added_deleted_renamed_copied_mode_modified()
    {
        Assert.Equal(
            ["binary", "added", "deleted", "renamed", "copied", "modeChanged", "modified"],
            Enum.GetValues<DiffFileStatus>().Select(DiffRefs.StatusName));

        // A rename that also changes mode is 'renamed'; a binary rename is 'binary'.
        ParsedDiff diff = Parse("""
            diff --git a/x.sh b/y.sh
            old mode 100644
            new mode 100755
            similarity index 100%
            rename from x.sh
            rename to y.sh
            diff --git a/p.png b/q.png
            similarity index 90%
            rename from p.png
            rename to q.png
            index 1111111..2222222
            Binary files a/p.png and b/q.png differ

            """);
        Assert.Equal([DiffFileStatus.Renamed, DiffFileStatus.Binary], diff.Files.Select(f => f.Status));
        Assert.Equal(("p.png", "q.png"), (diff.Files[1].OldPath, diff.Files[1].NewPath));
    }

    [Fact]
    public void Empty_input_is_an_empty_diff()
    {
        ParsedDiff diff = Parse("");

        Assert.Empty(diff.Files);
        Assert.Equal(
            "dfp1-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("prtool-diff-fingerprint-v1\n"u8)),
            diff.Fingerprint);
    }

    [Fact]
    public void A_final_line_without_lf_still_counts()
    {
        ParsedDiff diff = Parse(Modified.TrimEnd('\n'));

        Assert.Equal(Parse(Modified).Fingerprint, diff.Fingerprint);
    }

    [Theory]
    [InlineData("a/x b/x", "x", "x")]
    [InlineData("a/odd b/name b/odd b/name", "odd b/name", "odd b/name")]
    [InlineData("a/one b/two", "one", "two")]
    [InlineData("\"a/q\\\"uote\" \"b/q\\\"uote\"", "q\"uote", "q\"uote")]
    [InlineData("a/plain \"b/q\\\"x\"", "plain", "q\"x")]
    [InlineData("\"a/caf\\303\\251\" b/cafe", "café", "cafe")]
    public void Git_header_names_are_split_and_unquoted(string rest, string expectedOld, string expectedNew)
    {
        // A mode-only entry has no '---'/'+++' or rename lines, so its paths come from 'diff --git'.
        DiffFileEntry file = Assert.Single(Parse(ModeOnly(rest)).Files);

        Assert.Equal((expectedOld, expectedNew), (file.OldPath, file.NewPath));
    }

    [Theory]
    [InlineData("a/x b/y b/z")]
    [InlineData("x y")]
    [InlineData("\"a/unterminated b/x")]
    [InlineData("\"a/bad\\q\" b/x")]
    [InlineData("a/x \"b/unterminated")]
    public void Ambiguous_or_malformed_git_header_names_are_rejected(string rest)
    {
        DiffError error = Assert.Single(DiffParser.Parse(DiffTestData.Utf8(ModeOnly(rest))).Errors);

        Assert.Equal((DiffParser.ErrorCode, 1), (error.Code, error.DiffLineNumber));
    }

    private static string ModeOnly(string gitHeaderRest) => $"diff --git {gitHeaderRest}\nold mode 100644\nnew mode 100755\n";
}
