using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Model;
using PrTooling.Core.Validation;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>WI-04 acceptance (b) to (e) and the README §9 contract points the corpus does not pin.</summary>
public sealed class ValidatorTests
{
    public static TheoryData<DocumentKind> Kinds => ValidationTestData.Kinds();

    [Fact]
    public void Example_story_and_example_diff_give_zero_violations()
    {
        // Acceptance (b), with the "$schema" member the example carries.
        ValidationResult result = StoryValidator.Instance.Validate(ExampleStory, ExampleDiff);

        Assert.Empty(result.Violations);
        Assert.True(result.IsValid);
        Assert.False(result.SnapshotBindingChecked);
    }

    [Fact]
    public void Example_review_state_is_valid_with_and_without_the_diff()
    {
        Assert.Empty(ReviewStateValidator.Instance.Validate(ExampleReviewState, ExampleDiff).Violations);
        Assert.Empty(ReviewStateValidator.Instance.Validate(ExampleReviewState).Violations);
    }

    [Fact]
    public void An_empty_diff_is_not_the_same_as_no_diff_and_fails_closed()
    {
        // No diff: INV-RS-3 is not checked. An empty diff: no path resolves, so every entry is INV-RS-3.
        Assert.Empty(ReviewStateValidator.Instance.Validate(ExampleReviewState, null).Violations);
        AssertOnly(ReviewStateValidator.Instance.Validate(ExampleReviewState, ReadOnlyMemory<byte>.Empty), ViolationCodes.Rs3);
        AssertOnly(StoryValidator.Instance.Validate(ExampleStory, ReadOnlyMemory<byte>.Empty), ViolationCodes.Diff1);
    }

    [Fact]
    public void Matching_snapshot_pr_ref_is_valid_and_says_inv_diff_3_ran()
    {
        ValidationResult result = StoryValidator.Instance.Validate(ExampleStory, ExampleDiff, ExamplePrRef);

        Assert.Empty(result.Violations);
        Assert.True(result.SnapshotBindingChecked);
    }

    public static TheoryData<string> PrRefFields => ["owner", "repo", "number", "baseSha", "headSha"];

    [Theory]
    [MemberData(nameof(PrRefFields))]
    public void Each_pr_ref_field_that_differs_is_inv_diff_3(string field)
    {
        // RA-2: one row per compared field.
        PrRef other = field switch
        {
            "owner" => ExamplePrRef with { Owner = "example-orh" },
            "repo" => ExamplePrRef with { Repo = "example-repp" },
            "number" => ExamplePrRef with { Number = 43 },
            "baseSha" => ExamplePrRef with { BaseSha = new string('3', 40) },
            "headSha" => ExamplePrRef with { HeadSha = new string('4', 40) },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };

        ValidationResult result = StoryValidator.Instance.Validate(ExampleStory, ExampleDiff, other);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Diff3, "/prRef"), (violation.Code, violation.Pointer));
        Assert.Contains(field, violation.Message, StringComparison.Ordinal);
        Assert.True(result.SnapshotBindingChecked);
    }

    [Fact]
    public void Pr_ref_comparison_is_exact_not_case_insensitive()
    {
        ValidationResult result = StoryValidator.Instance.Validate(ExampleStory, ExampleDiff, ExamplePrRef with { Owner = "Example-org" });

        Assert.Equal(ViolationCodes.Diff3, Assert.Single(result.Violations).Code);
    }

    [Fact]
    public void Inv_diff_3_is_reported_alongside_inv_diff_2_and_stage_4_does_not_run()
    {
        byte[] badDiff = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ExampleDiff).Replace("@@ -10,6 +10,8 @@", "@@ -10,6 +10,9 @@", StringComparison.Ordinal));

        ValidationResult result = StoryValidator.Instance.Validate(ExampleStory, badDiff, ExamplePrRef with { Number = 7 });

        Assert.Equal([ViolationCodes.Diff2, ViolationCodes.Diff3], result.Violations.Select(v => v.Code).Distinct());
    }

    [Fact]
    public void Inv_diff_1_is_not_reported_when_inv_diff_2_fails()
    {
        byte[] badDiff = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(ExampleDiff).Replace("@@ -10,6 +10,8 @@", "@@ -10,6 +10,9 @@", StringComparison.Ordinal));
        string story = Encoding.UTF8.GetString(ExampleStory).Replace("dfp1-33c2808b", "dfp1-00c2808b", StringComparison.Ordinal);

        ValidationResult result = StoryValidator.Instance.Validate(Encoding.UTF8.GetBytes(story), badDiff);

        AssertOnly(result, ViolationCodes.Diff2);
    }

    [Fact]
    public void Fingerprint_mismatch_alone_is_inv_diff_1_and_stops_before_stage_4()
    {
        // Every change would fail INV-COV-4 against an unrelated diff; stage 4 must not run.
        byte[] otherDiff = Encoding.UTF8.GetBytes("diff --git a/x.txt b/x.txt\n--- a/x.txt\n+++ b/x.txt\n@@ -1 +1 @@\n-a\n+b\n");

        ValidationResult result = StoryValidator.Instance.Validate(ExampleStory, otherDiff);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Diff1, "/diffFingerprint"), (violation.Code, violation.Pointer));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Root_version_2_0_then_1_0_is_inv_schema_from_the_validator(DocumentKind kind)
    {
        // Acceptance (e), validator half: a root with two schemaVersion members is INV-SCHEMA, never INV-VER-1.
        foreach ((string first, string second) in new[] { ("2.0", "1.0"), ("1.0", "2.0"), ("1.0", "1.0"), ("2.0", "2.0") })
        {
            string text = ExampleText(kind);
            int brace = text.IndexOf('{', StringComparison.Ordinal);
            string doc = text[..(brace + 1)] + $"\"schemaVersion\":\"{first}\"," + text[(brace + 1)..].Replace("\"schemaVersion\": \"1.0\"", $"\"schemaVersion\": \"{second}\"", StringComparison.Ordinal);

            ValidationResult result = Validate(kind, doc);

            AssertMalformed(result);
            Assert.Contains("same name", result.Violations[0].Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Escaped_duplicate_schema_version_name_is_inv_schema(DocumentKind kind)
    {
        string text = ExampleText(kind);
        int brace = text.IndexOf('{', StringComparison.Ordinal);
        string doc = text[..(brace + 1)] + "\"schema\\u0056ersion\":\"2.0\"," + text[(brace + 1)..];

        AssertMalformed(Validate(kind, doc));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Nested_duplicate_member_is_inv_schema(DocumentKind kind)
    {
        string text = ExampleText(kind);
        string doc = text.Replace("\"owner\": \"example-org\"", "\"owner\": \"example-org\", \"owner\": \"example-org\"", StringComparison.Ordinal);
        Assert.NotEqual(text, doc);

        AssertMalformed(Validate(kind, doc));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Nested_duplicate_with_unsupported_version_is_inv_ver_1(DocumentKind kind)
    {
        // Only a duplicated root schemaVersion silences stage 1 (README §9.2); stage 1 runs first.
        string doc = ExampleWithVersion(kind, "2.0").Replace("\"owner\": \"example-org\"", "\"owner\": \"example-org\", \"owner\": \"x\"", StringComparison.Ordinal);

        Assert.Equal([(ViolationCodes.Ver1, "/schemaVersion")], Validate(kind, doc).Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Integer_written_as_one_point_zero_fails_closed_as_inv_schema(DocumentKind kind)
    {
        // JSON Schema calls 42.0 an integer; the C# types cannot hold it, so the validator fails closed.
        string doc = ExampleText(kind).Replace("\"number\": 42", "\"number\": 42.0", StringComparison.Ordinal);

        ValidationResult result = Validate(kind, doc);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Schema, "/prRef/number"), (violation.Code, violation.Pointer));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Integer_above_int32_fails_closed_as_inv_schema(DocumentKind kind)
    {
        string doc = ExampleText(kind).Replace("\"number\": 42", "\"number\": 2147483648", StringComparison.Ordinal);

        Assert.Equal([(ViolationCodes.Schema, "/prRef/number")], Validate(kind, doc).Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Fact]
    public void Date_time_that_is_not_rfc_3339_fails_closed_as_inv_schema()
    {
        string doc = ExampleText(DocumentKind.ReviewState);
        JsonObject root = JsonNode.Parse(doc)!.AsObject();
        root["updatedAt"] = "2026-12-11T10:00:00";

        Assert.Equal([(ViolationCodes.Schema, "/updatedAt")], Validate(DocumentKind.ReviewState, root.ToJsonString()).Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Violation_order_is_by_code_then_pointer_then_message(DocumentKind kind)
    {
        // Acceptance (c): many schema faults at once, reported in README §9.4 order on every run.
        JsonObject root = JsonNode.Parse(ExampleText(kind))!.AsObject();
        root["prRef"]!["owner"] = "-bad";
        root["prRef"]!["number"] = 0;
        root["zzz"] = 1;
        root["aaa"] = 1;
        byte[] doc = Encoding.UTF8.GetBytes(root.ToJsonString());

        IReadOnlyList<Violation> first = Validate(kind, doc).Violations;
        IReadOnlyList<Violation> second = Validate(kind, doc).Violations;

        Assert.True(first.Count >= 4);
        Assert.Equal(first, second);
        Assert.Equal(first.Order(Violation.Order), first);
    }

    [Fact]
    public void Story_stage_4_violations_are_in_readme_order()
    {
        JsonObject root = JsonNode.Parse(ExampleText(DocumentKind.Story))!.AsObject();
        JsonArray groups = root["groups"]!.AsArray();
        groups.Add(new JsonObject { ["id"] = "gz", ["title"] = "t", ["order"] = 9, ["changeIds"] = new JsonArray() });
        groups.Add(new JsonObject { ["id"] = "gz", ["title"] = "t", ["order"] = 10, ["parentId"] = "nope", ["changeIds"] = new JsonArray("cx") });
        root["ungroupedChangeIds"] = new JsonArray("cy");

        IReadOnlyList<Violation> violations = StoryValidator.Instance.Validate(Encoding.UTF8.GetBytes(root.ToJsonString()), ExampleDiff).Violations;

        Assert.Equal(
            [ViolationCodes.Grp1, ViolationCodes.Grp2, ViolationCodes.Grp6, ViolationCodes.Grp7, ViolationCodes.Grp8, ViolationCodes.Id1],
            violations.Select(v => v.Code).Distinct());
        Assert.Equal(violations.Order(Violation.Order), violations);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Messages_never_quote_document_values_or_unknown_member_names(DocumentKind kind)
    {
        const string Marker = "S3cretMarker";
        JsonObject root = JsonNode.Parse(ExampleText(kind))!.AsObject();
        root[Marker] = Marker;
        root["prRef"]!["owner"] = Marker + "-";
        root["prRef"]![Marker + "Member"] = 1;

        IReadOnlyList<Violation> violations = Validate(kind, root.ToJsonString()).Violations;

        Assert.NotEmpty(violations);
        Assert.All(violations, v => Assert.DoesNotContain(Marker, v.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public void Stage_4_messages_never_quote_story_text()
    {
        const string Marker = "S3cretMarker";
        JsonObject root = JsonNode.Parse(ExampleText(DocumentKind.Story))!.AsObject();
        JsonObject comment = root["comments"]![0]!.AsObject();
        comment["bodyMarkdown"] = $"see group://{Marker} and pr://example-org/example-repo/42@{new string('2', 40)}/{Marker}";
        root["changes"]![0]!["reason"] = Marker;
        root["changes"]![0]!["moveCounterpartId"] = Marker;
        root["changes"]![0]!["kind"] = "move";

        IReadOnlyList<Violation> violations = StoryValidator.Instance.Validate(Encoding.UTF8.GetBytes(root.ToJsonString()), ExampleDiff).Violations;

        Assert.Contains(violations, v => v.Code == ViolationCodes.Lnk2);
        Assert.Contains(violations, v => v.Code == ViolationCodes.Kind3);
        Assert.All(violations, v => Assert.DoesNotContain(Marker, v.ToString(), StringComparison.Ordinal));
    }

    [Fact]
    public void Schemas_are_the_committed_files_embedded_as_resources()
    {
        // Acceptance (d): byte-for-byte the files in docs/schema, so a schema edit cannot bypass the validator.
        Assert.Equal(
            Encoding.UTF8.GetString(TestRepo.ReadSchemaBytes("prstory.v1.schema.json")),
            DocumentStages.ReadResource(DocumentStages.PrStoryResource));
        Assert.Equal(
            Encoding.UTF8.GetString(TestRepo.ReadSchemaBytes("reviewstate.v1.schema.json")),
            DocumentStages.ReadResource(DocumentStages.ReviewStateResource));
        Assert.Equal(
            [DocumentStages.PrStorySchemaId, DocumentStages.ReviewStateSchemaId],
            DocumentStages.Schemas.Ids.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_lookup_that_returns_null_skips_the_line_count_check()
    {
        // The anc-2 line-past-end case's anchor, with content unknown: valid. With content known: INV-ANC-2.
        JsonObject root = JsonNode.Parse(ExampleText(DocumentKind.Story))!.AsObject();
        root["tours"]![0]!["steps"]!.AsArray().Add(new JsonObject
        {
            ["anchor"] = new JsonObject { ["path"] = "src/Widgets/WidgetOptions.cs", ["side"] = "head", ["startLine"] = 1, ["endLine"] = 7 },
        });
        byte[] doc = Encoding.UTF8.GetBytes(root.ToJsonString());

        Assert.Empty(StoryValidator.Instance.Validate(doc, ExampleDiff, null, (_, _) => null).Violations);
        Assert.Empty(StoryValidator.Instance.Validate(doc, ExampleDiff).Violations);

        byte[] sixLines = Encoding.UTF8.GetBytes("1\n2\n3\n4\n5\n6");
        IReadOnlyList<Violation> violations = StoryValidator.Instance.Validate(doc, ExampleDiff, null, (side, path) => side == Side.Head && path == "src/Widgets/WidgetOptions.cs" ? sixLines : null).Violations;
        Assert.Equal([ViolationCodes.Anc2, ViolationCodes.Tour1], violations.Select(v => v.Code));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("a", 1)]
    [InlineData("a\n", 1)]
    [InlineData("a\nb", 2)]
    [InlineData("\n", 1)]
    [InlineData("\n\n", 2)]
    [InlineData("a\r\nb\r\n", 2)]
    [InlineData("a\rb", 1)]
    public void Line_count_follows_readme_section_2(string content, long lines)
    {
        Assert.Equal(lines, DocumentStages.LineCount(Encoding.UTF8.GetBytes(content)));
    }

    [Theory]
    [InlineData("$.prRef.number", "/prRef/number")]
    [InlineData("$.changes[3].anchor.startLine", "/changes/3/anchor/startLine")]
    [InlineData("$['changes'][0]", "/changes/0")]
    [InlineData("$['a/b~c']", "/a~1b~0c")]
    [InlineData("$", "")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("changes", "")]
    [InlineData("$[x]", "")]
    public void Json_paths_become_rfc_6901_pointers(string? path, string expected)
    {
        Assert.Equal(expected, DocumentStages.PointerFromPath(path));
    }
}
