using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Core.Validation;
using PrTooling.Core.Validation.Schema;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// The closed-keyword JSON Schema evaluator (design review 2026-12-11): it refuses what it does not
/// implement, its keyword set covers exactly the v1 schemas, lengths count code points, and numbers
/// compare exactly.
/// </summary>
public sealed class SchemaSetTests
{
    private const string Id = "urn:test:1";

    [Fact]
    public void Keyword_inventory_of_both_schemas_is_a_subset_of_the_supported_set()
    {
        // Walked independently of the evaluator: every member name of every schema object.
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in new[] { "prstory.v1.schema.json", "reviewstate.v1.schema.json" })
        {
            using JsonDocument schema = JsonDocument.Parse(TestRepo.ReadSchemaBytes(file));
            CollectKeywords(schema.RootElement, used);
        }

        Assert.Subset(SchemaSet.SupportedKeywords.ToHashSet(StringComparer.Ordinal), used);
        Assert.Equal(used.Order(StringComparer.Ordinal), DocumentStages.Schemas.KeywordsInUse.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Supported_keywords_are_exactly_the_design_review_list()
    {
        string[] expected =
        [
            "$defs", "$id", "$ref", "$schema", "additionalProperties", "allOf", "anyOf", "const", "dependentRequired",
            "description", "enum", "format", "if", "items", "maxLength", "minItems", "minLength", "minimum", "not",
            "oneOf", "pattern", "properties", "required", "then", "title", "type", "uniqueItems",
        ];

        Assert.Equal(expected, SchemaSet.SupportedKeywords.Order(StringComparer.Ordinal));
    }

    public static TheoryData<string> UnsupportedKeywords =>
    [
        "maxItems", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "maxProperties", "minProperties",
        "patternProperties", "propertyNames", "prefixItems", "contains", "else", "dependentSchemas", "unevaluatedProperties",
        "unevaluatedItems", "$anchor", "$dynamicRef", "$dynamicAnchor", "$comment", "$vocabulary", "examples", "default",
        "deprecated", "readOnly", "writeOnly", "contentEncoding", "definitions", "dependencies", "$recursiveRef", "x-custom",
    ];

    [Theory]
    [MemberData(nameof(UnsupportedKeywords))]
    public void An_unsupported_keyword_anywhere_fails_the_load(string keyword)
    {
        // At the root, in a property schema, and in an unreferenced $defs entry.
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { [keyword] = 1 }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["properties"] = new JsonObject { ["a"] = new JsonObject { [keyword] = 1 } } }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$defs"] = new JsonObject { ["unused"] = new JsonObject { [keyword] = 1 } } }));
    }

    [Fact]
    public void The_refusal_names_the_closed_keyword_list_not_a_missing_implementation()
    {
        SchemaLoadException ex = Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["maxItems"] = 1 }));
        Assert.Contains("is not supported by the closed-keyword evaluator", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Property_names_match_ordinally_so_a_case_variant_is_an_additional_member()
    {
        SchemaSet set = Load(new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["title"] = new JsonObject { ["type"] = "string" } },
            ["additionalProperties"] = false,
        });

        Assert.Empty(Evaluate(set, Id, """{"title":"x"}"""));
        SchemaError error = Assert.Single(Evaluate(set, Id, """{"Title":"x"}"""));
        Assert.Equal(string.Empty, error.Pointer);
        Assert.Contains("member 1 of the object", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Structural_refusals_fail_the_load()
    {
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$defs"] = new JsonObject { ["a"] = new JsonObject { ["$id"] = "urn:x" } } }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$schema"] = "http://json-schema.org/draft-07/schema#" }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$defs"] = new JsonObject { ["a"] = new JsonObject { ["$schema"] = SchemaSet.Draft202012 } } }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$ref"] = "urn:other:1#/x" }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$ref"] = "#/$defs/missing" }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$ref"] = "urn:test:1" }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["$ref"] = "#/%24defs/a", ["$defs"] = new JsonObject { ["a"] = true } }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["then"] = true }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["type"] = "date" }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["anyOf"] = new JsonArray() }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["minLength"] = -1 }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["minLength"] = 1.5 }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["required"] = new JsonArray(1) }));
        Assert.Throws<SchemaLoadException>(() => Load(new JsonObject { ["pattern"] = "\\b" }));
        Assert.Throws<SchemaLoadException>(() => SchemaSet.Load(["{}"]));
        Assert.Throws<SchemaLoadException>(() => SchemaSet.Load(["[]"]));
        Assert.Throws<SchemaLoadException>(() => SchemaSet.Load(["{\"$id\":\"urn:a\"}", "{\"$id\":\"urn:a\"}"]));
        Assert.Throws<SchemaLoadException>(() => SchemaSet.Load(["{"]));
    }

    [Fact]
    public void A_ref_into_another_registered_schema_resolves()
    {
        SchemaSet set = SchemaSet.Load(["{\"$id\":\"urn:a\",\"$defs\":{\"s\":{\"type\":\"string\"}}}", "{\"$id\":\"urn:b\",\"$ref\":\"urn:a#/$defs/s\"}"]);

        Assert.Empty(Evaluate(set, "urn:b", "\"x\""));
        Assert.Single(Evaluate(set, "urn:b", "1"));
    }

    [Fact]
    public void Max_length_counts_code_points_not_utf16_units()
    {
        SchemaSet set = Load(new JsonObject { ["maxLength"] = 2, ["minLength"] = 2 });

        Assert.Empty(Evaluate(set, Id, Json("\U0001F600\U0001F600")));
        Assert.Single(Evaluate(set, Id, Json("\U0001F600")));
        Assert.Single(Evaluate(set, Id, Json("\U0001F600\U0001F600a")));
    }

    [Fact]
    public void Path_max_length_is_4096_code_points_in_the_real_schema()
    {
        // RA-4 boundary rows: max and max+1, ASCII and astral, through the PrStory schema's $defs/path.
        SchemaSet set = SchemaSet.Load([
            DocumentStages.ReadResource(DocumentStages.PrStoryResource),
            "{\"$id\":\"urn:p\",\"$ref\":\"urn:prtool:schema:prstory:1#/$defs/path\"}",
        ]);

        Assert.Empty(Evaluate(set, "urn:p", Json(new string('a', 4096))));
        Assert.NotEmpty(Evaluate(set, "urn:p", Json(new string('a', 4097))));
        Assert.Empty(Evaluate(set, "urn:p", Json(string.Concat(Enumerable.Repeat("\U0001F600", 4096)))));
        Assert.NotEmpty(Evaluate(set, "urn:p", Json(string.Concat(Enumerable.Repeat("\U0001F600", 4097)))));
        Assert.NotEmpty(Evaluate(set, "urn:p", Json(string.Empty)));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("1.0", true)]
    [InlineData("1e2", true)]
    [InlineData("1.5e1", true)]
    [InlineData("1E+400", true)]
    [InlineData("-0", true)]
    [InlineData("0.0", true)]
    [InlineData("1.5", false)]
    [InlineData("1e-1", false)]
    [InlineData("10e-1", true)]
    [InlineData("\"1\"", false)]
    [InlineData("true", false)]
    [InlineData("null", false)]
    public void Integer_is_a_number_with_no_fractional_part(string instance, bool valid)
    {
        SchemaSet set = Load(new JsonObject { ["type"] = "integer" });

        Assert.Equal(valid, Evaluate(set, Id, instance).Count == 0);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("1.0", true)]
    [InlineData("0.1e1", true)]
    [InlineData("0.999999999999999999999999", false)]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("1E+400", true)]
    [InlineData("-1E+400", false)]
    [InlineData("100000000000000000000000000000000", true)]
    public void Minimum_compares_exact_values(string instance, bool valid)
    {
        SchemaSet set = Load(new JsonObject { ["minimum"] = 1 });

        Assert.Equal(valid, Evaluate(set, Id, instance).Count == 0);
    }

    [Fact]
    public void Unique_items_enum_and_const_use_json_equality()
    {
        SchemaSet unique = Load(new JsonObject { ["uniqueItems"] = true });
        Assert.Empty(Evaluate(unique, Id, "[\"a\",\"b\",1,{\"a\":1}]"));
        Assert.Equal(["/1"], Evaluate(unique, Id, "[\"a\",\"a\"]").Select(e => e.Pointer));
        Assert.Equal(["/1"], Evaluate(unique, Id, "[1,1.0]").Select(e => e.Pointer));
        Assert.Equal(["/1"], Evaluate(unique, Id, "[{\"a\":1,\"b\":2},{\"b\":2,\"a\":1}]").Select(e => e.Pointer));
        Assert.Empty(Evaluate(unique, Id, "[[1,2],[2,1]]"));

        SchemaSet enumSet = Load(new JsonObject { ["enum"] = new JsonArray("a", 2) });
        Assert.Empty(Evaluate(enumSet, Id, "2.0"));
        Assert.Single(Evaluate(enumSet, Id, "\"A\""));

        SchemaSet constSet = Load(new JsonObject { ["const"] = "move" });
        Assert.Empty(Evaluate(constSet, Id, "\"move\""));
        Assert.Single(Evaluate(constSet, Id, "\"add\""));
    }

    [Fact]
    public void Applicators_follow_2020_12()
    {
        SchemaSet set = Load(JsonNode.Parse("""
            {
              "properties": {
                "one": { "oneOf": [ { "type": "string" }, { "minLength": 2 } ] },
                "any": { "anyOf": [ { "type": "integer" }, { "pattern": "^x" } ] },
                "not": { "not": { "required": ["a"] } },
                "cond": { "if": { "required": ["k"] }, "then": { "required": ["v"] } },
                "dep": { "dependentRequired": { "s": ["e"] } },
                "all": { "allOf": [ { "type": "object" }, { "required": ["z"] } ] }
              }
            }
            """)!.AsObject());

        Assert.Empty(Evaluate(set, Id, """{"one":"a","any":"xy","not":{"b":1},"cond":{"k":1,"v":1},"dep":{"e":1},"all":{"z":1}}"""));
        Assert.Equal(["/one"], Evaluate(set, Id, """{"one":"ab"}""").Select(e => e.Pointer));
        Assert.Equal(["/any"], Evaluate(set, Id, """{"any":"y"}""").Select(e => e.Pointer));
        Assert.Equal(["/not"], Evaluate(set, Id, """{"not":{"a":1}}""").Select(e => e.Pointer));
        Assert.Equal(["/cond"], Evaluate(set, Id, """{"cond":{"k":1}}""").Select(e => e.Pointer));
        Assert.Empty(Evaluate(set, Id, """{"cond":{"v":1}}"""));
        Assert.Equal(["/dep"], Evaluate(set, Id, """{"dep":{"s":1}}""").Select(e => e.Pointer));
        Assert.Empty(Evaluate(set, Id, """{"dep":{"e":1}}"""));
        Assert.Equal(["/all"], Evaluate(set, Id, """{"all":{}}""").Select(e => e.Pointer));
    }

    [Fact]
    public void Additional_properties_are_reported_at_the_object_without_the_member_name()
    {
        SchemaSet set = Load(new JsonObject { ["additionalProperties"] = false, ["properties"] = new JsonObject { ["a"] = true } });

        SchemaError error = Assert.Single(Evaluate(set, Id, """{"a":1,"S3cret":2}"""));
        Assert.Equal(string.Empty, error.Pointer);
        Assert.DoesNotContain("S3cret", error.Message, StringComparison.Ordinal);
        Assert.Contains("member 2", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Pointers_escape_tilde_and_slash()
    {
        SchemaSet set = Load(new JsonObject { ["properties"] = new JsonObject { ["a/b~c"] = new JsonObject { ["type"] = "string" } } });

        Assert.Equal(["/a~1b~0c"], Evaluate(set, Id, """{"a/b~c":1}""").Select(e => e.Pointer));
    }

    [Fact]
    public void Format_is_an_annotation_only()
    {
        SchemaSet set = Load(new JsonObject { ["format"] = "date-time" });

        Assert.Empty(Evaluate(set, Id, "\"not a date\""));
    }

    [Fact]
    public void Keywords_apply_only_to_their_instance_type()
    {
        SchemaSet set = Load(new JsonObject { ["minLength"] = 5, ["required"] = new JsonArray("a"), ["minItems"] = 2, ["minimum"] = 9 });

        Assert.Empty(Evaluate(set, Id, "true"));
        Assert.Single(Evaluate(set, Id, "\"abc\""));
        Assert.Single(Evaluate(set, Id, "{}"));
        Assert.Single(Evaluate(set, Id, "[1]"));
        Assert.Single(Evaluate(set, Id, "3"));
    }

    [Fact]
    public void Json_number_normalises_and_compares()
    {
        Assert.Equal(JsonNumber.Parse("1"), JsonNumber.Parse("1.000"));
        Assert.Equal(JsonNumber.Parse("100"), JsonNumber.Parse("1e2"));
        Assert.Equal(JsonNumber.Parse("0"), JsonNumber.Parse("-0.0e5"));
        Assert.True(JsonNumber.Parse("0.12").CompareTo(JsonNumber.Parse("0.123")) < 0);
        Assert.True(JsonNumber.Parse("-2").CompareTo(JsonNumber.Parse("-1")) < 0);
        Assert.True(JsonNumber.Parse("1e1000000000000").CompareTo(JsonNumber.Parse("1e999999999999")) > 0);
        Assert.True(JsonNumber.Parse("12").IsInteger);
        Assert.False(JsonNumber.Parse("1.2").IsInteger);
    }

    private static SchemaSet Load(JsonObject schema)
    {
        schema["$id"] = Id;
        return SchemaSet.Load([schema.ToJsonString()]);
    }

    private static List<SchemaError> Evaluate(SchemaSet set, string id, string instance)
    {
        using JsonDocument doc = JsonDocument.Parse(instance);
        return [.. set.Evaluate(id, doc.RootElement)];
    }

    private static string Json(string value) => JsonSerializer.Serialize(value);

    private static void CollectKeywords(JsonElement schema, HashSet<string> used)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (JsonProperty keyword in schema.EnumerateObject())
        {
            used.Add(keyword.Name);
            switch (keyword.Name)
            {
                case "properties" or "$defs":
                    foreach (JsonProperty child in keyword.Value.EnumerateObject())
                    {
                        CollectKeywords(child.Value, used);
                    }

                    break;
                case "items" or "additionalProperties" or "not" or "if" or "then":
                    CollectKeywords(keyword.Value, used);
                    break;
                case "allOf" or "anyOf" or "oneOf":
                    foreach (JsonElement child in keyword.Value.EnumerateArray())
                    {
                        CollectKeywords(child, used);
                    }

                    break;
                default:
                    break;
            }
        }
    }
}
