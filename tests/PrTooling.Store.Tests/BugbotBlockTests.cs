using PrTooling.Store.Partition;

namespace PrTooling.Store.Tests;

/// <summary>Bugbot stripping (WI-06 "Also"; T-EV-2). Fails closed on every shape it does not understand (RA-3).</summary>
public sealed class BugbotBlockTests
{
    private const string Start = "<!-- CURSOR_SUMMARY -->";
    private const string End = "<!-- /CURSOR_SUMMARY -->";

    [Fact]
    public void A_body_without_markers_is_unchanged()
    {
        Assert.Equal(("Plain body.\n", BugbotStripOutcome.NoBlock), BugbotBlock.Strip("Plain body.\n"));
    }

    [Fact]
    public void A_terminated_block_is_removed()
    {
        Assert.Equal(("Intro.\n\n\nOutro.", BugbotStripOutcome.Stripped), BugbotBlock.Strip($"Intro.\n{Start}\nBot.\n{End}\n\nOutro."));
    }

    [Fact]
    public void Two_blocks_are_both_removed()
    {
        Assert.Equal(("A\nB\nC", BugbotStripOutcome.Stripped), BugbotBlock.Strip($"A\n{Start}x{End}B\n{Start}y{End}C"));
    }

    [Fact]
    public void An_unterminated_block_is_removed_to_the_end()
    {
        Assert.Equal(("Intro.", BugbotStripOutcome.Unterminated), BugbotBlock.Strip($"Intro.\n{Start}\nBot text with no end"));
    }

    [Fact]
    public void An_unterminated_second_block_is_removed_to_the_end()
    {
        Assert.Equal(("A\nB", BugbotStripOutcome.Unterminated), BugbotBlock.Strip($"A\n{Start}x{End}B\n{Start}rest"));
    }

    [Fact]
    public void An_end_marker_without_a_start_removes_everything_before_it()
    {
        Assert.Equal(("Kept.", BugbotStripOutcome.Unrecognised), BugbotBlock.Strip($"Bot text whose start was edited out\n{End}Kept."));
    }

    [Theory]
    [InlineData("<!--CURSOR_SUMMARY-->", "<!--/CURSOR_SUMMARY-->")]
    [InlineData("<!--  cursor_summary  -->", "<!-- / Cursor_Summary -->")]
    [InlineData("<!--\nCURSOR_SUMMARY\n-->", "<!--\n/CURSOR_SUMMARY\n-->")]
    public void Marker_spelling_variants_are_recognised(string start, string end)
    {
        Assert.Equal(("A", BugbotStripOutcome.Stripped), BugbotBlock.Strip($"A\n{start}x{end}"));
    }
}
