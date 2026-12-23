using System.Text;
using System.Text.Json;
using PrTooling.Core.Json;

namespace PrTooling.Core.Tests.Json;

/// <summary>
/// The WI-03 reader shares stage 1 with the validator (WI-04 acceptance (g)): it never reports INV-VER-1
/// for input that is not well formed (README §9.2), including invalid UTF-8 inside a string or member
/// name and nesting deeper than 64.
/// </summary>
public sealed class ReaderWellFormedTests
{
    public static TheoryData<string, byte[]> InvalidUtf8 => new()
    {
        { "FF in a value", [.. "{\"schemaVersion\":\"2.0\",\"x\":\""u8, 0xFF, .. "\"}"u8] },
        { "FF in a member name", [.. "{\"schemaVersion\":\"2.0\",\""u8, 0xFF, .. "\":1}"u8] },
        { "overlong C0 AF", [.. "{\"schemaVersion\":\"2.0\",\"x\":\""u8, 0xC0, 0xAF, .. "\"}"u8] },
        { "surrogate ED A0 80", [.. "{\"schemaVersion\":\"2.0\",\"x\":\""u8, 0xED, 0xA0, 0x80, .. "\"}"u8] },
    };

    [Theory]
    [MemberData(nameof(InvalidUtf8))]
    public void Invalid_utf8_with_version_2_0_is_not_inv_ver_1(string name, byte[] document)
    {
        _ = name;
        JsonException story = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(document));
        JsonException state = Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadReviewState(document));

        Assert.IsNotType<SchemaVersionException>(story);
        Assert.IsNotType<SchemaVersionException>(state);
    }

    [Fact]
    public void Nesting_65_deep_is_not_inv_ver_1_and_64_deep_is()
    {
        static byte[] Nested(int arrays) => Encoding.UTF8.GetBytes("{\"schemaVersion\":\"2.0\",\"x\":" + new string('[', arrays) + new string(']', arrays) + "}");

        Assert.IsNotType<SchemaVersionException>(Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(Nested(64))));
        Assert.IsType<SchemaVersionException>(Assert.ThrowsAny<JsonException>(() => PrToolJson.ReadPrStory(Nested(63))));
    }

    [Fact]
    public void Stage_1_scan_is_silent_for_invalid_utf8_and_reads_valid_input()
    {
        Assert.False(VersionStage.ScanRoot([.. "{\"schemaVersion\":\"2.0\",\"x\":\""u8, 0xFF, .. "\"}"u8]).WellFormed);
        RootVersion valid = VersionStage.ScanRoot("{\"schemaVersion\":\"2.0\",\"x\":\"\u00E9\"}"u8);
        Assert.True(valid.IsUnsupported);
    }
}
