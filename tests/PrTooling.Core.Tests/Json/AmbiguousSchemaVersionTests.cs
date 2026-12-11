using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Core.Json;

namespace PrTooling.Core.Tests.Json;

/// <summary>
/// WI-04 (ii), acceptance (e): README §9.2 stage 1 reads every root member. A root with two or more
/// <c>schemaVersion</c> members, whatever their values, is INV-SCHEMA and never INV-VER-1, for both
/// readers. Stage 1 speaks only for a well-formed root with exactly one such member.
/// </summary>
public sealed class AmbiguousSchemaVersionTests
{
    public static TheoryData<string> Files() => ["prstory.example.json", "reviewstate.example.json"];

    [Theory]
    [MemberData(nameof(Files))]
    public void Version_2_0_then_1_0_is_inv_schema_not_inv_ver_1(string file)
    {
        AssertInvSchema(file, Doc(file, "\"schemaVersion\":\"2.0\"", "\"schemaVersion\":\"1.0\""));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Version_1_0_then_2_0_is_inv_schema_not_inv_ver_1(string file)
    {
        // A reader that kept the last value would report INV-VER-1 here.
        AssertInvSchema(file, Doc(file, "\"schemaVersion\":\"1.0\"", "\"schemaVersion\":\"2.0\""));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Version_1_0_twice_is_inv_schema(string file)
    {
        // Equal values are still ambiguous; the reader's own message names INV-SCHEMA.
        AssertInvSchema(file, Doc(file, "\"schemaVersion\":\"1.0\"", "\"schemaVersion\":\"1.0\""));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void A_non_string_member_still_counts(string file)
    {
        AssertInvSchema(file, Doc(file, "\"schemaVersion\":2", "\"schemaVersion\":\"2.0\""));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void An_escaped_spelling_of_the_name_counts(string file)
    {
        // RA-3: the scan compares unescaped names, as the deserialiser does.
        AssertInvSchema(file, Doc(file, "\"schema\\u0056ersion\":\"1.0\"", "\"schemaVersion\":\"2.0\""));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Three_members_are_inv_schema(string file)
    {
        AssertInvSchema(file, Doc(file, "\"schemaVersion\":\"2.0\",\"schemaVersion\":\"2.0\"", "\"schemaVersion\":\"2.0\""));
    }

    [Fact]
    public void A_schemaVersion_below_the_root_does_not_count()
    {
        // Only root members count: one root "2.0" stays INV-VER-1 even with a nested "1.0" before it.
        string json = Doc("prstory.example.json", "\"nested\":{\"schemaVersion\":\"1.0\",\"schemaVersion\":\"1.0\"}", "\"schemaVersion\":\"2.0\"");

        SchemaVersionException ex = Assert.Throws<SchemaVersionException>(() => PrToolJson.ReadPrStory(json));
        Assert.Equal("INV-VER-1", ex.Code);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":\"2.0\",")]
    [InlineData("{\"schemaVersion\":\"2.0\",\"x\":}")]
    [InlineData("{\"schemaVersion\":\"2.0\"} x")]
    [InlineData("{\"schemaVersion\":\"2.0\"}{}")]
    [InlineData("{\"schemaVersion\":\"2.0\"} /* c */")]
    public void Malformed_json_with_one_unsupported_version_is_not_inv_ver_1(string json)
    {
        // Stage 1 needs a well-formed root object; otherwise the deserialiser reports the JSON error.
        // Only the deserialiser sets Path; the stage-1 scan's own reader error has none, so this
        // fails if the scan's error escapes instead (Gimli G-7).
        JsonException ex = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(json));
        Assert.IsNotType<SchemaVersionException>(ex);
        Assert.NotNull(ex.Path);
    }

    [Theory]
    [InlineData("[\"schemaVersion\",\"2.0\"]")]
    [InlineData("[{\"schemaVersion\":\"2.0\"}]")]
    [InlineData("\"schemaVersion\"")]
    public void A_root_that_is_not_an_object_is_not_inv_ver_1(string json)
    {
        JsonException ex = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(json));
        Assert.IsNotType<SchemaVersionException>(ex);
        Assert.NotNull(ex.Path);
    }

    [Fact]
    public void Invalid_utf8_in_the_version_is_a_plain_json_error()
    {
        byte[] json = [.. "{\"schemaVersion\":\"2."u8, 0xFF, .. "\"}"u8];

        JsonException ex = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(json));
        Assert.IsNotType<SchemaVersionException>(ex);
        Assert.NotNull(ex.Path);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void One_member_after_other_members_is_still_read(string file)
    {
        // The scan reads past nested values; a single unsupported version at the end is INV-VER-1.
        string json = Doc(file, "\"pad\":[{\"a\":[1,{\"b\":2}]}]", "\"schemaVersion\":\"2.0\"");

        Assert.Equal("INV-VER-1", Assert.Throws<SchemaVersionException>(() => Read(file, json)).Code);
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void One_supported_member_reads(string file)
    {
        string json = StrictReadingTests.Example(file).ToJsonString();

        Assert.NotNull(Read(file, json));
    }

    private static void AssertInvSchema(string file, string json)
    {
        JsonException ex = Assert.ThrowsAny<JsonException>(() => Read(file, json));

        Assert.IsNotType<SchemaVersionException>(ex);
        Assert.Contains("INV-SCHEMA", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("INV-VER-1", ex.Message, StringComparison.Ordinal);
    }

    private static object Read(string file, string json) =>
        file.StartsWith("prstory", StringComparison.Ordinal)
            ? PrToolJson.ReadPrStory(Encoding.UTF8.GetBytes(json))
            : PrToolJson.ReadReviewState(Encoding.UTF8.GetBytes(json));

    // The example without its schemaVersion, with raw members spliced in first and last (raw text,
    // because a JsonNode cannot hold a duplicate name).
    private static string Doc(string file, string first, string last)
    {
        JsonObject example = StrictReadingTests.Example(file).AsObject();
        Assert.True(example.Remove("schemaVersion"));
        string body = example.ToJsonString();
        return "{" + first + "," + body[1..^1] + "," + last + "}";
    }
}
