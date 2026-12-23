using System.Text.Json;
using System.Text.Unicode;

namespace PrTooling.Core.Tests.Validator;

/// <summary>
/// Test-side reading of the README §9.2 "Well-formed input" definition, applied to raw corpus bytes (§9.5):
/// remove one leading UTF-8 BOM, then the rest must be valid UTF-8 throughout, exactly one JSON value with optional
/// surrounding whitespace, and nested at most 64 deep (root = level 1). Duplicate member names and unpaired surrogate
/// escapes are stage-2 faults, not well-formedness faults, so they pass here.
/// </summary>
internal static class WellFormedness
{
    public const int MaxDepth = 64;

    private static ReadOnlySpan<byte> Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>Returns null when the input is well formed, otherwise a short reason.</summary>
    public static string? Fault(ReadOnlySpan<byte> input)
    {
        if (input.StartsWith(Bom))
        {
            input = input[Bom.Length..];
        }

        if (!Utf8.IsValid(input))
        {
            return "not valid UTF-8";
        }

        var reader = new Utf8JsonReader(input, new JsonReaderOptions
        {
            MaxDepth = MaxDepth,
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            AllowMultipleValues = false,
        });

        try
        {
            int tokens = 0;
            while (reader.Read())
            {
                tokens++;
            }

            return tokens == 0 ? "no JSON value" : null;
        }
        catch (JsonException e)
        {
            return e.Message;
        }
    }
}
