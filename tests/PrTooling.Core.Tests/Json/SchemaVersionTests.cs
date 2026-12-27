using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Core.Json;

namespace PrTooling.Core.Tests.Json;

/// <summary>WI-03 acceptance (b): INV-VER-1 (README §1, §8) for PrStory and ReviewState.</summary>
public sealed class SchemaVersionTests
{
    [Theory]
    [InlineData("1.0", true)]
    [InlineData("1.1", true)]
    [InlineData("1.2", true)]
    [InlineData("1.3", false)]
    [InlineData("1.10", false)]
    [InlineData("1.99999999999999999999", false)]
    [InlineData("2.0", false)]
    [InlineData("0.9", false)]
    [InlineData("99999999999.0", false)]
    [InlineData("1", false)]
    [InlineData("1.", false)]
    [InlineData(".0", false)]
    [InlineData("01.0", false)]
    [InlineData("1.00", false)]
    [InlineData("1.0.0", false)]
    [InlineData(" 1.0", false)]
    [InlineData("1.0 ", false)]
    [InlineData("v1.0", false)]
    [InlineData("1.-1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Policy_accepts_only_major_1_up_to_the_highest_known_minor(string? version, bool supported)
    {
        Assert.Equal(supported, SchemaVersionPolicy.IsSupported(version, out string? error));
        Assert.Equal(supported, error is null);
    }

    // README §9.2 stage 1 (ef6e299): stage 1 applies only to ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$, and
    // MAJOR and MINOR compare as integers of any size. Any part with a leading zero is left to INV-SCHEMA.
    [Theory]
    [InlineData("1.0", SchemaVersionStatus.Supported)]
    [InlineData("1.1", SchemaVersionStatus.Supported)]
    [InlineData("1.2", SchemaVersionStatus.Supported)]
    [InlineData("1.3", SchemaVersionStatus.Unsupported)]
    [InlineData("1.10", SchemaVersionStatus.Unsupported)]
    [InlineData("1.99999999999999999999", SchemaVersionStatus.Unsupported)]
    [InlineData("2.0", SchemaVersionStatus.Unsupported)]
    [InlineData("0.0", SchemaVersionStatus.Unsupported)]
    [InlineData("0.9", SchemaVersionStatus.Unsupported)]
    [InlineData("10.0", SchemaVersionStatus.Unsupported)]
    [InlineData("99999999999.0", SchemaVersionStatus.Unsupported)]
    [InlineData("99999999999999999999.0", SchemaVersionStatus.Unsupported)]
    [InlineData("02.0", SchemaVersionStatus.Invalid)]
    [InlineData("1.01", SchemaVersionStatus.Invalid)]
    [InlineData("00.0", SchemaVersionStatus.Invalid)]
    [InlineData("01.0", SchemaVersionStatus.Invalid)]
    [InlineData("1.00", SchemaVersionStatus.Invalid)]
    [InlineData("001.000", SchemaVersionStatus.Invalid)]
    [InlineData("1", SchemaVersionStatus.Invalid)]
    [InlineData("", SchemaVersionStatus.Invalid)]
    [InlineData("v1.0", SchemaVersionStatus.Invalid)]
    [InlineData("1.", SchemaVersionStatus.Invalid)]
    [InlineData(".0", SchemaVersionStatus.Invalid)]
    [InlineData("1.0.0", SchemaVersionStatus.Invalid)]
    [InlineData("2.0.0", SchemaVersionStatus.Invalid)]
    [InlineData(" 1.0", SchemaVersionStatus.Invalid)]
    [InlineData("2.0 ", SchemaVersionStatus.Invalid)]
    [InlineData("1.-1", SchemaVersionStatus.Invalid)]
    [InlineData("+2.0", SchemaVersionStatus.Invalid)]
    [InlineData("\uFF12.0", SchemaVersionStatus.Invalid)]
    [InlineData(null, SchemaVersionStatus.Invalid)]
    public void Classify_follows_the_stage_1_gate(string? version, SchemaVersionStatus expected)
    {
        Assert.Equal(expected, SchemaVersionPolicy.Classify(version));
        Assert.Equal(expected == SchemaVersionStatus.Supported, SchemaVersionPolicy.IsSupported(version, out _));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("")]
    [InlineData("v1.0")]
    [InlineData("01.0")]
    [InlineData("1.00")]
    [InlineData("02.0")]
    [InlineData("1.01")]
    [InlineData("00.0")]
    [InlineData("2.0.0")]
    public void Reader_reports_a_non_major_minor_version_as_a_schema_error_not_inv_ver_1(string version)
    {
        JsonNode story = StrictReadingTests.Example("prstory.example.json");
        story["schemaVersion"] = version;
        JsonNode state = StrictReadingTests.Example("reviewstate.example.json");
        state["schemaVersion"] = version;

        JsonException storyError = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(story.ToJsonString()));
        JsonException stateError = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadReviewState(state.ToJsonString()));

        Assert.IsNotType<SchemaVersionException>(storyError);
        Assert.IsNotType<SchemaVersionException>(stateError);
        Assert.Contains("INV-SCHEMA", storyError.Message, StringComparison.Ordinal);
        Assert.Contains("INV-SCHEMA", stateError.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_non_major_minor_version_does_not_preempt_an_unknown_property_error()
    {
        // Stage 1 is silent, so strict deserialisation reports the unknown property first.
        JsonNode doc = StrictReadingTests.Example("prstory.example.json");
        doc["unexpectedField"] = true;
        doc["schemaVersion"] = "2";

        JsonException ex = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
        Assert.IsNotType<SchemaVersionException>(ex);
        Assert.Contains("unexpectedField", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1.0")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[\"2.0\"]")]
    public void Reader_reports_a_non_string_version_as_a_plain_json_error(string versionJson)
    {
        JsonNode story = StrictReadingTests.Example("prstory.example.json");
        story["schemaVersion"] = JsonNode.Parse(versionJson);
        JsonNode state = StrictReadingTests.Example("reviewstate.example.json");
        state["schemaVersion"] = JsonNode.Parse(versionJson);

        Assert.IsNotType<SchemaVersionException>(Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(story.ToJsonString())));
        Assert.IsNotType<SchemaVersionException>(Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadReviewState(state.ToJsonString())));
    }

    [Fact]
    public void Current_version_is_1_2()
    {
        Assert.Equal("1.2", SchemaVersionPolicy.Current);
        Assert.Equal("INV-VER-1", SchemaVersionPolicy.Code);
    }

    [Theory]
    [InlineData("1.3")]
    [InlineData("2.0")]
    public void Newer_version_error_tells_the_user_to_upgrade(string version)
    {
        Assert.False(SchemaVersionPolicy.IsSupported(version, out string? error));
        Assert.Contains("Upgrade prtool", error, StringComparison.Ordinal);
        Assert.Contains(version, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.3")]
    [InlineData("2.0")]
    [InlineData("0.0")]
    [InlineData("99999999999999999999.0")]
    public void PrStory_reader_rejects_unsupported_versions_with_the_inv_ver_1_code(string version)
    {
        JsonNode doc = StrictReadingTests.Example("prstory.example.json");
        doc["schemaVersion"] = version;

        SchemaVersionException ex = Assert.Throws<SchemaVersionException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
        Assert.Equal("INV-VER-1", ex.Code);
    }

    [Theory]
    [InlineData("1.3")]
    [InlineData("2.0")]
    [InlineData("99999999999999999999.0")]
    public void ReviewState_reader_rejects_unsupported_versions_with_the_inv_ver_1_code(string version)
    {
        JsonNode doc = StrictReadingTests.Example("reviewstate.example.json");
        doc["schemaVersion"] = version;

        SchemaVersionException ex = Assert.Throws<SchemaVersionException>(() => PrToolJson.ReadReviewState(doc.ToJsonString()));
        Assert.Equal("INV-VER-1", ex.Code);
    }

    [Fact]
    public void Version_is_checked_before_unknown_properties_so_a_newer_document_asks_for_an_upgrade()
    {
        // A future 1.3 document may carry a property this reader does not know.
        JsonNode doc = StrictReadingTests.Example("prstory.example.json");
        doc["fieldAddedIn13"] = true;
        doc["schemaVersion"] = "1.3";

        SchemaVersionException ex = Assert.Throws<SchemaVersionException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
        Assert.Contains("Upgrade prtool", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Version_check_finds_schemaVersion_after_nested_values()
    {
        JsonObject doc = StrictReadingTests.Example("prstory.example.json").AsObject();
        doc.Remove("schemaVersion");
        doc["schemaVersion"] = "2.0";

        Assert.EndsWith("\"schemaVersion\":\"2.0\"}", doc.ToJsonString(), StringComparison.Ordinal);
        Assert.Throws<SchemaVersionException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
    }

    [Fact]
    public void Non_string_or_missing_version_is_a_plain_json_error()
    {
        JsonNode doc = StrictReadingTests.Example("prstory.example.json");
        doc["schemaVersion"] = 1.0;
        JsonException wrongType = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
        Assert.IsNotType<SchemaVersionException>(wrongType);

        doc.AsObject().Remove("schemaVersion");
        JsonException missing = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
        Assert.IsNotType<SchemaVersionException>(missing);
    }

    [Fact]
    public void Malformed_json_is_a_plain_json_error()
    {
        JsonException ex = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory("{\"schemaVersion\": \"1.0\", "));
        Assert.IsNotType<SchemaVersionException>(ex);
    }
}
