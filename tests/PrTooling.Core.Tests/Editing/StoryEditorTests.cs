using System.Text.Json.Nodes;
using PrTooling.Core.Editing;
using PrTooling.Core.Json;
using PrTooling.Core.Model;
using ModelGroup = PrTooling.Core.Model.Group;

namespace PrTooling.Core.Tests.Editing;

/// <summary>Group and change-metadata edit operations over the committed synthetic viewer story (g0 with children g1/g2, g-src, g-tests, g-docs, c6 ungrouped, tour t1 on g0).</summary>
public sealed class StoryEditorTests
{
    private static PrStory Load() =>
        PrToolJson.ReadPrStory(File.ReadAllBytes(Path.Combine(TestRepo.Root, "fixtures", "synthetic", "viewer", "stories", "example-org", "example-repo", "42", "story.json")));

    private static StoryEditor.Result Edit(PrStory story, string ops) => StoryEditor.Apply(story, JsonNode.Parse(ops));

    private static PrStory Ok(string ops)
    {
        StoryEditor.Result r = Edit(Load(), ops);
        Assert.True(r.Ok, r.Error);
        return r.Story!;
    }

    private static string Fails(string ops)
    {
        StoryEditor.Result r = Edit(Load(), ops);
        Assert.False(r.Ok);
        Assert.Null(r.Story);
        return r.Error!;
    }

    private static string[] Placed(PrStory s) =>
        [.. s.Groups.SelectMany(g => g.ChangeIds).Concat(s.UngroupedChangeIds).Order(StringComparer.Ordinal)];

    private static void AssertSamePlacement(PrStory before, PrStory after) => Assert.Equal(Placed(before), Placed(after));

    [Fact]
    public void Move_changes_to_a_group_and_to_ungrouped_keeps_every_change_in_exactly_one_place()
    {
        PrStory before = Load();
        PrStory after = Ok("""[{"op":"moveChanges","changeIds":["c104","c6"],"to":"g-src"},{"op":"moveChanges","changeIds":["c100"]}]""");
        Assert.Contains("c104", after.Groups.Single(g => g.Id == "g-src").ChangeIds);
        Assert.Contains("c6", after.Groups.Single(g => g.Id == "g-src").ChangeIds);
        Assert.Contains("c100", after.UngroupedChangeIds);
        Assert.DoesNotContain("c100", after.Groups.Single(g => g.Id == "g-src").ChangeIds);
        Assert.DoesNotContain("c6", after.UngroupedChangeIds);
        AssertSamePlacement(before, after);
        Assert.Equal(before.Changes.Select(c => (c.Id, c.HunkRef, c.Anchor)), after.Changes.Select(c => (c.Id, c.HunkRef, c.Anchor)));
    }

    [Fact]
    public void The_input_story_is_not_modified()
    {
        PrStory before = Load();
        string json = System.Text.Encoding.UTF8.GetString(PrToolJson.WriteCanonical(before));
        _ = Edit(before, """[{"op":"deleteGroup","id":"g-docs","into":"g-src"},{"op":"reclassify","changeIds":["c1"],"class":"trivial"}]""");
        Assert.Equal(json, System.Text.Encoding.UTF8.GetString(PrToolJson.WriteCanonical(before)));
    }

    [Fact]
    public void Create_group_moves_listed_changes_and_gets_a_generated_id_and_last_order()
    {
        PrStory after = Ok("""[{"op":"createGroup","title":"Odds and ends","changeIds":["c6","c104"]}]""");
        ModelGroup created = after.Groups.Single(g => g.Title == "Odds and ends");
        Assert.Equal(["c6", "c104"], created.ChangeIds);
        Assert.Null(created.ParentId);
        Assert.Equal(4, created.Order);
        Assert.Empty(after.UngroupedChangeIds);
        Assert.DoesNotContain("c104", after.Groups.Single(g => g.Id == "g-docs").ChangeIds);
    }

    [Fact]
    public void Create_group_with_a_taken_or_invalid_id_fails()
    {
        Assert.Contains("already exists", Fails("""[{"op":"createGroup","id":"g-src","title":"x","changeIds":["c6"]}]"""));
        Assert.Contains("not a valid id", Fails("""[{"op":"createGroup","id":"bad id","title":"x","changeIds":["c6"]}]"""));
    }

    [Fact]
    public void An_empty_group_that_is_filled_by_a_later_operation_is_fine_but_one_left_empty_fails()
    {
        PrStory after = Ok("""[{"op":"createGroup","id":"new1","title":"New"},{"op":"moveChanges","changeIds":["c6"],"to":"new1"}]""");
        Assert.Equal(["c6"], after.Groups.Single(g => g.Id == "new1").ChangeIds);
        Assert.Contains("no change and no child", Fails("""[{"op":"createGroup","id":"new1","title":"New"}]"""));
        Assert.Contains("no change and no child", Fails("""[{"op":"moveChanges","changeIds":["c102","c105","c108","c111","c117","c120"],"to":"g-src"}]"""));
    }

    [Fact]
    public void Update_group_changes_text_and_null_clears_optional_fields()
    {
        PrStory after = Ok("""[{"op":"updateGroup","id":"g-src","title":"Handlers!","summary":"s","rationale":null}]""");
        ModelGroup g = after.Groups.Single(x => x.Id == "g-src");
        Assert.Equal("Handlers!", g.Title);
        Assert.Equal("s", g.Summary);
        Assert.Null(g.Rationale);
        Assert.Contains("is required", Fails("""[{"op":"updateGroup","id":"g-src","title":""}]"""));
    }

    [Fact]
    public void Move_group_reparents_appends_last_and_refuses_cycles()
    {
        PrStory after = Ok("""[{"op":"moveGroup","id":"g-tests","parentId":"g-src"}]""");
        ModelGroup g = after.Groups.Single(x => x.Id == "g-tests");
        Assert.Equal("g-src", g.ParentId);
        Assert.Equal(0, g.Order);
        Assert.Contains("own descendant", Fails("""[{"op":"moveGroup","id":"g0","parentId":"g1"}]"""));
        Assert.Contains("own descendant", Fails("""[{"op":"moveGroup","id":"g0","parentId":"g0"}]"""));
        PrStory top = Ok("""[{"op":"moveGroup","id":"g1"}]""");
        Assert.Null(top.Groups.Single(x => x.Id == "g1").ParentId);
        Assert.Equal(4, top.Groups.Single(x => x.Id == "g1").Order);
    }

    [Fact]
    public void Reorder_sets_exactly_the_sibling_order_and_rejects_partial_lists()
    {
        PrStory after = Ok("""[{"op":"reorderGroups","ids":["g-docs","g-tests","g-src","g0"]}]""");
        Assert.Equal(["g-docs", "g-tests", "g-src", "g0"], after.Groups.Where(g => g.ParentId is null).OrderBy(g => g.Order).Select(g => g.Id));
        Assert.Contains("exactly the sibling", Fails("""[{"op":"reorderGroups","ids":["g-docs","g-tests"]}]"""));
        PrStory children = Ok("""[{"op":"reorderGroups","parentId":"g0","ids":["g2","g1"]}]""");
        Assert.Equal(["g2", "g1"], children.Groups.Where(g => g.ParentId == "g0").OrderBy(g => g.Order).Select(g => g.Id));
    }

    [Fact]
    public void Merge_moves_changes_and_children_into_the_target_and_remaps_tour_steps()
    {
        PrStory before = Load();
        PrStory after = Ok("""[{"op":"mergeGroups","from":["g-tests","g-docs"],"into":"g-src"}]""");
        Assert.DoesNotContain(after.Groups, g => g.Id is "g-tests" or "g-docs");
        Assert.Equal(12 + 6 + 4, after.Groups.Single(g => g.Id == "g-src").ChangeIds.Count);
        AssertSamePlacement(before, after);

        PrStory tourRemap = Ok("""[{"op":"mergeGroups","from":["g0"],"into":"g-src"}]""");
        Assert.Equal("g-src", tourRemap.Tours.Single().Steps[0].GroupId);
        Assert.Equal(["g1", "g2"], tourRemap.Groups.Where(g => g.ParentId == "g-src").OrderBy(g => g.Order).Select(g => g.Id));
    }

    [Fact]
    public void Merge_into_a_descendant_or_into_one_of_the_sources_fails()
    {
        Assert.Contains("own descendant", Fails("""[{"op":"mergeGroups","from":["g0"],"into":"g1"}]"""));
        Assert.Contains("must not be one of", Fails("""[{"op":"mergeGroups","from":["g-src","g-docs"],"into":"g-src"}]"""));
    }

    [Fact]
    public void Split_moves_listed_direct_changes_to_a_new_sibling_placed_right_after_the_source()
    {
        PrStory after = Ok("""[{"op":"splitGroup","id":"g-src","title":"Second half","changeIds":["c115","c116","c118","c121"],"newId":"g-src2"}]""");
        Assert.Equal(["g-src", "g-src2"], after.Groups.Where(g => g.ParentId is null).OrderBy(g => g.Order).Select(g => g.Id).Where(id => id.StartsWith("g-src", StringComparison.Ordinal)));
        Assert.Equal(["c115", "c116", "c118", "c121"], after.Groups.Single(g => g.Id == "g-src2").ChangeIds);
        Assert.Equal(8, after.Groups.Single(g => g.Id == "g-src").ChangeIds.Count);
        Assert.Equal([0, 1, 2, 3, 4], after.Groups.Where(g => g.ParentId is null).Select(g => g.Order).Order());
        Assert.Contains("not a direct member", Fails("""[{"op":"splitGroup","id":"g-src","title":"x","changeIds":["c6"]}]"""));
        Assert.Contains("no change and no child", Fails("""[{"op":"splitGroup","id":"g-docs","title":"x","changeIds":["c104","c109","c114","c119"]}]"""));
    }

    [Fact]
    public void Delete_moves_changes_and_children_to_into_or_to_the_parent_and_ungroups_at_the_top()
    {
        PrStory before = Load();
        PrStory into = Ok("""[{"op":"deleteGroup","id":"g-docs","into":"g-tests"}]""");
        Assert.Contains("c104", into.Groups.Single(g => g.Id == "g-tests").ChangeIds);
        AssertSamePlacement(before, into);

        PrStory toParent = Ok("""[{"op":"deleteGroup","id":"g1"}]""");
        Assert.Contains("c1", toParent.Groups.Single(g => g.Id == "g0").ChangeIds);

        PrStory top = Ok("""[{"op":"deleteGroup","id":"g-docs"}]""");
        Assert.Contains("c104", top.UngroupedChangeIds);
        AssertSamePlacement(before, top);
    }

    [Fact]
    public void Delete_of_a_group_a_tour_uses_needs_a_target_group()
    {
        Assert.Contains("tour", Fails("""[{"op":"deleteGroup","id":"g0"}]"""));
        PrStory ok = Ok("""[{"op":"deleteGroup","id":"g0","into":"g-src"}]""");
        Assert.Equal("g-src", ok.Tours.Single().Steps[0].GroupId);
    }

    [Fact]
    public void Reclassify_and_update_change_touch_only_metadata()
    {
        PrStory before = Load();
        PrStory after = Ok("""[{"op":"reclassify","changeIds":["c1","c2"],"class":"trivial"},{"op":"updateChange","id":"c100","reason":null,"tags":["docs","x-my-tag"]}]""");
        Assert.Equal(ChangeClass.Trivial, after.Changes.Single(c => c.Id == "c1").Class);
        Change c100 = after.Changes.Single(c => c.Id == "c100");
        Assert.Null(c100.Reason);
        Assert.Equal(["docs", "x-my-tag"], c100.Tags);
        Assert.Equal(
            before.Changes.Select(c => (c.Id, c.HunkRef, c.Selection, c.Kind, c.Anchor, c.MoveCounterpartId)),
            after.Changes.Select(c => (c.Id, c.HunkRef, c.Selection, c.Kind, c.Anchor, c.MoveCounterpartId)));
        Assert.Contains("must be significant", Fails("""[{"op":"reclassify","changeIds":["c1"],"class":"minor"}]"""));
        Assert.Contains("not a schema tag", Fails("""[{"op":"updateChange","id":"c1","tags":["free text"]}]"""));
        Assert.Contains("not a schema tag", Fails("""[{"op":"updateChange","id":"c1","tags":["docs","docs"]}]"""));
    }

    [Fact]
    public void Malformed_operations_are_refused_with_the_operation_index()
    {
        Assert.Contains("operation 1: unknown op", Fails("""[{"op":"reclassify","changeIds":["c1"],"class":"trivial"},{"op":"explode"}]"""));
        Assert.Contains("unknown property", Fails("""[{"op":"moveChanges","changeIds":["c1"],"to":"g-src","hunkRef":"h1-x"}]"""));
        Assert.Contains("does not exist", Fails("""[{"op":"moveChanges","changeIds":["nope"],"to":"g-src"}]"""));
        Assert.Contains("does not exist", Fails("""[{"op":"moveChanges","changeIds":["c1"],"to":"nope"}]"""));
        Assert.Contains("twice", Fails("""[{"op":"moveChanges","changeIds":["c1","c1"],"to":"g-src"}]"""));
        Assert.Contains("must be a JSON array", Fails("""{"op":"moveChanges"}"""));
        Assert.Contains("empty", Fails("[]"));
        Assert.Contains("not an object", Fails("[1]"));
    }

    [Fact]
    public void Hostile_text_in_an_error_is_bounded_and_has_no_control_characters()
    {
        string error = Fails("""[{"op":"deleteGroup","id":"a\u001b[31mred\u202e-and-a-very-long-tail-aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]""");
        Assert.DoesNotContain('\u001b', error);
        Assert.True(error.Length < 200);
    }

    [Fact]
    public void A_failing_operation_leaves_nothing_applied()
    {
        StoryEditor.Result r = Edit(Load(), """[{"op":"reclassify","changeIds":["c1"],"class":"trivial"},{"op":"moveChanges","changeIds":["nope"],"to":"g-src"}]""");
        Assert.False(r.Ok);
        Assert.Null(r.Story);
    }

    [Fact]
    public void Edited_stories_round_trip_through_the_canonical_writer()
    {
        PrStory after = Ok("""[{"op":"splitGroup","id":"g-src","title":"Second half","changeIds":["c115","c116"]},{"op":"mergeGroups","from":["g-docs"],"into":"g-tests"}]""");
        PrStory again = PrToolJson.ReadPrStory(PrToolJson.WriteCanonical(after));
        Assert.Equal(after.Groups.Select(g => (g.Id, g.Order, g.ParentId)), again.Groups.Select(g => (g.Id, g.Order, g.ParentId)));
    }
}
