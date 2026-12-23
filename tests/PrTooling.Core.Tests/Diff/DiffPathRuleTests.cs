using System.Text;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Diff;

/// <summary>
/// WI-02: the parser's path rule equals the schema <c>path</c> rule. Each clause is exercised
/// end to end through <see cref="DiffParser.Parse"/> on a mode-change entry. Paths are synthetic.
/// </summary>
public sealed class DiffPathRuleTests
{
    /// <summary>U+1F600, one code point, two UTF-16 units.</summary>
    private const string Astral = "\U0001F600";

    [Theory]
    [InlineData(4096)]
    [InlineData(1)]
    public void Ascii_path_within_the_length_bound_is_accepted(int length)
    {
        string path = new('p', length);

        DiffParseResult result = Parse(ModeChange(path));

        Assert.True(result.Succeeded);
        Assert.Equal(path, Assert.Single(result.Diff!.Files).NewPath);
    }

    [Fact]
    public void Ascii_path_one_over_the_length_bound_is_rejected()
    {
        AssertRejectedAtLine1(ModeChange(new string('p', RepoPath.MaxLength + 1)));
    }

    [Theory]
    [InlineData(3000)]
    [InlineData(4096)]
    public void Astral_path_is_measured_in_code_points_not_utf16_units(int codePoints)
    {
        string path = string.Concat(Enumerable.Repeat(Astral, codePoints));
        Assert.True(path.Length > RepoPath.MaxLength);

        DiffParseResult result = Parse(ModeChange(path));

        Assert.True(result.Succeeded);
        Assert.Equal(path, Assert.Single(result.Diff!.Files).NewPath);
    }

    [Fact]
    public void Mixed_path_of_exactly_4096_code_points_is_accepted()
    {
        string path = new string('p', RepoPath.MaxLength - 1) + Astral;

        Assert.True(Parse(ModeChange(path)).Succeeded);
    }

    [Theory]
    [InlineData(4097, 0)]
    [InlineData(4096, 1)]
    public void Path_over_4096_code_points_is_rejected(int astralCount, int asciiCount)
    {
        string path = new string('p', asciiCount) + string.Concat(Enumerable.Repeat(Astral, astralCount));

        AssertRejectedAtLine1(ModeChange(path));
    }

    [Fact]
    public void Leading_slash_is_rejected()
    {
        // "a//x" strips to "/x".
        AssertRejectedAtLine1("diff --git a//x b//x\nold mode 100644\nnew mode 100755\n");
    }

    [Theory]
    [InlineData("./x")]
    [InlineData("x/.")]
    public void Dot_segment_is_rejected(string path)
    {
        AssertRejectedAtLine1(ModeChange(path));
    }

    [Theory]
    [InlineData("\\t", "TAB")]
    [InlineData("\\n", "LF")]
    [InlineData("\\001", "SOH")]
    [InlineData("\\037", "US (0x1F)")]
    [InlineData("\\177", "DEL")]
    public void Control_character_in_a_quoted_path_is_rejected(string escape, string name)
    {
        string diff = $"diff --git \"a/x{escape}y\" \"b/x{escape}y\"\nold mode 100644\nnew mode 100755\n";

        DiffError error = Assert.Single(Parse(diff).Errors);
        Assert.True(error is { Code: DiffParser.ErrorCode, DiffLineNumber: 1 }, name);
    }

    [Fact]
    public void Space_just_above_the_control_range_is_accepted()
    {
        DiffParseResult result = Parse("diff --git \"a/x\\040y\" \"b/x\\040y\"\nold mode 100644\nnew mode 100755\n");

        Assert.True(result.Succeeded);
        Assert.Equal("x y", Assert.Single(result.Diff!.Files).NewPath);
    }

    [Theory]
    [InlineData("x/", "y")]
    [InlineData("x", "y/")]
    [InlineData("x//z", "y")]
    [InlineData("x", "y//z")]
    public void Path_rule_applies_to_the_old_and_the_new_path_separately(string from, string to)
    {
        // WI-04 (i)/(iii), RA-2: a rename with exactly one invalid side, so each side's check is
        // needed on its own. The rule is RepoPath's, so a trailing '/' is refused like "//".
        Assert.True(RepoPath.IsValid(from) != RepoPath.IsValid(to));

        AssertRejectedAtLine1($"diff --git a/{from} b/{to}\nsimilarity index 100%\nrename from {from}\nrename to {to}\n");
    }

    [Fact]
    public void Valid_rename_is_accepted()
    {
        DiffParseResult result = Parse("diff --git a/x b/y\nsimilarity index 100%\nrename from x\nrename to y\n");

        Assert.True(result.Succeeded);
        Assert.Equal(("x", "y"), (result.Diff!.Files[0].OldPath, result.Diff.Files[0].NewPath));
    }

    private static string ModeChange(string path) => $"diff --git a/{path} b/{path}\nold mode 100644\nnew mode 100755\n";

    private static DiffParseResult Parse(string diff) => DiffParser.Parse(Encoding.UTF8.GetBytes(diff));

    private static void AssertRejectedAtLine1(string diff)
    {
        DiffParseResult result = Parse(diff);

        Assert.False(result.Succeeded);
        DiffError error = Assert.Single(result.Errors);
        Assert.Equal((DiffParser.ErrorCode, 1), (error.Code, error.DiffLineNumber));
    }
}
