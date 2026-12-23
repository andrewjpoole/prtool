using System.Text;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// Vectors for the test-side README §9.2 "Well-formed input" check, so the corpus flag test cannot pass vacuously.
/// Each row names the §9.2 clause it exercises.
/// </summary>
public sealed class WellFormednessTests
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    public static TheoryData<string, byte[]> Malformed => new()
    {
        { "empty input", [] },
        { "whitespace only", Utf8(" \n\t ") },
        { "truncated", Utf8("""{"schemaVersion":"2.0",""") },
        { "trailing text after the value", Utf8("""{"a":1}x""") },
        { "two root values", Utf8("""{"a":1} {}""") },
        { "comment", Utf8("""{"a":1 /* c */}""") },
        { "trailing comma", Utf8("""{"a":1,}""") },
        { "single-quoted string", Utf8("{'a':1}") },
        { "NaN", Utf8("""{"a":NaN}""") },
        { "second leading BOM", [.. Bom, .. Bom, .. Utf8("{}")] },
        { "byte FF in a string value", [.. Utf8("""{"schemaVersion":"2.0","x":" """.TrimEnd()), 0xFF, .. Utf8("\"}")] },
        { "byte FF in a member name", [.. Utf8("{\""), 0xFF, .. Utf8("\":1}")] },
        { "overlong C0 AF", [.. Utf8("{\"x\":\""), 0xC0, 0xAF, .. Utf8("\"}")] },
        { "encoded surrogate ED A0 80", [.. Utf8("{\"x\":\""), 0xED, 0xA0, 0x80, .. Utf8("\"}")] },
        { "code point above U+10FFFF", [.. Utf8("{\"x\":\""), 0xF4, 0x90, 0x80, 0x80, .. Utf8("\"}")] },
        { "truncated multi-byte sequence", [.. Utf8("{\"x\":\""), 0xE2, 0x82, .. Utf8("\"}")] },
        { "invalid UTF-8 after the value", [.. Utf8("{} "), 0xFF] },
        { "65 levels (root plus 64 nested arrays)", Nested(64) },
    };

    public static TheoryData<string, byte[]> WellFormed => new()
    {
        { "object", Utf8("""{"schemaVersion":"1.0"}""") },
        { "one leading BOM", [.. Bom, .. Utf8("{}")] },
        { "surrounding whitespace", Utf8(" \r\n{}\n ") },
        { "non-object root (a stage-2 shape failure, not malformed)", Utf8("[]") },
        { "duplicate member (stage 2, not malformed)", Utf8("""{"a":1,"a":2}""") },
        { "lone surrogate escape (stage 2, not malformed)", Utf8("""{"a":"\ud800"}""") },
        { "valid 4-byte UTF-8", Utf8("{\"a\":\"\U0001F600\"}") },
        { "64 levels (root plus 63 nested arrays)", Nested(63) },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Malformed_input_is_detected(string clause, byte[] input) =>
        Assert.True(WellFormedness.Fault(input) is not null, $"{clause}: expected malformed.");

    [Theory]
    [MemberData(nameof(WellFormed))]
    public void Well_formed_input_passes(string clause, byte[] input)
    {
        string? fault = WellFormedness.Fault(input);
        Assert.True(fault is null, $"{clause}: {fault}");
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    // {"schemaVersion":"2.0","x":[[...]]} with n nested arrays under x, so the document is n + 1 levels deep.
    private static byte[] Nested(int n) =>
        Utf8("{\"schemaVersion\":\"2.0\",\"x\":" + new string('[', n) + new string(']', n) + "}");
}
