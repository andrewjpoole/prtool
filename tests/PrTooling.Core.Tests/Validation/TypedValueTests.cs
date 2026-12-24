using System.Text;
using System.Text.Json;
using PrTooling.Core.Json;
using PrTooling.Core.Validation;
using PrTooling.Core.Validation.Schema;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// WI-04 acceptance (h1) and (h2): README §9.2 stage 2 "Typed values". A schema-valid value the C#
/// types cannot hold exactly is INV-SCHEMA at the value's own pointer, never <c>""</c>, for PrStory
/// and ReviewState alike, and the WI-03 reader rejects and accepts exactly the same values.
/// </summary>
public sealed class TypedValueTests
{
    public static TheoryData<DocumentKind> KindsData => Kinds();

    // (h2) negative rows, plus my own (marked +).
    public static TheoryData<DocumentKind, string> BadIntegers => Cross(
        "7.0",
        "7e0",
        "2147483648",
        "7.00", // +
        "7E0", // +
        "70e-1", // +
        "0.7e1", // +
        "99999999999999999999"); // +

    public static TheoryData<DocumentKind, string> GoodIntegers => Cross("2147483647", "1", "7");

    public static TheoryData<DocumentKind, string> BadDateTimes => Cross(
        "2026-01-01", // date only
        "2026-01-01T00:00:00", // no offset
        "2026-01-01T00:00Z", // no seconds
        "2026-01-01T24:00:00Z",
        "2026-01-01t00:00:00Z", // lowercase t
        "2026-01-01T00:00:00z", // lowercase z
        "2026-01-01T00:00:00.12345678Z", // 8-digit fraction
        "2026-01-01T00:00:00.Z", // empty fraction
        "2026-01-01T00:00:00+14:01",
        "0000-01-01T00:00:00Z",
        "0001-01-01T00:00:00+01:00", // UTC instant before 0001-01-01
        "9999-12-31T23:59:59-01:00", // UTC instant after 9999-12-31
        "2026-06-30T23:59:60Z", // + leap second
        "2026-02-30T00:00:00Z", // + not a calendar date
        "2025-02-29T00:00:00Z", // + not a leap year
        "2026-13-01T00:00:00Z", // + month 13
        "2026-00-01T00:00:00Z", // + month 0
        "2026-01-00T00:00:00Z", // + day 0
        "2026-01-01T00:60:00Z", // + minute 60
        "2026-01-01T00:00:00-14:01", // +
        "2026-01-01T00:00:00+05:60", // + offset minute 60
        "2026-01-01T00:00:00+0500", // + offset without colon
        "2026-01-01T00:00:00+05", // + offset without minutes
        "2026-01-01 00:00:00Z", // + space for T
        "2026-01-01T00:00:00Z ", // + trailing space
        " 2026-01-01T00:00:00Z", // + leading space
        "2026-01-01T00:00:00ZZ", // + two offsets
        "2026-01-01T00:00:00.1234567", // + fraction, no offset
        "2026-01-01T00:00:00.-1Z", // + sign in fraction
        "+2026-01-01T00:00:00Z", // + signed year
        "20260-01-01T00:00:00Z", // + five-digit year
        "2026-1-01T00:00:00Z", // + one-digit month
        "٢٠٢٦-01-01T00:00:00Z", // + Arabic-Indic digits in the year
        "2026-01-01T00:00:00+05:00x", // + junk after the offset
        "2026-01-01T00:00:00+05x00", // + offset separator not a colon
        "2026-01-01T00:00:00x05:00", // + offset sign not + or -
        "2026x01-01T00:00:00Z", // + first date separator
        "2026-01x01T00:00:00Z", // + second date separator
        "2026-01-01T00x00:00Z", // + first time separator
        "2026-01-01T00:00x00Z", // + second time separator
        "");

    public static TheoryData<DocumentKind, string> GoodDateTimes => Cross(
        "2026-01-01T00:00:00Z",
        "2026-01-01T00:00:00.1234567Z", // 7-digit fraction
        "2026-01-01T00:00:00.1Z",
        "2026-01-01T00:00:00+14:00",
        "2026-01-01T00:00:00-14:00",
        "2026-01-01T05:30:00+05:30",
        "0001-01-01T00:00:00Z",
        "9999-12-31T23:59:59.9999999Z",
        "0001-01-01T00:00:00-14:00", // Elrond RC-1 boundary probe
        "9999-12-31T23:59:59.9999999+14:00", // Elrond RC-1 boundary probe
        "2024-02-29T23:59:59Z", // + leap day
        "2026-01-01T00:00:00-00:00"); // + RFC 3339 "unknown local offset", still an offset

    [Theory]
    [MemberData(nameof(BadIntegers))]
    public void A_schema_valid_integer_the_types_cannot_hold_is_inv_schema_at_its_pointer(DocumentKind kind, string literal)
    {
        string document = Replace(ExampleText(kind), "\"number\": 42", $"\"number\": {literal}");

        Violation violation = Assert.Single(Validate(kind, document).Violations);

        Assert.Equal((ViolationCodes.Schema, "/prRef/number", TypedValueRules.IntegerMessage), (violation.Code, violation.Pointer, violation.Message));
        Assert.ThrowsAny<JsonException>(() => Read(kind, document));
    }

    [Theory]
    [MemberData(nameof(GoodIntegers))]
    public void An_integer_literal_up_to_int32_max_passes_stage_2(DocumentKind kind, string literal)
    {
        string document = Replace(ExampleText(kind), "\"number\": 42", $"\"number\": {literal}");

        // Stage 4 may object to the number (links name PR 42); stage 2 must not.
        Assert.DoesNotContain(Validate(kind, document).Violations, v => v.Code == ViolationCodes.Schema);
        _ = Read(kind, document);
    }

    [Theory]
    [MemberData(nameof(BadDateTimes))]
    public void A_date_time_outside_the_strict_rule_is_inv_schema_at_its_pointer(DocumentKind kind, string value)
    {
        (string member, string pointer) = DateMember(kind);
        string document = ReplaceDate(kind, value);

        Violation violation = Assert.Single(Validate(kind, document).Violations);

        Assert.Equal((ViolationCodes.Schema, pointer, TypedValueRules.DateTimeMessage), (violation.Code, violation.Pointer, violation.Message));
        Assert.ThrowsAny<JsonException>(() => Read(kind, document));
        Assert.NotEqual(string.Empty, member);
    }

    [Theory]
    [MemberData(nameof(GoodDateTimes))]
    public void A_date_time_inside_the_strict_rule_is_valid_and_reads_losslessly(DocumentKind kind, string value)
    {
        string document = ReplaceDate(kind, value);

        Assert.Empty(Validate(kind, document).Violations);
        DateTimeOffset read = kind == DocumentKind.Story
            ? PrToolJson.ReadPrStory(document).GeneratedAt!.Value
            : PrToolJson.ReadReviewState(document).UpdatedAt;

        // Lossless: the canonical writer gives back the same instant and offset.
        Assert.Equal(read, Rfc3339DateTimeOffsetConverter.Parse(Rfc3339DateTimeOffsetConverter.Format(read)));
        Assert.Equal(read.Offset, Rfc3339DateTimeOffsetConverter.Parse(Rfc3339DateTimeOffsetConverter.Format(read))!.Value.Offset);
    }

    [Fact]
    public void A_typed_value_inside_an_array_and_a_nested_object_is_reported_at_its_own_pointer()
    {
        // ReviewState intervals (items of items) and the story's comment createdAt and group order.
        string state = Replace(ExampleText(DocumentKind.ReviewState), "{ \"startLine\": 23, \"endLine\": 29 }", "{ \"startLine\": 23, \"endLine\": 29.0 }");
        Violation v1 = Assert.Single(Validate(DocumentKind.ReviewState, state).Violations);
        Assert.Equal((ViolationCodes.Schema, "/reviewedRanges/1/intervals/1/endLine"), (v1.Code, v1.Pointer));

        var root = System.Text.Json.Nodes.JsonNode.Parse(ExampleStory)!.AsObject();
        root["comments"]![1]!["createdAt"] = "2026-01-01T00:00:00";
        root["groups"]![2]!["order"] = System.Text.Json.Nodes.JsonNode.Parse("1e0");
        ValidationResult result = Validate(DocumentKind.Story, root.ToJsonString());
        Assert.Equal(
            [(ViolationCodes.Schema, "/comments/1/createdAt"), (ViolationCodes.Schema, "/groups/2/order")],
            result.Violations.Select(v => (v.Code, v.Pointer)));
    }

    [Theory]
    [MemberData(nameof(KindsData))]
    public void Every_bad_typed_value_is_reported_once_each(DocumentKind kind)
    {
        string document = ReplaceDate(kind, "2026-01-01");
        document = Replace(document, "\"number\": 42", "\"number\": 42.0");

        (_, string datePointer) = DateMember(kind);
        Assert.Equal(
            new[] { "/prRef/number", datePointer }.Order(StringComparer.Ordinal),
            Validate(kind, document).Violations.Select(v => v.Pointer));
    }

    [Theory]
    [MemberData(nameof(KindsData))]
    public void A_shape_failure_and_a_bad_typed_value_in_one_document_report_both(DocumentKind kind)
    {
        // Elrond advisory B3: README §9.2 stage 2, "whether or not the JSON Schema shape check passes".
        (_, string datePointer) = DateMember(kind);
        string document = ReplaceDate(kind, "2026-01-01T00:00:00");
        string current = kind == DocumentKind.Story ? "1.1" : "1.0";
        document = Replace(document, $"\"schemaVersion\": \"{current}\",", $"\"schemaVersion\": \"{current}\", \"unknownMember\": 1,");

        ValidationResult result = Validate(kind, document);

        Assert.All(result.Violations, v => Assert.Equal(ViolationCodes.Schema, v.Code));
        Assert.Contains(result.Violations, v => v.Pointer == string.Empty && v.Message.Contains("does not allow", StringComparison.Ordinal));
        Assert.Contains(result.Violations, v => v.Pointer == datePointer && v.Message == TypedValueRules.DateTimeMessage);
    }

    [Theory]
    [MemberData(nameof(KindsData))]
    public void A_bad_typed_value_with_an_unsupported_version_is_inv_ver_1_only(DocumentKind kind)
    {
        // Stage 1 does not check typed values (README §9.2 stage 2 lead-in).
        string document = ReplaceDate(kind, "2026-01-01");
        document = Replace(document, $"\"schemaVersion\": \"{(kind == DocumentKind.Story ? "1.1" : "1.0")}\"", "\"schemaVersion\": \"2.0\"");

        Violation violation = Assert.Single(Validate(kind, document).Violations);
        Assert.Equal(ViolationCodes.Ver1, violation.Code);
    }

    [Theory]
    [MemberData(nameof(KindsData))]
    public void A_wrongly_typed_value_is_a_shape_failure_only_not_also_a_typed_value(DocumentKind kind)
    {
        // A fraction is not a schema integer, and a number is not a date-time string: one shape violation each.
        string document = Replace(ExampleText(kind), "\"number\": 42", "\"number\": 42.5");
        Violation violation = Assert.Single(Validate(kind, document).Violations);
        Assert.Equal((ViolationCodes.Schema, "/prRef/number"), (violation.Code, violation.Pointer));
        Assert.NotEqual(TypedValueRules.IntegerMessage, violation.Message);
    }

    [Fact]
    public void The_typed_value_walk_follows_ref_all_any_one_of_and_then_but_not_if_or_not()
    {
        SchemaSet set = SchemaSet.Load(["""
            {
              "$id": "urn:test:typed",
              "$defs": { "i": { "type": "integer" }, "d": { "format": "date-time" } },
              "properties": {
                "ref": { "$ref": "#/$defs/i" },
                "all": { "allOf": [ { "type": "integer" } ] },
                "any": { "anyOf": [ { "type": "string" }, { "type": "integer" } ] },
                "one": { "oneOf": [ { "type": "string" }, { "$ref": "#/$defs/d" } ] },
                "then": { "if": { "type": "string" }, "then": { "format": "date-time" } },
                "if": { "if": { "type": "integer" } },
                "not": { "not": { "type": "integer" } },
                "items": { "items": { "type": "integer" } },
                "extra": { "additionalProperties": { "type": "integer" } },
                "email": { "format": "email" },
                "number": { "type": "number" }
              }
            }
            """]);
        using JsonDocument instance = JsonDocument.Parse("""
            {"ref":1.0,"all":1.0,"any":1.0,"one":"x","then":"y","if":1.0,"not":1.0,"items":[1,2e0],"extra":{"k":3.0},"email":"x","number":1.0}
            """);

        Assert.Equal(
            ["/ref", "/all", "/any", "/one", "/then", "/items/1", "/extra/k"],
            set.EvaluateTypedValues("urn:test:typed", instance.RootElement).Select(e => e.Pointer));
    }

    [Fact]
    public void The_typed_value_walk_reports_a_value_reached_by_two_branches_once()
    {
        SchemaSet set = SchemaSet.Load(["""
            { "$id": "urn:test:twice", "allOf": [ { "type": "integer" }, { "type": "integer" } ], "anyOf": [ { "type": "integer" } ] }
            """]);
        using JsonDocument instance = JsonDocument.Parse("1.0");

        Assert.Equal([string.Empty], set.EvaluateTypedValues("urn:test:twice", instance.RootElement).Select(e => e.Pointer));
    }

    [Fact]
    public void The_typed_value_walk_escapes_member_names_in_its_pointers()
    {
        SchemaSet set = SchemaSet.Load(["""
            { "$id": "urn:test:escape", "properties": { "a/b~c": { "type": "integer" } } }
            """]);
        using JsonDocument instance = JsonDocument.Parse("""{"a/b~c":1.0}""");

        Assert.Equal(["/a~1b~0c"], set.EvaluateTypedValues("urn:test:escape", instance.RootElement).Select(e => e.Pointer));
    }

    [Fact]
    public void The_typed_value_walk_stops_on_a_ref_loop_that_does_not_descend()
    {
        SchemaSet set = SchemaSet.Load(["""
            { "$id": "urn:test:loop", "type": "integer", "anyOf": [ { "$ref": "#" } ] }
            """]);
        using JsonDocument instance = JsonDocument.Parse("1.0");

        Assert.Equal([string.Empty], set.EvaluateTypedValues("urn:test:loop", instance.RootElement).Select(e => e.Pointer));
    }

    [Fact]
    public void The_integer_rule_on_its_own()
    {
        Assert.True(IsInt("0"));
        Assert.True(IsInt("2147483647"));
        Assert.True(IsInt("-1"));
        Assert.False(IsInt("2147483648"));
        Assert.False(IsInt("1.0"));
        Assert.False(IsInt("1e0"));
        Assert.False(IsInt("1E0"));

        static bool IsInt(string literal)
        {
            using JsonDocument doc = JsonDocument.Parse(literal);
            return TypedValueRules.IsInt32Literal(doc.RootElement);
        }
    }

    [Fact]
    public void Parse_keeps_the_written_offset_and_the_fraction()
    {
        DateTimeOffset value = Rfc3339DateTimeOffsetConverter.Parse("2026-03-04T05:06:07.0000001-09:30")!.Value;

        Assert.Equal(new DateTimeOffset(2026, 3, 4, 5, 6, 7, new TimeSpan(-9, -30, 0)).AddTicks(1), value);
        Assert.Equal(new TimeSpan(-9, -30, 0), value.Offset);
        Assert.Equal(1230000, Rfc3339DateTimeOffsetConverter.Parse("2026-03-04T05:06:07.123Z")!.Value.Ticks % TimeSpan.TicksPerSecond);
        Assert.Null(Rfc3339DateTimeOffsetConverter.Parse(null));
    }

    private static TheoryData<DocumentKind, string> Cross(params string[] values)
    {
        var data = new TheoryData<DocumentKind, string>();
        foreach (DocumentKind kind in new[] { DocumentKind.Story, DocumentKind.ReviewState })
        {
            foreach (string value in values)
            {
                data.Add(kind, value);
            }
        }

        return data;
    }

    private static (string Member, string Pointer) DateMember(DocumentKind kind) =>
        kind == DocumentKind.Story ? ("generatedAt", "/generatedAt") : ("updatedAt", "/updatedAt");

    private static string ReplaceDate(DocumentKind kind, string value)
    {
        string current = kind == DocumentKind.Story ? "\"generatedAt\": \"2026-12-09T12:00:00Z\"" : "\"updatedAt\": \"2026-12-09T12:30:00Z\"";
        (string member, _) = DateMember(kind);
        return Replace(ExampleText(kind), current, $"\"{member}\": {JsonSerializer.Serialize(value)}");
    }

    private static string Replace(string text, string current, string replacement)
    {
        Assert.Equal(1, Count(text, current));
        return text.Replace(current, replacement, StringComparison.Ordinal);
    }

    private static object Read(DocumentKind kind, string document) =>
        kind == DocumentKind.Story
            ? PrToolJson.ReadPrStory(Encoding.UTF8.GetBytes(document))
            : PrToolJson.ReadReviewState(Encoding.UTF8.GetBytes(document));
}
