using System.Text;
using PrTooling.Core.Validation;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// WI-04 acceptance (g), README §9.2 "Well-formed input" (Gandalf ruling 2026-12-11, 47c9ee2a, as
/// revised in e98e29a5). Each case runs for PrStory and ReviewState. Malformed input is one INV-SCHEMA
/// at <c>""</c>; stage 1 is silent even when a <c>schemaVersion</c> of "2.0" is readable before the
/// fault (every malformed case carries "2.0", so a stage 1 that read it would report INV-VER-1);
/// nothing throws; stages 3 and 4 do not run.
/// </summary>
public sealed class MalformedInputTests
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    public static TheoryData<DocumentKind> Kinds => ValidationTestData.Kinds();

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Truncated_document_with_version_2_0_is_inv_schema_not_inv_ver_1(DocumentKind kind)
    {
        AssertMalformed(Validate(kind, "{\"schemaVersion\":\"2.0\","));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Truncated_full_document_is_inv_schema(DocumentKind kind)
    {
        string text = ExampleWithVersion(kind, "2.0");
        AssertMalformed(Validate(kind, text[..(text.Length / 2)]));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Trailing_junk_after_the_object_is_inv_schema(DocumentKind kind)
    {
        AssertMalformed(Validate(kind, ExampleWithVersion(kind, "2.0") + "x"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Two_root_values_are_inv_schema(DocumentKind kind)
    {
        string one = ExampleWithVersion(kind, "2.0");
        AssertMalformed(Validate(kind, one + " " + one));
        AssertMalformed(Validate(kind, "{\"schemaVersion\":\"2.0\"} {\"schemaVersion\":\"2.0\"}"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_comment_is_inv_schema(DocumentKind kind)
    {
        string text = ExampleWithVersion(kind, "2.0");
        AssertMalformed(Validate(kind, "{ /* note */" + text[1..]));
        AssertMalformed(Validate(kind, text + "// note\n"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_trailing_comma_is_inv_schema(DocumentKind kind)
    {
        string text = ExampleWithVersion(kind, "2.0").TrimEnd();
        Assert.EndsWith("}", text, StringComparison.Ordinal);
        AssertMalformed(Validate(kind, text[..^1] + ",}"));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Empty_and_whitespace_only_input_is_inv_schema(DocumentKind kind)
    {
        AssertMalformed(Validate(kind, []));
        AssertMalformed(Validate(kind, " \n\t\r "));
        AssertMalformed(Validate(kind, Bom));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Single_quotes_and_nan_are_inv_schema(DocumentKind kind)
    {
        AssertMalformed(Validate(kind, "{'schemaVersion':'2.0'}"));
        AssertMalformed(Validate(kind, "{\"schemaVersion\":\"2.0\",\"x\":NaN}"));
    }

    public static TheoryData<DocumentKind, string, byte[]> InvalidUtf8()
    {
        var data = new TheoryData<DocumentKind, string, byte[]>();
        foreach (DocumentKind kind in new[] { DocumentKind.Story, DocumentKind.ReviewState })
        {
            data.Add(kind, "FF in a string value", Bytes("{\"schemaVersion\":\"2.0\",\"x\":\"", (byte)0xFF, "\"}"));
            data.Add(kind, "FF in a member name", Bytes("{\"schemaVersion\":\"2.0\",\"", (byte)0xFF, "\":1}"));
            data.Add(kind, "overlong C0 AF", Bytes("{\"schemaVersion\":\"2.0\",\"x\":\"", new byte[] { 0xC0, 0xAF }, "\"}"));
            data.Add(kind, "encoded surrogate ED A0 80", Bytes("{\"schemaVersion\":\"2.0\",\"x\":\"", new byte[] { 0xED, 0xA0, 0x80 }, "\"}"));
            data.Add(kind, "above U+10FFFF (F4 90 80 80)", Bytes("{\"schemaVersion\":\"2.0\",\"x\":\"", new byte[] { 0xF4, 0x90, 0x80, 0x80 }, "\"}"));
            data.Add(kind, "truncated sequence E2 82", Bytes("{\"schemaVersion\":\"2.0\",\"x\":\"", new byte[] { 0xE2, 0x82 }, "\"}"));
            data.Add(kind, "FF in whitespace after the root", Bytes("{\"schemaVersion\":\"2.0\"}", (byte)0xFF));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidUtf8))]
    public void Invalid_utf8_with_version_2_0_is_inv_schema_not_inv_ver_1(DocumentKind kind, string name, byte[] document)
    {
        _ = name;
        ValidationResult result = Validate(kind, document);

        AssertMalformed(result);
        Assert.Contains("UTF-8", result.Violations[0].Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Valid_utf8_outside_ascii_with_version_2_0_reports_inv_ver_1(DocumentKind kind)
    {
        // Control for the UTF-8 rows: the same shapes with valid multi-byte text are well formed.
        ValidationResult result = Validate(kind, Bytes("{\"schemaVersion\":\"2.0\",\"x\":\"", new byte[] { 0xC3, 0xA9, 0xF0, 0x9F, 0x98, 0x80 }, "\"}"));

        Assert.Equal([(ViolationCodes.Ver1, "/schemaVersion")], result.Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Nesting_65_deep_is_inv_schema_and_64_deep_is_inv_ver_1(DocumentKind kind)
    {
        // Root = level 1, so 63 arrays under "x" is 64 levels and 64 arrays is 65 levels (README §9.2).
        static string Nested(int arrays) => "{\"schemaVersion\":\"2.0\",\"x\":" + new string('[', arrays) + new string(']', arrays) + "}";

        AssertMalformed(Validate(kind, Nested(64)));

        ValidationResult deepest = Validate(kind, Nested(63));
        Assert.Equal([(ViolationCodes.Ver1, "/schemaVersion")], deepest.Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_64_deep_version_1_0_document_reaches_the_schema_check(DocumentKind kind)
    {
        // Elrond A4: stage 2's own load must accept 64 levels too, so the failure is the schema's
        // (an unknown member), not "malformed".
        string text = ExampleText(kind).TrimEnd();
        string document = text[..^1] + ",\"x\":" + new string('[', 63) + new string(']', 63) + "}";

        Violation violation = Assert.Single(Validate(kind, document).Violations);
        Assert.Equal((ViolationCodes.Schema, string.Empty), (violation.Code, violation.Pointer));
        Assert.Contains("does not allow", violation.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Nesting_65_deep_in_objects_is_inv_schema(DocumentKind kind)
    {
        static string Nested(int objects) => "{\"schemaVersion\":\"2.0\",\"x\":" + string.Concat(Enumerable.Repeat("{\"a\":", objects - 1)) + "{}" + new string('}', objects - 1) + "}";

        AssertMalformed(Validate(kind, Nested(64)));
        Assert.Equal(ViolationCodes.Ver1, Assert.Single(Validate(kind, Nested(63)).Violations).Code);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void One_leading_bom_is_accepted(DocumentKind kind)
    {
        Assert.Empty(Validate(kind, Bytes(Bom, Example(kind))).Violations);

        // Stage 1 still reads the version after the BOM.
        ValidationResult newer = Validate(kind, Bytes(Bom, ExampleWithVersion(kind, "2.0")));
        Assert.Equal([(ViolationCodes.Ver1, "/schemaVersion")], newer.Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_second_leading_bom_is_inv_schema(DocumentKind kind)
    {
        AssertMalformed(Validate(kind, Bytes(Bom, Bom, ExampleWithVersion(kind, "2.0"))));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_bom_after_whitespace_is_inv_schema(DocumentKind kind)
    {
        AssertMalformed(Validate(kind, Bytes(" ", Bom, ExampleWithVersion(kind, "2.0"))));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void An_escaped_unpaired_surrogate_is_inv_schema_at_the_root(DocumentKind kind)
    {
        // Valid UTF-8 and one JSON value, but the string cannot be decoded; the JSON reader throws
        // InvalidOperationException, which the load turns into one INV-SCHEMA at "" (acceptance (g)).
        string text = ExampleText(kind);
        int brace = text.IndexOf('{', StringComparison.Ordinal);
        AssertMalformed(Validate(kind, text[..(brace + 1)] + "\"\\ud800\": 1," + text[(brace + 1)..]));
        AssertMalformed(Validate(kind, text[..(brace + 1)] + "\"x\": \"\\udc00\"," + text[(brace + 1)..]));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Malformed_messages_give_a_position_and_never_quote_the_input(DocumentKind kind)
    {
        ValidationResult result = Validate(kind, "{\"schemaVersion\":\"2.0\",\"secretMarker\":zzzzSECRET}");

        Violation violation = Assert.Single(result.Violations);
        Assert.Contains("line 1", violation.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", violation.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("zz", violation.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secretMarker", violation.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_well_formed_non_object_root_is_inv_schema_at_the_root(DocumentKind kind)
    {
        foreach (string root in new[] { "[]", "null", "\"1.0\"", "1", "true" })
        {
            ValidationResult result = Validate(kind, root);
            Violation violation = Assert.Single(result.Violations);
            Assert.Equal((ViolationCodes.Schema, string.Empty), (violation.Code, violation.Pointer));
        }
    }

    [Fact]
    public void Stages_3_and_4_do_not_run_for_malformed_input()
    {
        // A diff that fails INV-DIFF-2 and a snapshot prRef that differs: neither is reported.
        byte[] badDiff = Encoding.UTF8.GetBytes("diff --git a/x b/x\n@@ -1,9 +1,9 @@\n-a\n");
        ValidationResult story = StoryValidator.Instance.Validate(Encoding.UTF8.GetBytes("{\"schemaVersion\":\"1.0\","), badDiff, ExamplePrRef with { Number = 7 });
        ValidationResult state = ReviewStateValidator.Instance.Validate(Encoding.UTF8.GetBytes("{\"schemaVersion\":\"1.0\","), badDiff);

        AssertMalformed(story);
        AssertMalformed(state);
    }
}
