using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Json;

/// <summary>
/// WI-03 acceptance (a): docs/schema/examples/*.json round-trip to their canonical form. The
/// canonical form is a fixed point, and it carries exactly the same JSON values as the hand-written
/// example (only layout and property order may differ).
/// </summary>
public sealed class ExampleRoundTripTests
{
    [Fact]
    public void PrStory_example_round_trips_to_a_canonical_fixed_point()
    {
        byte[] original = TestRepo.ReadSchemaBytes("examples/prstory.example.json");

        byte[] canonical = PrToolJson.WriteCanonical(PrToolJson.ReadPrStory(original));
        byte[] again = PrToolJson.WriteCanonical(PrToolJson.ReadPrStory(canonical));

        Assert.Equal(canonical, again);
        AssertSameJsonValue(original, canonical);
    }

    [Fact]
    public void ReviewState_example_round_trips_to_a_canonical_fixed_point()
    {
        byte[] original = TestRepo.ReadSchemaBytes("examples/reviewstate.example.json");

        byte[] canonical = PrToolJson.WriteCanonical(PrToolJson.ReadReviewState(original));
        byte[] again = PrToolJson.WriteCanonical(PrToolJson.ReadReviewState(canonical));

        Assert.Equal(canonical, again);
        AssertSameJsonValue(original, canonical);
    }

    [Fact]
    public void PrStory_example_reads_into_the_expected_model()
    {
        PrStory story = PrToolJson.ReadPrStory(TestRepo.ReadSchemaBytes("examples/prstory.example.json"));

        Assert.Equal("1.2", story.SchemaVersion);
        Assert.Equal("example-org", story.PrRef.Owner);
        Assert.Equal(42, story.PrRef.Number);
        Assert.Equal(ProducerKind.RetroAuthor, story.Producer.Kind);
        Assert.Null(story.Producer.RedactionPolicyVersion);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero), story.GeneratedAt);
        Assert.Equal(6, story.Changes.Count);
        Assert.Equal(Side.Base, story.Changes[1].Selection![0].Side);
        Assert.Equal(ChangeClass.Trivial, story.Changes[5].Class);
        Assert.Equal(ChangeKind.Rename, story.Changes[5].Kind);
        Assert.Null(story.Changes[5].Anchor.StartLine);
        Assert.Equal("Example.Widgets.WidgetService.Create(string)", story.Changes[0].Anchor.Symbol);
        Assert.Equal("g0", story.Groups[1].ParentId);
        Assert.Equal(["c6"], story.UngroupedChangeIds);
        Assert.Equal("cm1", story.Comments[1].InReplyToId);
        Assert.Equal(ActorKind.Human, story.Comments[1].Author.Kind);
        Assert.Equal("g0", story.Tours[0].GroupId);
        Assert.Equal("src/Widgets/WidgetService.cs", story.Tours[0].Origin!.Path);
        Assert.NotNull(story.Tours[0].Summary);
        Assert.Equal("g0", story.Tours[0].Steps[0].GroupId);
        Assert.Equal("cm1", story.Tours[0].Steps[1].CommentId);
        Assert.Equal([0, 1, 2, 0], story.Tours[0].Steps.Select(s => s.Depth!.Value));
        Assert.Null(story.Tours[0].Steps[1].Note);
        Assert.Equal(1, story.Tours[0].Steps[2].Anchor!.StartLine);
        Assert.Equal(22, story.Tours[0].Steps[3].Anchor!.StartLine);
    }

    [Fact]
    public void Canonical_example_keeps_the_original_timestamps_and_text_verbatim()
    {
        string canonical = Encoding.UTF8.GetString(
            PrToolJson.WriteCanonical(PrToolJson.ReadPrStory(TestRepo.ReadSchemaBytes("examples/prstory.example.json"))));

        Assert.Contains("\"generatedAt\": \"2026-12-09T12:00:00Z\"", canonical, StringComparison.Ordinal);

        // Minimal escaping: apostrophes stay literal rather than '.
        Assert.Contains("[the agent's note](comment://cm1)", canonical, StringComparison.Ordinal);
    }

    private static void AssertSameJsonValue(byte[] expected, byte[] actual)
    {
        JsonNode? e = JsonNode.Parse(expected);
        JsonNode? a = JsonNode.Parse(actual);
        Assert.True(JsonNode.DeepEquals(e, a), "Canonical output must carry the same JSON value as the example.");
    }
}
