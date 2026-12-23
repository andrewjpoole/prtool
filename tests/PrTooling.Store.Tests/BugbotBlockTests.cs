using PrTooling.Store.Partition;

namespace PrTooling.Store.Tests;

/// <summary>
/// Bugbot stripping (WI-06 "Also"; T-EV-2). Fails closed on every shape it does not understand
/// (RA-3; Faramir WI-06 B1, Elrond WI-06 R1): the body becomes null and the outcome is Unrecognised.
/// </summary>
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
    public void A_start_after_the_last_end_is_removed_to_the_end()
    {
        // Start-after-last-end: the earlier block is well formed, the trailing one is unterminated.
        Assert.Equal(("A\nB", BugbotStripOutcome.Unterminated), BugbotBlock.Strip($"A\n{Start}x{End}B\n{Start}rest LEAK"));
    }

    public static TheoryData<string, string> UnrecognisedShapes() => new()
    {
        // Faramir B1 probe: an end marker after a completed block.
        { "end after a completed block (Faramir B1)", $"pre {Start} s1 {End} LEAK_MID {End} tail" },

        // Elrond R1 probes, with S = start and E = end.
        { "A S x E B E C (Elrond R1)", $"A {Start} x {End} B {End} C" },
        { "S a S b E c E D (Elrond R1, nested)", $"{Start} a {Start} b {End} LEAK_C {End} D" },
        { "A E x S y E B (Elrond R1, orphan end first)", $"A {End} x {Start} y {End} B" },

        // Faramir B1 nested probe.
        { "nested start (Faramir B1)", $"<S> {Start} a {Start} b {End} LEAK_C {End}" },

        // Isolates the orphan-end rule from every other rule: one marker, an end, no start.
        { "lone end marker", $"Bot text whose start was edited out\n{End}Kept." },

        // Isolates the nested-start rule: two starts and no end (so no end-marker rule applies).
        { "start inside an open block, no end", $"A {Start} x {Start} LEAK" },

        // Isolates the residual-name check with no recognised marker at all.
        { "malformed marker only", "A <!-- CURSOR_SUMMARY -> LEAK" },

        // Isolates the residual-name check after a well-formed strip: two fragments join into a
        // marker once the block between them is removed.
        { "fragments that join into a marker", $"<!-- CURSOR{Start}x{End}_SUMMARY --> LEAK" },

        // Elrond WI-06 N4: both residual-name checks ignore case. Lower case pins each of them.
        { "malformed marker only, lower case", "A <!-- cursor_summary -> LEAK" },
        { "fragments that join into a marker, lower case", $"<!-- cursor{Start}x{End}_summary --> LEAK" },
    };

    [Theory]
    [MemberData(nameof(UnrecognisedShapes))]
    public void An_unrecognised_shape_drops_the_whole_body(string shape, string body)
    {
        (string? kept, BugbotStripOutcome outcome) = BugbotBlock.Strip(body);
        Assert.True(kept is null, $"{shape}: kept '{kept}'");
        Assert.Equal(BugbotStripOutcome.Unrecognised, outcome);
    }

    [Theory]
    [InlineData("<!--CURSOR_SUMMARY-->", "<!--/CURSOR_SUMMARY-->")]
    [InlineData("<!--  cursor_summary  -->", "<!-- / Cursor_Summary -->")]
    [InlineData("<!--\nCURSOR_SUMMARY\n-->", "<!--\n/CURSOR_SUMMARY\n-->")]
    public void Marker_spelling_variants_are_recognised(string start, string end)
    {
        Assert.Equal(("A", BugbotStripOutcome.Stripped), BugbotBlock.Strip($"A\n{start}x{end}"));
    }

    [Fact]
    public void Kept_text_never_contains_a_marker_or_the_marker_name()
    {
        // A property over every arrangement of up to five markers and text tokens: whatever is kept
        // holds no marker name, and a non-null result only comes from the understood shape.
        string[] tokens = [Start, End, "t"];
        foreach (string body in Arrangements(tokens, 5))
        {
            (string? kept, BugbotStripOutcome outcome) = BugbotBlock.Strip(body);
            if (kept is not null)
            {
                Assert.DoesNotContain(BugbotBlock.MarkerName, kept, StringComparison.OrdinalIgnoreCase);
                Assert.NotEqual(BugbotStripOutcome.Unrecognised, outcome);
            }
        }
    }

    private static IEnumerable<string> Arrangements(string[] tokens, int maxLength)
    {
        var current = new List<string> { string.Empty };
        for (int length = 0; length < maxLength; length++)
        {
            var next = new List<string>();
            foreach (string prefix in current)
            {
                foreach (string token in tokens)
                {
                    next.Add(prefix + token);
                }
            }

            foreach (string body in next)
            {
                yield return body;
            }

            current = next;
        }
    }
}
