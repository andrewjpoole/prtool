using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Model;

/// <summary>The context-file path rule: it feeds a gh argument and a cache location, so it is stricter than the schema path rule.</summary>
public sealed class ContextPathTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("src/Widgets/IWidgetStore.cs")]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData("docs/a b.md")]
    [InlineData("src/\u00e9\u00e8/\u65e5\u672c.cs")]
    [InlineData("a/.../b")]
    [InlineData("100%/x@y+z.txt")]
    public void Ordinary_paths_are_allowed(string path) => Assert.True(ContextPath.IsValid(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/etc/passwd")]
    [InlineData("a/")]
    [InlineData("a//b")]
    [InlineData("../a")]
    [InlineData("a/../b")]
    [InlineData("a/..")]
    [InlineData("./a")]
    [InlineData("a/./b")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("a\\b")]
    [InlineData("a?b")]
    [InlineData("a#b")]
    [InlineData("a/b?ref=x")]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    [InlineData("a\rb")]
    [InlineData("a\tb")]
    [InlineData("a\u001bb")]
    [InlineData("a\u007fb")]
    [InlineData("a\u0085b")]
    [InlineData("a\u202eb")]
    [InlineData("a\u2066b")]
    [InlineData("a\u200fb")]
    [InlineData("a\u2028b")]
    public void Hostile_paths_are_refused(string? path) => Assert.False(ContextPath.IsValid(path));

    [Fact]
    public void Length_is_capped_at_400_characters()
    {
        string prefix = string.Join('/', Enumerable.Repeat(new string('a', 99), 3)) + "/"; // 300 characters
        Assert.True(ContextPath.IsValid(prefix + new string('b', 100)));
        Assert.False(ContextPath.IsValid(prefix + new string('b', 101)));
    }

    [Fact]
    public void Unpaired_surrogates_are_refused_and_a_valid_pair_is_allowed()
    {
        Assert.False(ContextPath.IsValid("a\ud800b"));
        Assert.False(ContextPath.IsValid("a\udc00"));
        Assert.False(ContextPath.IsValid("a\udc00\ud800"));
        Assert.True(ContextPath.IsValid("a\ud83d\ude00b"));
    }

    [Fact]
    public void A_segment_is_capped_at_255_utf8_bytes()
    {
        Assert.True(ContextPath.IsValid(new string('a', 255)));
        Assert.False(ContextPath.IsValid(new string('a', 256)));
        Assert.False(ContextPath.IsValid(new string('\u00e9', 128)));
    }

    [Fact]
    public void The_reason_never_echoes_the_path()
    {
        string? reason = ContextPath.Check("secret-name\n");
        Assert.NotNull(reason);
        Assert.DoesNotContain("secret-name", reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a\u200bb")]
    [InlineData("\uFF0E\uFF0E/a")]
    [InlineData("a\uFF0Fb")]
    [InlineData("\u2025/a")]
    [InlineData("e\u0301")]
    [InlineData("\u0430bc")]
    [InlineData("..a")]
    [InlineData("a..")]
    [InlineData("...")]
    [InlineData(" ..")]
    [InlineData(".. ")]
    [InlineData("%2e%2e/a")]
    [InlineData("a%00b")]
    [InlineData("-f")]
    public void Lookalikes_and_near_misses_are_ordinary_names_not_traversal(string path) => Assert.True(ContextPath.IsValid(path));

    [Theory]
    [InlineData("a\u2029b")]
    [InlineData("a\u061cb")]
    [InlineData("a\u200eb")]
    [InlineData("a\u202ab")]
    [InlineData("a\u202db")]
    [InlineData("a\u2067b")]
    [InlineData("a\u2069b")]
    [InlineData("a\u0080b")]
    [InlineData("a\u009fb")]
    [InlineData("a\u0000")]
    [InlineData("\u0000")]
    [InlineData("a/\u0007")]
    [InlineData("a/b/")]
    [InlineData("//a")]
    [InlineData("a///b")]
    [InlineData("a/b/..")]
    [InlineData("a/b/.")]
    [InlineData("a\\")]
    [InlineData("a?")]
    [InlineData("#")]
    public void More_hostile_paths_are_refused(string path) => Assert.False(ContextPath.IsValid(path));

    [Fact]
    public void The_length_boundary_is_exactly_400_characters_and_counts_characters_not_bytes()
    {
        string at400 = string.Join('/', Enumerable.Repeat(new string('a', 99), 3)) + "/" + new string('b', 100);
        Assert.Equal(ContextPath.MaxLength, at400.Length);
        Assert.True(ContextPath.IsValid(at400));
        Assert.False(ContextPath.IsValid(at400 + "c"));

        // 127 two-byte characters per segment is 254 bytes; 383 characters in total.
        string multibyte = string.Join('/', Enumerable.Repeat(new string('\u00e9', 127), 3));
        Assert.True(ContextPath.IsValid(multibyte));
    }

    [Fact]
    public void The_segment_boundary_is_255_bytes_in_every_position_and_for_four_byte_characters()
    {
        Assert.True(ContextPath.IsValid("a/" + new string('b', 255) + "/c"));
        Assert.False(ContextPath.IsValid("a/" + new string('b', 256) + "/c"));
        Assert.True(ContextPath.IsValid(new string('\u00e9', 127)));
        Assert.False(ContextPath.IsValid(new string('\u00e9', 127) + "a" + "a"));
        Assert.True(ContextPath.IsValid(string.Concat(Enumerable.Repeat("\ud83d\ude00", 63)))); // 252 bytes
        Assert.False(ContextPath.IsValid(string.Concat(Enumerable.Repeat("\ud83d\ude00", 64)))); // 256 bytes
    }

    [Fact]
    public void Check_and_IsValid_agree_and_a_valid_path_has_no_reason()
    {
        Assert.Null(ContextPath.Check("src/a.cs"));
        Assert.NotNull(ContextPath.Check(null));
        Assert.NotNull(ContextPath.Check(string.Empty));
    }
}
