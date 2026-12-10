using PrTooling.Core.Json;
using PrTooling.Core.Links;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Links;

/// <summary>WI-03 deliverable: the link extractor (README §7.3).</summary>
public sealed class LinkExtractorTests
{
    [Fact]
    public void Pattern_is_the_normative_one()
    {
        Assert.Equal("""(?:pr|comment|group)://[^\s<>()\[\]"'`]+""", LinkExtractor.Pattern);
    }

    [Fact]
    public void Extracts_markdown_links_in_order()
    {
        IReadOnlyList<string> links = LinkExtractor.Extract("See [a](comment://cm1) and [b](group://g1), then [c](pr://o/r/1@2222222222222222222222222222222222222222/x.cs#L3).");

        Assert.Equal(["comment://cm1", "group://g1", "pr://o/r/1@2222222222222222222222222222222222222222/x.cs#L3"], links);
    }

    [Fact]
    public void Trailing_punctuation_is_not_stripped()
    {
        Assert.Equal(["comment://cm1."], LinkExtractor.Extract("A bare comment://cm1."));
        Assert.Equal(["group://g1,", "comment://cm2;"], LinkExtractor.Extract("group://g1, comment://cm2;"));
    }

    [Fact]
    public void Links_inside_code_spans_and_fences_are_extracted()
    {
        Assert.Equal(["group://g1", "comment://cm1"], LinkExtractor.Extract("`group://g1`\n```\ncomment://cm1\n```"));
    }

    [Theory]
    [InlineData("<group://g1>", "group://g1")]
    [InlineData("(group://g1)", "group://g1")]
    [InlineData("[group://g1]", "group://g1")]
    [InlineData("\"group://g1\"", "group://g1")]
    [InlineData("'group://g1'", "group://g1")]
    [InlineData("group://g1\tx", "group://g1")]
    [InlineData("group://g1 x", "group://g1")]
    public void Delimiters_end_a_link(string body, string expected)
    {
        Assert.Equal([expected], LinkExtractor.Extract(body));
    }

    [Theory]
    [InlineData("no links here")]
    [InlineData("https://example.com/x")]
    [InlineData("pr:/x comment:/y")]
    [InlineData("PR://o/r/1@a/x")]
    [InlineData("pr://")]
    public void Finds_nothing_without_a_scheme_match(string body)
    {
        Assert.Empty(LinkExtractor.Extract(body));
    }

    [Fact]
    public void Embedded_scheme_inside_a_word_is_still_matched()
    {
        // The pattern has no word boundary, so "xpr://a" contains a match. That is the spec.
        Assert.Equal(["pr://a"], LinkExtractor.Extract("xpr://a"));
    }

    [Fact]
    public void Repeats_are_kept()
    {
        Assert.Equal(["group://g1", "group://g1"], LinkExtractor.Extract("group://g1 group://g1"));
    }

    [Fact]
    public void Example_comment_bodies_declare_every_extracted_link()
    {
        // INV-LNK-2 on the committed example, and every extracted link parses.
        PrStory story = PrToolJson.ReadPrStory(TestRepo.ReadSchemaBytes("examples/prstory.example.json"));

        foreach (Comment comment in story.Comments)
        {
            IReadOnlyList<string> extracted = LinkExtractor.Extract(comment.BodyMarkdown);
            Assert.NotEmpty(extracted);
            Assert.All(extracted, link => Assert.Contains(link, comment.Links));
            Assert.All(comment.Links, link => Assert.True(Link.TryParse(link, out _, out _), link));
        }
    }
}
