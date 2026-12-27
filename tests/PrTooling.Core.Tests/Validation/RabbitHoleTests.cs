using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Json;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>Schema 1.2 (rabbit holes, README §7.4): the new properties, INV-TOUR-2/3/4, INV-ANC-4 and context-file anchors.</summary>
public sealed class RabbitHoleTests
{
    private const string Head = "2222222222222222222222222222222222222222";
    private const string Other = "3333333333333333333333333333333333333333";
    private const string Store = "src/Widgets/IWidgetStore.cs";
    private const string StoreText = "namespace Example.Widgets;\n\npublic interface IWidgetStore\n{\n    Widget Find(string name);\n}\n";

    private static JsonNode Story() => JsonNode.Parse(ExampleStory)!;

    private static JsonObject Tour(JsonNode story) => story["tours"]![0]!.AsObject();

    private static JsonArray Steps(JsonNode story) => Tour(story)["steps"]!.AsArray();

    private static JsonObject Anchor(string path = Store, string side = "head", int start = 3, int end = 5) =>
        new() { ["path"] = path, ["side"] = side, ["startLine"] = start, ["endLine"] = end };

    private static JsonObject Source(string owner = "other-org", string repo = "other-repo", string sha = Other) =>
        new() { ["owner"] = owner, ["repo"] = repo, ["sha"] = sha };

    private static ValidationResult Run(JsonNode story, Func<string, string, string, string, byte[]?>? context = null) =>
        StoryValidator.Instance.Validate(Encoding.UTF8.GetBytes(story.ToJsonString()), ExampleDiff, null, null, context);

    private static byte[]? Ctx(string owner, string repo, string sha, string path, string wantOwner, string wantRepo, string wantSha) =>
        owner == wantOwner && repo == wantRepo && sha == wantSha && path == Store ? Encoding.UTF8.GetBytes(StoreText) : null;

    private static byte[]? PrRepoContext(string owner, string repo, string sha, string path) => Ctx(owner, repo, sha, path, "example-org", "example-repo", Head);

    private static byte[]? OtherRepoContext(string owner, string repo, string sha, string path) => Ctx(owner, repo, sha, path, "other-org", "other-repo", Other);

    // The example tour has four steps at depths 0, 1, 2, 0; the helpers below edit it.
    private static void SetDepths(JsonNode story, params int?[] depths)
    {
        JsonArray steps = Steps(story);
        while (steps.Count < depths.Length)
        {
            steps.Add(JsonNode.Parse(steps[0]!.ToJsonString()));
        }

        for (int i = 0; i < depths.Length; i++)
        {
            steps[i]!.AsObject().Remove("depth");
            if (depths[i] is int d)
            {
                steps[i]!["depth"] = d;
            }
        }
    }

    [Fact]
    public void The_example_with_every_rabbit_hole_field_is_valid()
    {
        Assert.Empty(Run(Story()).Violations);
    }

    [Fact]
    public void A_1_1_story_with_none_of_the_new_fields_stays_valid()
    {
        JsonNode story = Story();
        story["schemaVersion"] = "1.1";
        JsonObject tour = Tour(story);
        tour.Remove("summary");
        tour.Remove("groupId");
        tour.Remove("origin");
        foreach (JsonNode? step in Steps(story))
        {
            step!.AsObject().Remove("depth");
            step.AsObject().Remove("note");
        }

        Assert.Empty(Run(story).Violations);
    }

    // ---- schema properties ----

    public static TheoryData<string, string, bool> SchemaEdits => new()
    {
        { "tour summary at the limit", "summary:4000", true },
        { "tour summary too long", "summary:4001", false },
        { "tour summary empty", "summary:0", false },
        { "step note at the limit", "note:4000", true },
        { "step note too long", "note:4001", false },
        { "step note empty", "note:0", false },
        { "step depth 32 is allowed by the schema", "depth:32", true },
        { "step depth 33", "depth:33", false },
        { "step depth negative", "depth:-1", false },
    };

    [Theory]
    [MemberData(nameof(SchemaEdits))]
    public void New_properties_have_the_schema_limits(string description, string edit, bool schemaOk)
    {
        string[] parts = edit.Split(':');
        int value = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
        JsonNode story = Story();
        switch (parts[0])
        {
            case "summary":
                Tour(story)["summary"] = new string('a', value);
                break;
            case "note":
                Steps(story)[1]!["note"] = new string('a', value);
                break;
            default:
                SetDepths(story, 0, value);
                break;
        }

        ValidationResult result = Run(story);

        // A depth of 32 passes the schema but jumps from 0, so only INV-TOUR-2 reports.
        Assert.True(schemaOk == result.Violations.All(v => v.Code != ViolationCodes.Schema), description);
    }

    [Fact]
    public void Depth_must_be_an_integer_and_note_a_string()
    {
        JsonNode story = Story();
        Steps(story)[1]!["depth"] = 1.5;
        Steps(story)[2]!["note"] = 7;

        Assert.Contains(Run(story).Violations, v => v.Code == ViolationCodes.Schema);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("repo")]
    [InlineData("sha")]
    public void Source_needs_owner_repo_and_sha(string missing)
    {
        JsonNode story = Story();
        JsonObject source = Source();
        source.Remove(missing);
        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = source;

        Assert.Contains(Run(story, OtherRepoContext).Violations, v => v.Code == ViolationCodes.Schema);
    }

    [Theory]
    [InlineData("owner", "-bad")]
    [InlineData("owner", "a/b")]
    [InlineData("repo", "has space")]
    [InlineData("repo", "../x")]
    [InlineData("sha", "ABCDEF")]
    [InlineData("sha", "123")]
    public void Source_uses_the_pr_ref_patterns(string member, string value)
    {
        JsonNode story = Story();
        JsonObject source = Source();
        source[member] = value;
        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = source;

        Assert.Contains(Run(story, (_, _, _, _) => Encoding.UTF8.GetBytes(StoreText)).Violations, v => v.Code == ViolationCodes.Schema);
    }

    [Fact]
    public void Source_is_a_closed_object()
    {
        JsonNode story = Story();
        JsonObject source = Source();
        source["ref"] = "main";
        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = source;

        Assert.Contains(Run(story, OtherRepoContext).Violations, v => v.Code == ViolationCodes.Schema);
    }

    [Fact]
    public void A_step_with_a_depth_still_must_be_exactly_one_variant()
    {
        JsonNode story = Story();
        Steps(story)[1]!["groupId"] = "g0"; // commentId + groupId

        Assert.Contains(Run(story).Violations, v => v.Code == ViolationCodes.Schema);
    }

    // ---- INV-TOUR-2 depth ----

    [Theory]
    [InlineData(new int[] { 0 }, true)]
    [InlineData(new int[] { 0, 1, 2, 3, 0 }, true)]
    [InlineData(new int[] { 0, 1, 2, 3, 4, 2, 0, 1 }, true)] // drops by several, then dives again
    [InlineData(new int[] { 0, 0, 0 }, true)]
    [InlineData(new int[] { 1 }, false)] // first step deeper than 0
    [InlineData(new int[] { 0, 2 }, false)] // jump by two
    [InlineData(new int[] { 0, 1, 3 }, false)]
    [InlineData(new int[] { 0, 1, 2, 0, 2 }, false)] // dive by two after a pop
    public void Depth_is_a_stack(int[] depths, bool valid)
    {
        JsonNode story = Story();
        SetDepths(story, [.. depths.Select(d => (int?)d)]);
        while (Steps(story).Count > depths.Length)
        {
            Steps(story).RemoveAt(Steps(story).Count - 1);
        }

        ValidationResult result = Run(story);

        if (valid)
        {
            Assert.Empty(result.Violations);
        }
        else
        {
            AssertOnly(result, ViolationCodes.Tour2);
        }
    }

    [Fact]
    public void Absent_depth_counts_as_zero_in_both_positions()
    {
        JsonNode story = Story();
        SetDepths(story, null, 1, null, 1); // 0, 1, 0, 1

        Assert.Empty(Run(story).Violations);
    }

    [Fact]
    public void Tour_2_reports_the_offending_steps_depth()
    {
        JsonNode story = Story();
        SetDepths(story, 1, 0, 2, 2);

        ValidationResult result = Run(story);

        Assert.Equal(["/tours/0/steps/0/depth", "/tours/0/steps/2/depth"], result.Violations.Where(v => v.Code == ViolationCodes.Tour2).Select(v => v.Pointer));
    }

    [Fact]
    public void Tour_2_does_not_cascade_from_a_reported_step()
    {
        JsonNode story = Story();
        SetDepths(story, 0, 3, 4, 5); // only step 1 jumps; 4 and 5 follow its declared depth

        Violation only = Assert.Single(Run(story).Violations);
        Assert.Equal((ViolationCodes.Tour2, "/tours/0/steps/1/depth"), (only.Code, only.Pointer));
    }

    [Fact]
    public void A_depth_of_32_is_reachable_one_level_at_a_time()
    {
        JsonNode story = Story();
        SetDepths(story, [.. Enumerable.Range(0, 33).Select(i => (int?)i)]);

        Assert.Empty(Run(story).Violations);
    }

    // ---- INV-TOUR-3 groupId ----

    [Fact]
    public void Tour_group_id_must_name_a_group()
    {
        JsonNode story = Story();
        Tour(story)["groupId"] = "g99";

        Violation v = Assert.Single(Run(story).Violations);
        Assert.Equal((ViolationCodes.Tour3, "/tours/0/groupId"), (v.Code, v.Pointer));
    }

    [Fact]
    public void Tour_group_id_names_any_group_including_a_child()
    {
        JsonNode story = Story();
        Tour(story)["groupId"] = "g1";

        Assert.Empty(Run(story).Violations);
    }

    // ---- INV-TOUR-4 origin, INV-ANC-2 with context files ----

    [Fact]
    public void Origin_in_the_diff_resolves_on_either_side_without_a_lookup()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor("src/Widgets/WidgetService.cs", "base", 12, 12);

        Assert.Empty(Run(story).Violations);
    }

    [Fact]
    public void Origin_that_resolves_nowhere_is_tour_4_with_the_base_code()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor();

        ValidationResult result = Run(story);

        Assert.Equal([(ViolationCodes.Anc2, "/tours/0/origin"), (ViolationCodes.Tour4, "/tours/0/origin")], result.Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Fact]
    public void Origin_that_is_a_context_file_resolves_when_the_lookup_returns_text()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor();

        Assert.Empty(Run(story, PrRepoContext).Violations);
    }

    [Fact]
    public void A_context_step_anchor_resolves_when_the_lookup_returns_text_and_not_when_it_does_not()
    {
        JsonNode story = Story();
        Steps(story).Add(new JsonObject { ["anchor"] = Anchor(), ["depth"] = 1, ["note"] = "The store." });

        Assert.Empty(Run(story, PrRepoContext).Violations);
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour1], Run(story, (_, _, _, _) => null).Violations.Select(v => v.Code));
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour1], Run(story).Violations.Select(v => v.Code));
    }

    [Fact]
    public void The_lookup_gets_the_pr_repo_and_head_sha_for_an_anchor_without_source()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor();
        var calls = new List<(string, string, string, string)>();

        Run(story, (o, r, s, p) =>
        {
            calls.Add((o, r, s, p));
            return Encoding.UTF8.GetBytes(StoreText);
        });

        Assert.Equal([("example-org", "example-repo", Head, Store)], calls);
    }

    [Fact]
    public void The_lookup_is_not_asked_for_files_in_the_diff_nor_for_change_comment_or_link_anchors()
    {
        var calls = new List<string>();

        ValidationResult result = Run(Story(), (_, _, _, p) =>
        {
            calls.Add(p);
            return null;
        });

        Assert.Empty(result.Violations);
        Assert.Empty(calls);
    }

    [Fact]
    public void A_context_file_anchor_past_the_last_line_is_rejected()
    {
        JsonNode story = Story();
        Steps(story).Add(new JsonObject { ["anchor"] = Anchor(start: 5, end: 7), ["depth"] = 1 });

        ValidationResult result = Run(story, PrRepoContext);

        Assert.Equal([(ViolationCodes.Anc2, "/tours/0/steps/4/anchor"), (ViolationCodes.Tour1, "/tours/0/steps/4/anchor")], result.Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Fact]
    public void A_context_file_anchor_on_the_last_line_is_accepted()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor(start: 6, end: 6);

        Assert.Empty(Run(story, PrRepoContext).Violations);
    }

    [Fact]
    public void A_context_file_anchor_on_the_base_side_is_rejected_without_asking_the_lookup()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor(side: "base");
        int calls = 0;

        ValidationResult result = Run(story, (o, r, s, p) =>
        {
            calls++;
            return PrRepoContext(o, r, s, p);
        });

        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], result.Violations.Select(v => v.Code));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void A_whole_file_context_anchor_is_rejected()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = new JsonObject { ["path"] = Store, ["side"] = "head" };

        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], Run(story, PrRepoContext).Violations.Select(v => v.Code));
    }

    [Fact]
    public void An_inverted_context_anchor_is_anc_1_and_gets_no_line_count_check()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor(start: 9, end: 8);

        Assert.Equal([ViolationCodes.Anc1, ViolationCodes.Tour4], Run(story, PrRepoContext).Violations.Select(v => v.Code));
    }

    [Fact]
    public void A_whole_file_anchor_on_a_diff_file_is_still_allowed_for_a_tour_origin()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = new JsonObject { ["path"] = "src/Widgets/WidgetService.cs", ["side"] = "head" };

        Assert.Empty(Run(story).Violations);
    }

    // ---- source ----

    [Fact]
    public void Source_resolves_only_through_the_lookup_for_that_repository_and_commit()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = Source();

        Assert.Empty(Run(story, OtherRepoContext).Violations);
        // The PR repository's own copy does not stand in for the other repository.
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], Run(story, PrRepoContext).Violations.Select(v => v.Code));
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], Run(story).Violations.Select(v => v.Code));
    }

    [Fact]
    public void The_lookup_gets_the_source_coordinates()
    {
        JsonNode story = Story();
        Steps(story).Add(new JsonObject { ["anchor"] = Anchor(), ["depth"] = 1 });
        Steps(story)[4]!["anchor"]!["source"] = Source();
        var calls = new List<(string, string, string, string)>();

        Run(story, (o, r, s, p) =>
        {
            calls.Add((o, r, s, p));
            return Encoding.UTF8.GetBytes(StoreText);
        });

        Assert.Equal([("other-org", "other-repo", Other, Store)], calls);
    }

    [Fact]
    public void Source_on_a_path_that_is_also_in_the_diff_does_not_resolve_through_the_diff()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor("src/Widgets/WidgetService.cs", "head", 12, 12);
        Tour(story)["origin"]!["source"] = Source();

        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], Run(story).Violations.Select(v => v.Code));
    }

    [Fact]
    public void Source_with_side_base_or_without_lines_is_rejected_and_a_different_sha_is_not_cached()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor(side: "base");
        Tour(story)["origin"]!["source"] = Source();
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], Run(story, OtherRepoContext).Violations.Select(v => v.Code));

        Tour(story)["origin"] = new JsonObject { ["path"] = Store, ["side"] = "head", ["source"] = Source() };
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], Run(story, OtherRepoContext).Violations.Select(v => v.Code));

        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = Source(sha: new string('4', 40));
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour4], Run(story, OtherRepoContext).Violations.Select(v => v.Code));
    }

    // ---- INV-ANC-4 ----

    [Fact]
    public void Source_on_a_change_anchor_is_anc_4()
    {
        JsonNode story = Story();
        story["changes"]![0]!["anchor"]!["source"] = Source();

        Violation v = Assert.Single(Run(story, OtherRepoContext).Violations);
        Assert.Equal((ViolationCodes.Anc4, "/changes/0/anchor/source"), (v.Code, v.Pointer));
    }

    [Fact]
    public void Source_on_a_comment_anchor_is_anc_4_and_the_anchor_still_resolves_in_the_diff()
    {
        JsonNode story = Story();
        story["comments"]![0]!["anchor"]!["source"] = Source();

        Violation v = Assert.Single(Run(story, OtherRepoContext).Violations);
        Assert.Equal((ViolationCodes.Anc4, "/comments/0/anchor/source"), (v.Code, v.Pointer));
    }

    [Fact]
    public void Source_is_allowed_on_tour_anchors_and_not_reported_as_anc_4()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = Source();
        Steps(story).Add(new JsonObject { ["anchor"] = Anchor(), ["depth"] = 1 });
        Steps(story)[4]!["anchor"]!["source"] = Source();

        Assert.DoesNotContain(Run(story, OtherRepoContext).Violations, v => v.Code == ViolationCodes.Anc4);
    }

    // ---- model, canonical writer ----

    [Fact]
    public void Canonical_writer_round_trips_the_new_fields_in_schema_order()
    {
        JsonNode story = Story();
        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = Source();
        Steps(story)[0]!["note"] = "Start \u00e9 \"quoted\" <b>";
        PrStory model = PrToolJson.ReadPrStory(story.ToJsonString());

        byte[] canonical = PrToolJson.WriteCanonical(model);
        string text = Encoding.UTF8.GetString(canonical);
        PrStory again = PrToolJson.ReadPrStory(canonical);

        Assert.Equal("other-org", again.Tours[0].Origin!.Source!.Owner);
        Assert.Equal(Other, again.Tours[0].Origin!.Source!.Sha);
        Assert.Equal([0, 1, 2, 0], again.Tours[0].Steps.Select(s => s.Depth!.Value));
        Assert.Equal("Start \u00e9 \"quoted\" <b>", again.Tours[0].Steps[0].Note);
        Assert.Equal(canonical, PrToolJson.WriteCanonical(again));

        int Pos(string member, int from) => text.IndexOf($"\"{member}\":", from, StringComparison.Ordinal);
        int tour = Pos("tours", 0);
        int summary = Pos("summary", tour);
        int groupId = Pos("groupId", summary);
        int origin = Pos("origin", groupId);
        int steps = Pos("steps", origin);
        Assert.True(tour < summary && summary < groupId && groupId < origin && origin < steps, "tour members are not in schema order.");
        int source = Pos("source", origin);
        Assert.True(Pos("endLine", origin) < source && source < steps, "anchor.source is not last in its anchor.");
        int depth = Pos("depth", steps);
        int note = Pos("note", depth);
        int nextStep = Pos("commentId", steps);
        Assert.True(Pos("groupId", steps) < depth && depth < note && note < nextStep, "step members are not in schema order.");
    }

    [Fact]
    public void Canonical_writer_omits_absent_new_fields()
    {
        JsonNode story = Story();
        story["schemaVersion"] = "1.1";
        JsonObject tour = Tour(story);
        tour.Remove("summary");
        tour.Remove("groupId");
        tour.Remove("origin");
        foreach (JsonNode? step in Steps(story))
        {
            step!.AsObject().Remove("depth");
            step.AsObject().Remove("note");
        }

        string text = Encoding.UTF8.GetString(PrToolJson.WriteCanonical(PrToolJson.ReadPrStory(story.ToJsonString())));

        foreach (string member in new[] { "summary\":", "origin\":", "depth\":", "note\":", "source\":", "null" })
        {
            Assert.DoesNotContain(member, text[text.IndexOf("\"tours\"", StringComparison.Ordinal)..], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_reader_refuses_a_step_with_depth_but_no_variant_and_an_unknown_source_member()
    {
        JsonNode story = Story();
        Steps(story)[0] = new JsonObject { ["depth"] = 0 };
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => PrToolJson.ReadPrStory(story.ToJsonString()));

        story = Story();
        Tour(story)["origin"] = Anchor();
        Tour(story)["origin"]!["source"] = Source();
        Tour(story)["origin"]!["source"]!["extra"] = 1;
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => PrToolJson.ReadPrStory(story.ToJsonString()));
    }

    // ---- hostile strings ----

    [Fact]
    public void Hostile_notes_and_summaries_are_data_and_never_echoed_in_messages()
    {
        const string Hostile = "<script>alert(1)</script> \u202e\u0000 ../../etc/passwd [x](javascript:alert(1)) \ud83d\ude00";
        JsonNode story = Story();
        Tour(story)["summary"] = Hostile;
        Steps(story)[0]!["note"] = Hostile;
        Tour(story)["groupId"] = "g99";
        Steps(story)[3]!["depth"] = 9;

        ValidationResult result = Run(story);

        Assert.Equal([ViolationCodes.Tour2, ViolationCodes.Tour3], result.Violations.Select(v => v.Code));
        Assert.All(result.Violations, v => Assert.DoesNotContain("script", v.Message, StringComparison.Ordinal));
        PrStory model = PrToolJson.ReadPrStory(story.ToJsonString());
        Assert.Equal(Hostile, model.Tours[0].Summary);
        Assert.Equal(Hostile, PrToolJson.ReadPrStory(PrToolJson.WriteCanonical(model)).Tours[0].Steps[0].Note);
    }

    [Fact]
    public void A_hostile_context_path_is_rejected_by_the_schema_before_the_lookup_runs()
    {
        JsonNode story = Story();
        bool asked = false;
        foreach (string path in new[] { "../secret", "/etc/passwd", "a//b", "a\\b", "a\nb", "dir/" })
        {
            Tour(story)["origin"] = Anchor(path);
            ValidationResult result = Run(story, (_, _, _, _) =>
            {
                asked = true;
                return Encoding.UTF8.GetBytes(StoreText);
            });

            Assert.Contains(result.Violations, v => v.Code == ViolationCodes.Schema);
        }

        Assert.False(asked);
    }
}
