using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Core.Json;
using PrTooling.Core.Model;

namespace PrTooling.Core.Tests.Json;

/// <summary>
/// WI-03 acceptance (c): unknown properties are rejected, at every level. Also the other strictness
/// the C# types share with the schema: duplicates, missing required members, nulls, enum spelling,
/// numbers as numbers, the tour-step oneOf.
/// </summary>
public sealed class StrictReadingTests
{
    public static TheoryData<string> PrStoryUnknownPropertyPointers { get; } = new(
        "",
        "/prRef",
        "/producer",
        "/changes/0",
        "/changes/0/selection/0",
        "/changes/0/anchor",
        "/groups/0",
        "/comments/0",
        "/comments/0/author",
        "/comments/0/anchor",
        "/tours/0",
        "/tours/0/steps/0",
        "/tours/0/steps/2/anchor");

    public static TheoryData<string> ReviewStateUnknownPropertyPointers { get; } = new(
        "",
        "/prRef",
        "/reviewer",
        "/reviewedRanges/0",
        "/reviewedRanges/0/intervals/0");

    [Theory]
    [MemberData(nameof(PrStoryUnknownPropertyPointers))]
    public void PrStory_rejects_an_unknown_property(string jsonPointer)
    {
        JsonNode doc = Example("prstory.example.json");
        ((JsonObject)Resolve(doc, jsonPointer)).Add("unexpectedField", "x");

        JsonException ex = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
        Assert.Contains("unexpectedField", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(ReviewStateUnknownPropertyPointers))]
    public void ReviewState_rejects_an_unknown_property(string jsonPointer)
    {
        JsonNode doc = Example("reviewstate.example.json");
        ((JsonObject)Resolve(doc, jsonPointer)).Add("unexpectedField", "x");

        JsonException ex = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadReviewState(doc.ToJsonString()));
        Assert.Contains("unexpectedField", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Property_names_are_case_sensitive()
    {
        string json = Example("prstory.example.json").ToJsonString().Replace("\"diffFingerprint\"", "\"DiffFingerprint\"", StringComparison.Ordinal);

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(json));
    }

    [Fact]
    public void Duplicate_properties_are_rejected()
    {
        string json = Example("prstory.example.json").ToJsonString();
        json = json.Replace("\"number\":42", "\"number\":42,\"number\":43", StringComparison.Ordinal);

        Assert.Contains("\"number\":43", json, StringComparison.Ordinal);
        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(json));
    }

    [Theory]
    [InlineData("", "changes")]
    [InlineData("", "tours")]
    [InlineData("/prRef", "headSha")]
    [InlineData("/changes/0", "anchor")]
    [InlineData("/changes/0", "tags")]
    [InlineData("/comments/0", "links")]
    [InlineData("/comments/0/anchor", "side")]
    public void Missing_required_property_is_rejected(string jsonPointer, string property)
    {
        JsonNode doc = Example("prstory.example.json");
        Assert.True(((JsonObject)Resolve(doc, jsonPointer)).Remove(property));

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Theory]
    [InlineData("/prRef", "owner")]
    [InlineData("/changes/0", "anchor")]
    [InlineData("/changes/0", "tags")]
    public void Null_for_a_required_property_is_rejected(string jsonPointer, string property)
    {
        JsonNode doc = Example("prstory.example.json");
        ((JsonObject)Resolve(doc, jsonPointer))[property] = null;

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Theory]
    [InlineData("/changes")]
    [InlineData("/groups")]
    [InlineData("/ungroupedChangeIds")]
    [InlineData("/comments")]
    [InlineData("/tours")]
    [InlineData("/changes/0/selection")]
    [InlineData("/changes/0/tags")]
    [InlineData("/groups/0/changeIds")]
    [InlineData("/comments/0/links")]
    [InlineData("/tours/0/steps")]
    public void Null_list_element_is_rejected(string jsonPointer)
    {
        JsonNode doc = Example("prstory.example.json");
        ((JsonArray)Resolve(doc, jsonPointer)).Add(null);

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Theory]
    [InlineData("/reviewedRanges")]
    [InlineData("/reviewedRanges/0/intervals")]
    public void Null_interval_is_rejected(string jsonPointer)
    {
        JsonNode doc = Example("reviewstate.example.json");
        ((JsonArray)Resolve(doc, jsonPointer)).Add(null);

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadReviewState(doc.ToJsonString()));
    }

    [Theory]
    [InlineData("Head")]
    [InlineData("HEAD")]
    [InlineData("left")]
    [InlineData("base, head")]
    [InlineData("1")]
    public void Enum_must_be_an_exact_schema_value(string side)
    {
        JsonNode doc = Example("prstory.example.json");
        Resolve(doc, "/changes/0/anchor")["side"] = side;

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Fact]
    public void Enum_as_an_integer_is_rejected()
    {
        JsonNode doc = Example("prstory.example.json");
        Resolve(doc, "/changes/0")["kind"] = 0;

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Theory]
    [InlineData("\"42\"")]
    [InlineData("42.0")]
    [InlineData("4.2e1")]
    public void Numbers_must_be_json_integers(string number)
    {
        string json = Example("prstory.example.json").ToJsonString().Replace("\"number\":42", $"\"number\":{number}", StringComparison.Ordinal);

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(json));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"commentId":"cm1","groupId":"g0"}""")]
    [InlineData("""{"groupId":"g0","anchor":{"path":"a","side":"head"}}""")]
    public void Tour_step_must_have_exactly_one_target(string step)
    {
        JsonNode doc = Example("prstory.example.json");
        ((JsonArray)Resolve(doc, "/tours/0/steps"))[0] = JsonNode.Parse(step);

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Theory]
    [InlineData("2026-12-09T12:00:00")]
    [InlineData("2026-12-09 12:00:00Z")]
    [InlineData("2026-12-09")]
    [InlineData("2026-13-09T12:00:00Z")]
    [InlineData("2026-12-09T12:00:00.12345678Z")]
    public void Timestamps_need_a_full_rfc3339_date_time_with_offset(string value)
    {
        JsonNode doc = Example("prstory.example.json");
        doc["generatedAt"] = value;

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Fact]
    public void Comments_and_trailing_commas_are_rejected()
    {
        string json = Example("prstory.example.json").ToJsonString();

        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory("/* c */" + json));
        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(json[..^1] + ",}"));
    }

    [Fact]
    public void Json_null_document_is_rejected()
    {
        Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory("null"));
    }

    [Fact]
    public void Leading_utf8_bom_is_accepted()
    {
        byte[] json = TestRepo.ReadSchemaBytes("examples/prstory.example.json");
        byte[] withBom = [.. "﻿"u8, .. json];

        Assert.Equal(PrToolJson.WriteCanonical(PrToolJson.ReadPrStory(json)), PrToolJson.WriteCanonical(PrToolJson.ReadPrStory(withBom)));
    }

    [Fact]
    public void Optional_properties_may_be_absent()
    {
        JsonNode doc = Example("prstory.example.json");
        JsonObject root = doc.AsObject();
        root.Remove("$schema");
        root.Remove("generatedAt");
        JsonObject change = Resolve(doc, "/changes/0").AsObject();
        change.Remove("selection");
        change.Remove("class");
        change.Remove("reason");

        PrStory story = PrToolJson.ReadPrStory(doc.ToJsonString());

        Assert.Null(story.Schema);
        Assert.Null(story.GeneratedAt);
        Assert.Null(story.Changes[0].Selection);
        Assert.Null(story.Changes[0].Class);
        Assert.DoesNotContain("\"class\"", Encoding.UTF8.GetString(PrToolJson.WriteCanonical(story)).Split("\"id\": \"c2\"")[0], StringComparison.Ordinal);
    }

    internal static JsonNode Example(string file) =>
        JsonNode.Parse(TestRepo.ReadSchemaBytes("examples/" + file))!;

    internal static JsonNode Resolve(JsonNode root, string jsonPointer)
    {
        JsonNode node = root;
        foreach (string token in jsonPointer.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            node = node is JsonArray array ? array[int.Parse(token, System.Globalization.CultureInfo.InvariantCulture)]! : node[token]!;
        }

        return node;
    }
}
