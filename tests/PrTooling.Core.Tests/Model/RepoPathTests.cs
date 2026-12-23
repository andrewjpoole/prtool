using PrTooling.Core.Links;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Model;

/// <summary>
/// WI-03 (Elrond W3-R1) and WI-04 (i): pins each clause of the schema <c>$defs/path</c> rule that
/// RepoPath states: the 4096 code-point bound, counting by code points rather than UTF-16 units, the
/// leading-'/' rejection and the trailing-'/' rejection (README §2), which a pr:// link shares (§7.1).
/// The rest of the pattern is pinned against ECMA results in <see cref="PathPatternVectorTests"/>.
/// </summary>
public sealed class RepoPathTests
{
    private const string Sha = "2222222222222222222222222222222222222222";
    private const string Prefix = "pr://example-org/example-repo/42@" + Sha + "/";

    // U+1F600, one code point, two UTF-16 units.
    private const string Astral = "\U0001F600";

    [Fact]
    public void Max_length_is_4096()
    {
        Assert.Equal(4096, RepoPath.MaxLength);
    }

    [Fact]
    public void Path_of_exactly_4096_code_points_is_accepted()
    {
        Assert.True(RepoPath.IsValid(new string('a', 4096)));
    }

    [Fact]
    public void Path_of_4097_code_points_is_rejected()
    {
        Assert.False(RepoPath.IsValid(new string('a', 4097)));
    }

    [Fact]
    public void Path_of_4097_code_points_with_separators_is_rejected()
    {
        // 2048 segments "a/" then "a": 4097 code points, every segment valid.
        string path = string.Concat(Enumerable.Repeat("a/", 2048)) + "a";
        Assert.Equal(4097, path.Length);

        Assert.False(RepoPath.IsValid(path));
    }

    [Fact]
    public void Length_counts_code_points_not_utf16_units()
    {
        string path = Repeat(Astral, 3000);
        Assert.Equal(6000, path.Length);

        Assert.True(RepoPath.IsValid(path));
    }

    [Fact]
    public void Path_of_4096_astral_code_points_is_accepted()
    {
        string path = Repeat(Astral, 4096);
        Assert.Equal(8192, path.Length);

        Assert.True(RepoPath.IsValid(path));
    }

    [Fact]
    public void Path_of_4097_astral_code_points_is_rejected()
    {
        Assert.False(RepoPath.IsValid(Repeat(Astral, 4097)));
    }

    [Theory]
    [InlineData("/a")]
    [InlineData("/")]
    [InlineData("/a/b")]
    public void Leading_slash_is_rejected(string path)
    {
        Assert.False(RepoPath.IsValid(path));
    }

    [Fact]
    public void Leading_slash_is_rejected_in_a_pr_link()
    {
        Assert.Equal(Prefix + "/a", "pr://example-org/example-repo/42@" + Sha + "//a");

        Assert.False(PrLink.TryParse(Prefix + "/a", out _, out string? error));
        Assert.False(string.IsNullOrEmpty(error));
        Assert.Throws<ArgumentException>(() => new PrLink("example-org", "example-repo", 42, Sha, new Anchor { Path = "/a", Side = Side.Head }));
    }

    [Theory]
    [InlineData("a/")]
    [InlineData("a/b/")]
    [InlineData("a" + "\u2028" + "/")]
    public void Trailing_slash_is_rejected_as_the_schema_pattern_requires(string path)
    {
        // WI-04 (i): schema $defs/path (?![\s\S]*/$) rejects an empty last segment. Each input has no
        // other fault (no leading '/', no "//", no dot segment), so only the trailing-'/' clause rejects it.
        Assert.False(RepoPath.IsValid(path));
        Assert.True(RepoPath.IsValid(path[..^1]));
    }

    [Theory]
    [InlineData("a/")]
    [InlineData("a/b/")]
    [InlineData("a/?side=base")]
    [InlineData("a/#L1")]
    [InlineData("a/?side=base#L1-L2")]
    public void Trailing_slash_is_rejected_in_a_pr_link(string suffix)
    {
        // README §7.1: segment = 1*(...), so an empty last segment does not parse (INV-LNK-1); the
        // schema $defs/path pattern rejects it too.
        Assert.False(PrLink.TryParse(Prefix + suffix, out _, out string? error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("a/")]
    [InlineData("a/b/")]
    public void Trailing_slash_anchor_is_refused_by_the_pr_link_constructor(string path)
    {
        // §7.1: formatters MUST emit the grammar, so no PrLink (and no Format output) can carry an empty last segment.
        Assert.Throws<ArgumentException>(() => new PrLink("example-org", "example-repo", 42, Sha, new Anchor { Path = path, Side = Side.Head }));
        Assert.Throws<ArgumentException>(() => new PrLink("example-org", "example-repo", 42, Sha, new Anchor { Path = path, Side = Side.Base, StartLine = 1, EndLine = 1 }));
    }

    [Fact]
    public void Long_paths_round_trip_through_a_pr_link_at_the_bound()
    {
        Assert.True(PrLink.TryParse(Prefix + new string('a', 4096), out _, out _));
        Assert.False(PrLink.TryParse(Prefix + new string('a', 4097), out _, out _));
    }

    private static string Repeat(string s, int count) => string.Concat(Enumerable.Repeat(s, count));
}
