using CsCheck;
using PrTooling.Core.Links;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Links;

/// <summary>WI-03 deliverable: pr://, comment:// and group:// parser and formatter (README §7.1, §7.2).</summary>
public sealed class PrLinkTests
{
    private const string Sha = "2222222222222222222222222222222222222222";
    private const string Prefix = "pr://example-org/example-repo/42@" + Sha + "/";

    private static readonly PrRef Ref = new()
    {
        Owner = "example-org",
        Repo = "example-repo",
        Number = 42,
        BaseSha = "1111111111111111111111111111111111111111",
        HeadSha = Sha,
    };

    [Fact]
    public void Parses_the_example_head_range_link()
    {
        PrLink link = PrLink.Parse(Prefix + "tests/Widgets.Tests/WidgetServiceTests.cs#L22-L28");

        Assert.Equal("example-org", link.Owner);
        Assert.Equal("example-repo", link.Repo);
        Assert.Equal(42, link.Number);
        Assert.Equal(Sha, link.HeadSha);
        Assert.Equal(new Anchor { Path = "tests/Widgets.Tests/WidgetServiceTests.cs", Side = Side.Head, StartLine = 22, EndLine = 28 }, link.Anchor);
    }

    [Fact]
    public void Parses_the_example_base_single_line_link()
    {
        PrLink link = PrLink.Parse(Prefix + "src/Widgets/WidgetService.cs?side=base#L12");

        Assert.Equal(new Anchor { Path = "src/Widgets/WidgetService.cs", Side = Side.Base, StartLine = 12, EndLine = 12 }, link.Anchor);
    }

    [Fact]
    public void No_fragment_addresses_the_whole_file()
    {
        PrLink link = PrLink.Parse(Prefix + "docs/new-name.md");

        Assert.Null(link.Anchor.StartLine);
        Assert.Null(link.Anchor.EndLine);
        Assert.Equal(Side.Head, link.Anchor.Side);
    }

    [Theory]
    [InlineData("src/A.cs", Side.Head, null, null, "src/A.cs")]
    [InlineData("src/A.cs", Side.Base, null, null, "src/A.cs?side=base")]
    [InlineData("src/A.cs", Side.Head, 5, 5, "src/A.cs#L5")]
    [InlineData("src/A.cs", Side.Base, 5, 9, "src/A.cs?side=base#L5-L9")]
    [InlineData("a b/ü.cs", Side.Head, 1, 1, "a%20b/%C3%BC.cs#L1")]
    [InlineData("x/#?%+&=@:", Side.Head, null, null, "x/%23%3F%25%2B%26%3D%40%3A")]
    [InlineData("Az09-._~", Side.Head, null, null, "Az09-._~")]
    [InlineData("emoji/😀", Side.Head, null, null, "emoji/%F0%9F%98%80")]
    public void Formats_canonically(string path, Side side, int? start, int? end, string expectedSuffix)
    {
        var anchor = new Anchor { Path = path, Side = side, StartLine = start, EndLine = end, Symbol = "Ignored.Symbol" };

        string formatted = PrLink.Format(Ref, anchor);

        Assert.Equal(Prefix + expectedSuffix, formatted);
        Assert.Equal(anchor with { Symbol = null }, PrLink.Parse(formatted).Anchor);
    }

    [Fact]
    public void Head_sha_is_used_for_base_side_anchors()
    {
        string formatted = PrLink.Format(Ref, new Anchor { Path = "a", Side = Side.Base });

        Assert.Contains("@" + Ref.HeadSha + "/", formatted, StringComparison.Ordinal);
        Assert.DoesNotContain(Ref.BaseSha, formatted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a%c3%bc.cs", "a%C3%BC.cs")]
    [InlineData("src/A.cs#L5-L5", "src/A.cs#L5")]
    [InlineData("%41.cs", "A.cs")]
    public void Accepts_non_canonical_input_and_formats_it_canonically(string suffix, string canonicalSuffix)
    {
        Assert.Equal(Prefix + canonicalSuffix, PrLink.Parse(Prefix + suffix).Format());
    }

    [Fact]
    public void Reversed_range_parses_and_is_left_for_inv_lnk_1()
    {
        PrLink link = PrLink.Parse(Prefix + "a.cs#L9-L5");

        Assert.Equal(9, link.Anchor.StartLine);
        Assert.Equal(5, link.Anchor.EndLine);
        Assert.Equal(Prefix + "a.cs#L9-L5", link.Format());
    }

    [Theory]
    [InlineData("PR://example-org/example-repo/42@" + Sha + "/a")]
    [InlineData("pr:/example-org/example-repo/42@" + Sha + "/a")]
    [InlineData("pr://example-org/example-repo/42@" + Sha)]
    [InlineData("pr://example-org/example-repo/42@" + Sha + "/")]
    [InlineData("pr://example-org/example-repo/42/a")]
    [InlineData("pr://example-org/example-repo@" + Sha + "/a")]
    [InlineData("pr://example-org/42@" + Sha + "/a")]
    [InlineData("pr://-org/example-repo/42@" + Sha + "/a")]
    [InlineData("pr://exa_mple/example-repo/42@" + Sha + "/a")]
    [InlineData("pr://example-org/exa mple/42@" + Sha + "/a")]
    [InlineData("pr://example-org/example-repo/042@" + Sha + "/a")]
    [InlineData("pr://example-org/example-repo/0@" + Sha + "/a")]
    [InlineData("pr://example-org/example-repo/99999999999@" + Sha + "/a")]
    [InlineData("pr://example-org/example-repo/42@" + Sha + "a/a")]
    [InlineData("pr://example-org/example-repo/42@ABCDEF2222222222222222222222222222222222/a")]
    [InlineData("pr://example-org/example-repo/42@abc/a")]
    public void Rejects_malformed_prefixes(string uri)
    {
        Assert.False(PrLink.TryParse(uri, out _, out string? error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("a?side=head")]
    [InlineData("a?side=BASE")]
    [InlineData("a?")]
    [InlineData("a?side=base&x=1")]
    [InlineData("a?x=1")]
    [InlineData("a#")]
    [InlineData("a#L")]
    [InlineData("a#L0")]
    [InlineData("a#L05")]
    [InlineData("a#l5")]
    [InlineData("a#L5-")]
    [InlineData("a#L5-L")]
    [InlineData("a#L5-6")]
    [InlineData("a#L5-L06")]
    [InlineData("a#L5-L6-L7")]
    [InlineData("a#L99999999999")]
    [InlineData("a#L5#L6")]
    [InlineData("a#side=base")]
    [InlineData("a#L5?side=base")]
    public void Rejects_bad_query_or_fragment(string suffix)
    {
        Assert.False(PrLink.TryParse(Prefix + suffix, out _, out _));
    }

    [Theory]
    [InlineData("a b")]
    [InlineData("ü.cs")]
    [InlineData("a%2Fb")]
    [InlineData("a%2fb")]
    [InlineData("a%")]
    [InlineData("a%4")]
    [InlineData("a%G0")]
    [InlineData("a%FF")]
    [InlineData("a%C3")]
    [InlineData("a//b")]
    [InlineData("./a")]
    [InlineData("a/../b")]
    [InlineData("a/%2E%2E/b")]
    [InlineData("a%5Cb")]
    [InlineData("a%0Ab")]
    [InlineData("a%09b")]
    [InlineData("a%00")]
    [InlineData("a%7F")]
    [InlineData("a+b")]
    public void Rejects_bad_paths(string path)
    {
        Assert.False(PrLink.TryParse(Prefix + path, out _, out _));
    }

    [Fact]
    public void Constructor_rejects_invalid_parts()
    {
        var ok = new Anchor { Path = "a", Side = Side.Head };

        Assert.Throws<ArgumentException>(() => new PrLink("bad_owner", "r", 1, Sha, ok));
        Assert.Throws<ArgumentException>(() => new PrLink("o", "r", 0, Sha, ok));
        Assert.Throws<ArgumentException>(() => new PrLink("o", "r", 1, "abc", ok));
        Assert.Throws<ArgumentException>(() => new PrLink("o", "r", 1, Sha, ok with { Path = "a//b" }));
        Assert.Throws<ArgumentException>(() => new PrLink("o", "r", 1, Sha, ok with { StartLine = 1 }));
        Assert.Throws<ArgumentException>(() => new PrLink("o", "r", 1, Sha, ok with { StartLine = 0, EndLine = 1 }));
        Assert.Throws<ArgumentException>(() => new PrLink("o", "r", 1, Sha, ok with { Path = "a\uD800b" }));
        Assert.Throws<ArgumentException>(() => new PrLink("o", "r", 1, Sha, ok with { Side = (Side)7 }));
    }

    [Fact]
    public void Accepts_sha256_head()
    {
        string sha256 = new('a', 64);

        Assert.True(PrLink.TryParse($"pr://o/r/1@{sha256}/a", out PrLink? link, out _));
        Assert.Equal(sha256, link.HeadSha);
    }

    [Fact]
    public void Property_parse_of_format_returns_the_anchor_without_symbol()
    {
        Gen.Select(Generators.PrRefGen, Generators.AnchorGen).Sample((prRef, anchor) =>
        {
            PrLink parsed = PrLink.Parse(PrLink.Format(prRef, anchor));

            Assert.Equal(anchor with { Symbol = null }, parsed.Anchor);
            Assert.Equal((prRef.Owner, prRef.Repo, prRef.Number, prRef.HeadSha), (parsed.Owner, parsed.Repo, parsed.Number, parsed.HeadSha));
        }, iter: 1000);
    }

    [Fact]
    public void Property_format_of_parse_returns_every_canonical_uri()
    {
        Gen.Select(Generators.PrRefGen, Generators.AnchorGen).Select((prRef, anchor) => PrLink.Format(prRef, anchor)).Sample(canonical =>
        {
            Assert.Equal(canonical, PrLink.Parse(canonical).Format());
            Assert.True(Link.TryParse(canonical, out Link? link, out _));
            Assert.Equal(canonical, link.Format());
        }, iter: 1000);
    }

    [Fact]
    public void Property_canonical_uris_are_matched_whole_by_the_link_extractor()
    {
        // A canonical pr:// URI never contains a character that ends an extracted link.
        Gen.Select(Generators.PrRefGen, Generators.AnchorGen).Select((prRef, anchor) => PrLink.Format(prRef, anchor)).Sample(canonical =>
        {
            Assert.Equal([canonical], LinkExtractor.Extract($"see [here]({canonical}) now"));
        }, iter: 500);
    }
}

public sealed class LinkTests
{
    [Theory]
    [InlineData("comment://cm1", typeof(CommentLink))]
    [InlineData("group://g1", typeof(GroupLink))]
    [InlineData("comment://A", typeof(CommentLink))]
    [InlineData("group://g_1-x", typeof(GroupLink))]
    [InlineData("pr://o/r/1@2222222222222222222222222222222222222222/a", typeof(PrLink))]
    public void Parses_each_scheme_and_formats_back_exactly(string text, Type expected)
    {
        Link link = Link.Parse(text);

        Assert.IsType(expected, link);
        Assert.Equal(text, link.Format());
        Assert.Equal(text, link.ToString());
    }

    [Fact]
    public void Exposes_the_target_id()
    {
        Assert.Equal("cm1", Assert.IsType<CommentLink>(Link.Parse("comment://cm1")).CommentId);
        Assert.Equal("g1", Assert.IsType<GroupLink>(Link.Parse("group://g1")).GroupId);
    }

    [Theory]
    [InlineData("comment://cm1.")]
    [InlineData("comment://")]
    [InlineData("comment://1cm")]
    [InlineData("comment://cm 1")]
    [InlineData("comment://cm1/x")]
    [InlineData("Comment://cm1")]
    [InlineData("group://g1)")]
    [InlineData("group://" + "g1234567890123456789012345678901234567890123456789012345678901234")]
    [InlineData("https://example.com")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_invalid_links(string? text)
    {
        Assert.False(Link.TryParse(text, out _, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Id_may_be_64_characters()
    {
        string id = "g" + new string('1', 63);

        Assert.True(Link.TryParse("group://" + id, out _, out _));
    }

    [Fact]
    public void Parse_throws_format_exception()
    {
        Assert.Throws<FormatException>(() => Link.Parse("comment://cm1."));
        Assert.Throws<FormatException>(() => PrLink.Parse("pr://x"));
    }

    [Fact]
    public void Value_equality()
    {
        Assert.Equal(Link.Parse("comment://cm1"), new CommentLink("cm1"));
        Assert.NotEqual<Link>(new CommentLink("x1"), new GroupLink("x1"));
        Assert.Equal(Link.Parse("pr://o/r/1@2222222222222222222222222222222222222222/a#L1"), Link.Parse("pr://o/r/1@2222222222222222222222222222222222222222/a#L1-L1"));
    }
}
