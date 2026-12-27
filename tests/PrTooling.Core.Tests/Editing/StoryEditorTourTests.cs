using System.Text.Json.Nodes;
using PrTooling.Core.Editing;
using PrTooling.Core.Json;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;

namespace PrTooling.Core.Tests.Editing;

/// <summary>The <c>addTour</c> and <c>removeTour</c> operations (rabbit holes): strict input, one place for source normalisation, schema version bump.</summary>
public sealed class StoryEditorTourTests
{
    private const string Sha = "3333333333333333333333333333333333333333";

    private static PrStory Load() =>
        PrToolJson.ReadPrStory(File.ReadAllBytes(Path.Combine(TestRepo.Root, "fixtures", "synthetic", "viewer", "stories", "example-org", "example-repo", "42", "story.json")));

    private static StoryEditor.Result Edit(PrStory story, string ops) => StoryEditor.Apply(story, JsonNode.Parse(ops));

    private static string Add(string tourJson) => $$"""[{"op":"addTour","tour":{{tourJson}}}]""";

    private const string Trail = """
        {"id":"rh1","title":"Follow Create","summary":"how it flows","groupId":"g-src",
         "origin":{"path":"src/Widgets/WidgetService.cs","side":"head","startLine":12,"endLine":12},
         "steps":[
           {"anchor":{"path":"src/Widgets/WidgetService.cs","side":"head","startLine":12,"endLine":13},"note":"start"},
           {"anchor":{"path":"lib/x.cs","side":"head","startLine":1,"endLine":3,"source":{"owner":"Other-Org","repo":"Other-Repo","sha":"3333333333333333333333333333333333333333"}},"depth":1,"note":"deeper"},
           {"commentId":"cm1","depth":0}]}
        """;

    [Fact]
    public void A_valid_trail_is_added_with_depth_note_origin_and_the_version_is_raised_to_1_2()
    {
        PrStory before = Load();
        Assert.Equal("1.1", before.SchemaVersion);

        StoryEditor.Result r = Edit(before, Add(Trail));

        Assert.True(r.Ok, r.Error);
        Assert.Equal("1.2", r.Story!.SchemaVersion);
        Assert.Equal(["t1", "rh1"], r.Story.Tours.Select(t => t.Id));
        Tour added = r.Story.Tours[1];
        Assert.Equal("g-src", added.GroupId);
        Assert.Equal(12, added.Origin!.StartLine);
        Assert.Equal([null, 1, 0], added.Steps.Select(s => s.Depth));
        Assert.Equal("deeper", added.Steps[1].Note);
        Assert.Equal("cm1", added.Steps[2].CommentId);
        Assert.Single(before.Tours);
    }

    [Fact]
    public void The_result_round_trips_through_the_canonical_writer()
    {
        PrStory story = Edit(Load(), Add(Trail)).Story!;

        byte[] bytes = PrToolJson.WriteCanonical(story);
        PrStory again = PrToolJson.ReadPrStory(bytes);

        Assert.Equal(bytes, PrToolJson.WriteCanonical(again));
        Assert.Equal("Other-Org".ToLowerInvariant(), again.Tours[1].Steps[1].Anchor!.Source!.Owner);
    }

    [Fact]
    public void Source_owner_and_repo_are_lower_cased_on_the_origin_and_on_step_anchors_but_the_sha_and_path_are_not_changed()
    {
        const string tour = """
            {"id":"rh2","title":"t",
             "origin":{"path":"Lib/X.cs","side":"head","startLine":1,"endLine":1,"source":{"owner":"AbC","repo":"DeF","sha":"3333333333333333333333333333333333333333"}},
             "steps":[{"anchor":{"path":"Lib/X.cs","side":"head","startLine":1,"endLine":1,"source":{"owner":"AbC","repo":"DeF","sha":"3333333333333333333333333333333333333333"}}}]}
            """;

        Tour t = Edit(Load(), Add(tour)).Story!.Tours[1];

        Assert.Equal(("abc", "def", Sha), (t.Origin!.Source!.Owner, t.Origin.Source.Repo, t.Origin.Source.Sha));
        Assert.Equal(("abc", "def"), (t.Steps[0].Anchor!.Source!.Owner, t.Steps[0].Anchor!.Source!.Repo));
        Assert.Equal("Lib/X.cs", t.Steps[0].Anchor!.Path);
    }

    [Fact]
    public void The_version_is_never_lowered_and_edits_without_a_tour_keep_it()
    {
        PrStory at12 = Load() with { SchemaVersion = "1.2" };
        Assert.Equal("1.2", Edit(at12, Add(Trail)).Story!.SchemaVersion);
        Assert.Equal("1.2", Edit(at12, """[{"op":"removeTour","id":"t1"}]""").Story!.SchemaVersion);
        Assert.Equal("1.1", Edit(Load(), """[{"op":"removeTour","id":"t1"}]""").Story!.SchemaVersion);
        Assert.Equal("1.1", Edit(Load(), """[{"op":"reclassify","changeIds":["c1"],"class":"trivial"}]""").Story!.SchemaVersion);
    }

    [Theory]
    [InlineData("""[{"op":"addTour","tour":{"id":"a","title":"t","steps":[]},"extra":1}]""", "unknown property")]
    [InlineData("""[{"op":"addTour"}]""", "tour object")]
    [InlineData("""[{"op":"addTour","tour":[]}]""", "tour object")]
    [InlineData("""[{"op":"addTour","tour":{"id":"a","title":"t","steps":[],"bogus":1}}]""", "not a valid tour object")]
    [InlineData("""[{"op":"addTour","tour":{"id":"a","steps":[]}}]""", "not a valid tour object")]
    [InlineData("""[{"op":"addTour","tour":{"id":"a","title":"t","steps":[{"commentId":"cm1","groupId":"g0"}]}}]""", "not a valid tour object")]
    [InlineData("""[{"op":"addTour","tour":{"id":"a","title":"t","steps":[{"depth":1}]}}]""", "not a valid tour object")]
    [InlineData("""[{"op":"addTour","tour":{"id":"a","title":"t","steps":[{"commentId":"cm1","extra":1}]}}]""", "not a valid tour object")]
    [InlineData("""[{"op":"addTour","tour":{"id":"a","title":"t","steps":[{"anchor":{"path":"a","side":"head","source":{"owner":"o","repo":"r","sha":"s","x":1}}}]}}]""", "not a valid tour object")]
    [InlineData("""[{"op":"addTour","tour":{"id":"1bad","title":"t","steps":[]}}]""", "not a valid id")]
    [InlineData("""[{"op":"addTour","tour":{"id":"t1","title":"t","steps":[]}}]""", "already exists")]
    [InlineData("""[{"op":"removeTour","id":"nope"}]""", "does not exist")]
    [InlineData("""[{"op":"removeTour"}]""", "\"id\" is required")]
    [InlineData("""[{"op":"removeTour","id":"t1","x":1}]""", "unknown property")]
    public void Bad_input_is_refused_with_an_error_and_no_story(string ops, string expected)
    {
        StoryEditor.Result r = Edit(Load(), ops);

        Assert.False(r.Ok);
        Assert.Null(r.Story);
        Assert.Contains(expected, r.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_duplicate_id_inside_one_edit_is_refused_and_remove_then_add_of_the_same_id_works()
    {
        string twice = """[{"op":"addTour","tour":{"id":"a","title":"t","steps":[]}},{"op":"addTour","tour":{"id":"a","title":"u","steps":[]}}]""";
        Assert.Contains("operation 1", Edit(Load(), twice).Error, StringComparison.Ordinal);

        string swap = """[{"op":"removeTour","id":"t1"},{"op":"addTour","tour":{"id":"t1","title":"new","steps":[]}}]""";
        Assert.Equal("new", Assert.Single(Edit(Load(), swap).Story!.Tours).Title);
    }

    [Fact]
    public void A_tour_error_never_quotes_the_document_text()
    {
        StoryEditor.Result r = Edit(Load(), """[{"op":"addTour","tour":{"id":"a","title":"t","steps":[],"SECRET-KEY-NAME":1}}]""");

        Assert.DoesNotContain("SECRET-KEY-NAME", r.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void An_added_tour_follows_a_later_group_merge_in_the_same_edit()
    {
        string ops = """[{"op":"addTour","tour":{"id":"a","title":"t","steps":[{"groupId":"g-docs"}]}},{"op":"mergeGroups","from":["g-docs"],"into":"g-tests"}]""";

        Assert.Equal("g-tests", Edit(Load(), ops).Story!.Tours.Single(t => t.Id == "a").Steps[0].GroupId);
    }

    [Fact]
    public void The_validators_line_count_and_the_shared_text_line_rule_are_the_same_function()
    {
        foreach (string text in new[] { string.Empty, "a", "a\n", "\n", "\n\n", "a\n\nb", "a\r\nb\r\n", "x\n\ny\n" })
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
            Assert.Equal(DocumentStages.LineCount(bytes), TextLines.Count(bytes));
        }

        Assert.Equal(0, TextLines.Count([]));
        Assert.Equal(1, TextLines.Count("a"u8));
        Assert.Equal(1, TextLines.Count("a\n"u8));
        Assert.Equal(2, TextLines.Count("\n\n"u8));
    }
}
