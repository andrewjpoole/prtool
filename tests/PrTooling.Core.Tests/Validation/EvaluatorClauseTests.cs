using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Core.Validation;
using PrTooling.Core.Validation.Schema;
using static PrTooling.Core.Tests.Validation.ValidationTestData;

namespace PrTooling.Core.Tests.Validation;

/// <summary>
/// Elrond RC2 (REJECT 438d5dbd): evaluator clauses that the strict typed read used to mask. Each is
/// tested on <see cref="SchemaSet"/> itself, so a later stage cannot hide a regression.
/// </summary>
public sealed class EvaluatorClauseTests
{
    private const string Id = "urn:test:clause";

    [Fact]
    public void Const_compares_json_values_not_raw_text()
    {
        SchemaSet set = Load("""{ "const": "move" }""");

        Assert.Empty(Evaluate(set, "\"\\u006dove\""));
        Assert.Empty(Evaluate(set, "\"mov\\u0065\""));
        Assert.Single(Evaluate(set, "\"Move\""));
    }

    [Fact]
    public void An_escaped_retro_author_kind_still_triggers_the_then_clause()
    {
        // Elrond's probe: with raw-text const, "\u0072etroAuthor" skips the then-clause, so a
        // retroAuthor producer without model passes. It must be INV-SCHEMA at /producer.
        JsonObject root = JsonNode.Parse(ExampleStory)!.AsObject();
        root["producer"]!.AsObject().Remove("model");
        string text = root.ToJsonString().Replace("\"kind\":\"retroAuthor\"", "\"kind\":\"\\u0072etroAuthor\"", StringComparison.Ordinal);
        Assert.Contains("\\u0072etroAuthor", text, StringComparison.Ordinal);

        ValidationResult result = Validate(DocumentKind.Story, text);

        Violation violation = Assert.Single(result.Violations);
        Assert.Equal((ViolationCodes.Schema, "/producer"), (violation.Code, violation.Pointer));
        Assert.Contains("\"model\"", violation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void One_of_with_zero_matches_is_reported()
    {
        SchemaSet set = Load("""{ "oneOf": [ { "required": ["a"] }, { "required": ["b"] } ] }""");

        SchemaError error = Assert.Single(Evaluate(set, "{}"));
        Assert.Equal(string.Empty, error.Pointer);
        Assert.Contains("matches 0 of the alternatives", error.Message, StringComparison.Ordinal);
        Assert.Empty(Evaluate(set, """{"a":1}"""));
        Assert.Contains("matches 2 of", Assert.Single(Evaluate(set, """{"a":1,"b":1}""")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void One_of_with_zero_matches_is_reported_on_the_real_tour_step_schema()
    {
        // A tour step with none of commentId, groupId or anchor: the evaluator, not the typed read, reports it.
        using JsonDocument instance = JsonDocument.Parse(WithTour("""{"id":"t1","title":"t","steps":[{}]}"""));
        IReadOnlyList<SchemaError> errors = DocumentStages.Schemas.Evaluate(DocumentStages.PrStorySchemaId, instance.RootElement);

        Assert.Contains(errors, e => e.Pointer == "/tours/0/steps/0" && e.Message.Contains("matches 0 of", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_required_name_that_is_not_first_is_reported()
    {
        SchemaSet set = Load("""{ "required": ["a", "b", "c"] }""");

        Assert.Equal(["is missing the required member \"b\""], Evaluate(set, """{"a":1,"c":1}""").Select(e => e.Message));
        Assert.Equal(["is missing the required member \"c\""], Evaluate(set, """{"a":1,"b":1}""").Select(e => e.Message));
        Assert.Equal(2, Evaluate(set, """{"a":1}""").Count);
    }

    [Fact]
    public void A_missing_required_name_that_is_not_first_is_reported_on_the_real_schema()
    {
        // prRef requires owner, repo, number, baseSha, headSha: drop the last one only.
        JsonObject root = JsonNode.Parse(ExampleStory)!.AsObject();
        root["prRef"]!.AsObject().Remove("headSha");
        using JsonDocument instance = JsonDocument.Parse(root.ToJsonString());

        SchemaError error = Assert.Single(DocumentStages.Schemas.Evaluate(DocumentStages.PrStorySchemaId, instance.RootElement));
        Assert.Equal(("/prRef", "is missing the required member \"headSha\""), (error.Pointer, error.Message));
    }

    [Fact]
    public void A_pattern_that_times_out_fails_closed()
    {
        // Elrond's E-22 probe: catastrophic backtracking reaches the 2 s match timeout; the value is
        // reported as not matching, never accepted.
        SchemaSet set = Load("""{ "type": "string", "pattern": "^(a|aa)+$" }""");
        string input = JsonSerializer.Serialize(new string('a', 50) + "!");

        var watch = Stopwatch.StartNew();
        IReadOnlyList<SchemaError> errors = Evaluate(set, input);
        watch.Stop();

        // Precondition: the timeout path ran (a fast engine that finishes would make this row vacuous).
        Assert.True(watch.Elapsed >= TimeSpan.FromSeconds(1.5), $"the match finished in {watch.Elapsed} without timing out");
        SchemaError error = Assert.Single(errors);
        Assert.Contains("does not match the schema pattern", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Dependent_required_checks_every_need()
    {
        // Elrond A5 (not reachable with the v1 schemas, which name one need each).
        SchemaSet set = Load("""{ "dependentRequired": { "s": ["a", "b"] } }""");

        Assert.Empty(Evaluate(set, """{"s":1,"a":1,"b":1}"""));
        Assert.Contains("must also have \"b\"", Assert.Single(Evaluate(set, """{"s":1,"a":1}""")).Message, StringComparison.Ordinal);
        Assert.Contains("must also have \"a\"", Assert.Single(Evaluate(set, """{"s":1,"b":1}""")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Boolean_type_accepts_true_and_false()
    {
        // Elrond A5: boolean false.
        SchemaSet set = Load("""{ "type": "boolean" }""");

        Assert.Empty(Evaluate(set, "true"));
        Assert.Empty(Evaluate(set, "false"));
        Assert.Single(Evaluate(set, "0"));
    }

    [Fact]
    public void Additional_properties_never_apply_to_a_declared_member()
    {
        // Whatever the member name's length: a declared member is checked by its own schema only.
        string name = new('n', 1001);
        SchemaSet set = Load($$"""{ "properties": { "{{name}}": { "type": "integer" } }, "additionalProperties": false }""");

        Assert.Empty(Evaluate(set, $$"""{"{{name}}":1}"""));
        Assert.Single(Evaluate(set, $$"""{"{{name}}":1,"x":1}"""));
    }

    private static string WithTour(string tour)
    {
        JsonObject root = JsonNode.Parse(ExampleStory)!.AsObject();
        root["tours"] = new JsonArray(JsonNode.Parse(tour));
        return root.ToJsonString();
    }

    private static SchemaSet Load(string schema)
    {
        JsonObject node = JsonNode.Parse(schema)!.AsObject();
        node["$id"] = Id;
        return SchemaSet.Load([node.ToJsonString()]);
    }

    private static List<SchemaError> Evaluate(SchemaSet set, string instance)
    {
        using JsonDocument doc = JsonDocument.Parse(instance);
        return [.. set.Evaluate(Id, doc.RootElement)];
    }
}
