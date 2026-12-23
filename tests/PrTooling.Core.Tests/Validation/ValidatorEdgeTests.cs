using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Core.Diff;
using PrTooling.Core.Validation;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// Cases added for mutants that survived the first RA-1 run: each test names the clause it pins.
/// </summary>
public sealed class ValidatorEdgeTests
{
    private const string InsertionDiff =
        "diff --git a/src/a.cs b/src/a.cs\n" +
        "index 1111111..2222222 100644\n" +
        "--- a/src/a.cs\n" +
        "+++ b/src/a.cs\n" +
        "@@ -5,0 +6,1 @@\n" +
        "+added\n";

    private static JsonObject ExampleStoryNode() => JsonNode.Parse(ExampleStory)!.AsObject();

    private static JsonObject ExampleReviewStateNode() => JsonNode.Parse(ExampleReviewState)!.AsObject();

    private static byte[] Utf8(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString());

    [Fact]
    public void Anc_3_anchor_lines_on_the_empty_side_of_a_pure_insertion_hunk()
    {
        // A modified file whose hunk has OldCount 0: the base path exists, but the base span is empty.
        byte[] diff = Encoding.UTF8.GetBytes(InsertionDiff);
        ParsedDiff parsed = DiffParser.Parse(diff).Diff!;
        string hunkRef = parsed.Files[0].Hunks[0].Ref;

        JsonObject story = ExampleStoryNode();
        story["diffFingerprint"] = parsed.Fingerprint;
        story["changes"] = new JsonArray(new JsonObject
        {
            ["id"] = "c1",
            ["hunkRef"] = hunkRef,
            ["selection"] = new JsonArray(new JsonObject { ["side"] = "head", ["startLine"] = 6, ["endLine"] = 6 }),
            ["kind"] = "add",
            ["class"] = "significant",
            ["tags"] = new JsonArray(),
            ["reason"] = "r",
            ["anchor"] = new JsonObject { ["path"] = "src/a.cs", ["side"] = "base", ["startLine"] = 5, ["endLine"] = 5 },
        });
        story["groups"] = new JsonArray();
        story["ungroupedChangeIds"] = new JsonArray("c1");
        story["comments"] = new JsonArray();
        story["tours"] = new JsonArray();

        ValidationResult result = StoryValidator.Instance.Validate(Utf8(story), diff);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Anc3, "/changes/0/anchor"), (violation.Code, violation.Pointer));
        Assert.Contains("hunk span is empty", violation.Message, StringComparison.Ordinal);

        // The same story with a head anchor inside the span is valid: the case is not failing for another reason.
        story["changes"]![0]!["anchor"] = new JsonObject { ["path"] = "src/a.cs", ["side"] = "head", ["startLine"] = 6, ["endLine"] = 6 };
        Assert.Empty(StoryValidator.Instance.Validate(Utf8(story), diff).Violations);
    }

    [Fact]
    public void Review_state_malformed_diff_is_diff_2_only_and_stops()
    {
        // INV-RS-1 would also fail, but stage 3 stops the run.
        JsonObject state = ExampleReviewStateNode();
        state["reviewedRanges"]![0]!["intervals"] = new JsonArray(new JsonObject { ["startLine"] = 17, ["endLine"] = 10 });

        ValidationResult result = ReviewStateValidator.Instance.Validate(Utf8(state), "not a diff\n"u8.ToArray());

        Assert.NotEmpty(result.Violations);
        Assert.All(result.Violations, v => Assert.Equal((ViolationCodes.Diff2, string.Empty), (v.Code, v.Pointer)));
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Rs_3_uses_the_highest_line_named_even_when_rs_1_fails()
    {
        // startLine 30 > endLine 2 on a 6-line file: INV-RS-1 for the order and INV-RS-3 for line 30.
        JsonObject state = ExampleReviewStateNode();
        state["reviewedRanges"]![0]!["intervals"] = new JsonArray(new JsonObject { ["startLine"] = 30, ["endLine"] = 2 });

        ValidationResult result = ReviewStateValidator.Instance.Validate(Utf8(state), ExampleDiff, (_, _) => "1\n2\n3\n4\n5\n6\n"u8.ToArray());

        Assert.Equal(
            [(ViolationCodes.Rs1, "/reviewedRanges/0/intervals/0"), (ViolationCodes.Rs3, "/reviewedRanges/0"), (ViolationCodes.Rs3, "/reviewedRanges/1")],
            result.Violations.Select(v => (v.Code, v.Pointer)));
        Assert.Contains("names line 30", result.Violations[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Order_compares_code_then_pointer_then_message()
    {
        Violation[] expected =
        [
            new("INV-A", "/a", "m2"),
            new("INV-A", "/b", "m1"),
            new("INV-A", "/b", "m2"),
            new("INV-B", "", "m0"),
        ];

        Assert.Equal(expected, expected.Reverse().Order(Violation.Order));
        Assert.True(Violation.Order.Compare(new("INV-A", "/a", "z"), new("INV-A", "/b", "a")) < 0);
        Assert.True(Violation.Order.Compare(new("INV-A", "/a", "a"), new("INV-A", "/a", "b")) < 0);
        Assert.Equal(0, Violation.Order.Compare(new("INV-A", "/a", "a"), new("INV-A", "/a", "a")));
    }

    [Theory]
    [MemberData(nameof(Kinds), MemberType = typeof(ValidationTestData))]
    public void Malformed_input_messages_name_the_failure(DocumentKind kind)
    {
        // The pointer and code are the same for every malformed case; the message says which check failed.
        string text = ExampleWithVersion(kind, "2.0");
        const string NotOneValue = "The document is not one well-formed JSON value (line ";

        Assert.StartsWith(NotOneValue, Single(kind, "{ /* note */" + text[1..]));
        Assert.StartsWith(NotOneValue, Single(kind, text.TrimEnd()[..^1] + ",}"));
        Assert.StartsWith(NotOneValue, Single(kind, text + " " + text));
        Assert.StartsWith("The document is empty", Single(kind, string.Empty));
        Assert.StartsWith("The document is not valid UTF-8", Single(kind, Bytes("{\"x\":\"", new byte[] { 0xFF }, "\"}")));
        Assert.StartsWith("A string or member name cannot be decoded", Single(kind, "{\"x\": \"\\udc00\"," + ExampleText(kind).TrimStart()[1..]));
        Assert.StartsWith("An object has two members with the same name", Single(kind, "{\"x\":1,\"x\":2}"));
    }

    private static string Single(DocumentKind kind, string document) => Single(kind, Encoding.UTF8.GetBytes(document));

    private static string Single(DocumentKind kind, byte[] document)
    {
        ValidationResult result = Validate(kind, document);
        AssertMalformed(result);
        return result.Violations[0].Message;
    }
}
