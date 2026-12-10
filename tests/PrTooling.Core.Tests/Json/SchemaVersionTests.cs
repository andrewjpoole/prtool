using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.Core.Json;

namespace PrTooling.Core.Tests.Json;

/// <summary>WI-03 acceptance (b): INV-VER-1 (README §1, §8) for PrStory and ReviewState.</summary>
public sealed class SchemaVersionTests
{
    [Theory]
    [InlineData("1.0", true)]
    [InlineData("1.1", false)]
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

    [Fact]
    public void Current_version_is_1_0()
    {
        Assert.Equal("1.0", SchemaVersionPolicy.Current);
        Assert.Equal("INV-VER-1", SchemaVersionPolicy.Code);
    }

    [Theory]
    [InlineData("1.1")]
    [InlineData("2.0")]
    public void Newer_version_error_tells_the_user_to_upgrade(string version)
    {
        Assert.False(SchemaVersionPolicy.IsSupported(version, out string? error));
        Assert.Contains("Upgrade prtool", error, StringComparison.Ordinal);
        Assert.Contains(version, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.1")]
    [InlineData("2.0")]
    [InlineData("0.0")]
    [InlineData("one")]
    public void PrStory_reader_rejects_unsupported_versions_with_the_inv_ver_1_code(string version)
    {
        JsonNode doc = StrictReadingTests.Example("prstory.example.json");
        doc["schemaVersion"] = version;

        SchemaVersionException ex = Assert.Throws<SchemaVersionException>(() => PrToolJson.ReadPrStory(doc.ToJsonString()));
        Assert.Equal("INV-VER-1", ex.Code);
    }

    [Theory]
    [InlineData("1.1")]
    [InlineData("2.0")]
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
        // A future 1.1 document may carry a property this reader does not know.
        JsonNode doc = StrictReadingTests.Example("prstory.example.json");
        doc["fieldAddedIn11"] = true;
        doc["schemaVersion"] = "1.1";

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
