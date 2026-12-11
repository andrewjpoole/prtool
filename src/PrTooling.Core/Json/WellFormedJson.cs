using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace PrTooling.Core.Json;

/// <summary>
/// The validator's own JSON load (README §9.2 "Well-formed input" and stage 2). It accepts a document
/// only when all of these hold, after one leading byte order mark is removed with
/// <see cref="PrToolJson.StripBom"/>:
/// <list type="bullet">
/// <item>every byte is valid UTF-8 (<see cref="Utf8.IsValid(ReadOnlySpan{byte})"/> on the whole span,
/// because the JSON reader does not check the bytes inside strings and member names);</item>
/// <item>it is exactly one JSON value, with JSON whitespace around it and no comments or trailing commas;</item>
/// <item>objects and arrays nest at most 64 deep, counting the root as level 1;</item>
/// <item>no object has two members with the same name, compared after unescaping (README §1, §9.2:
/// "malformed JSON for this contract");</item>
/// <item>every string and member name decodes (an escaped unpaired surrogate such as <c>"\ud800"</c>
/// cannot be read, and the JSON reader throws <see cref="InvalidOperationException"/> for it).</item>
/// </list>
/// A failure is described by position only: the message never quotes the input.
/// </summary>
internal static class WellFormedJson
{
    /// <summary>The nesting limit, equal to the default of <see cref="Utf8JsonReader"/> and <see cref="JsonDocument"/>.</summary>
    public const int MaxDepth = 64;

    private static readonly JsonReaderOptions ReaderOptions = new()
    {
        CommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        MaxDepth = MaxDepth,
    };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Disallow,
        AllowTrailingCommas = false,
        MaxDepth = MaxDepth,
    };

    /// <summary>
    /// Loads <paramref name="input"/>. On success <paramref name="document"/> holds the parsed value
    /// (the caller disposes it) and <paramref name="error"/> is null. On failure the document is null
    /// and <paramref name="error"/> says what is wrong and where. Never throws for any input.
    /// </summary>
    public static bool TryLoad(ReadOnlyMemory<byte> input, out JsonDocument? document, out string? error)
    {
        document = null;
        int bom = input.Length - PrToolJson.StripBom(input.Span).Length;
        ReadOnlyMemory<byte> json = input[bom..];

        error = Check(json.Span, bom);
        if (error is not null)
        {
            return false;
        }

        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            // Not expected after Check passed; fail closed all the same.
            error = "The document is not well-formed JSON.";
            return false;
        }
    }

    private static string? Check(ReadOnlySpan<byte> json, int bom)
    {
        if (!Utf8.IsValid(json))
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"The document is not valid UTF-8 (first invalid sequence at byte {bom + FirstInvalidUtf8(json)}).");
        }

        if (json.Trim(" \t\r\n"u8).IsEmpty)
        {
            return "The document is empty: it holds no JSON value.";
        }

        var reader = new Utf8JsonReader(json, isFinalBlock: true, new JsonReaderState(ReaderOptions));
        var names = new Stack<HashSet<string>?>();
        try
        {
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        names.Push(new HashSet<string>(StringComparer.Ordinal));
                        break;
                    case JsonTokenType.StartArray:
                        names.Push(null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        names.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        if (!names.Peek()!.Add(reader.GetString()!))
                        {
                            return string.Create(
                                CultureInfo.InvariantCulture,
                                $"An object has two members with the same name (the second ends at byte {bom + reader.BytesConsumed}); a member name may appear only once.");
                        }

                        break;
                    case JsonTokenType.String:
                        _ = reader.GetString();
                        break;
                    default:
                        break;
                }
            }
        }
        catch (JsonException ex)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"The document is not one well-formed JSON value (line {ex.LineNumber + 1}, byte {ex.BytePositionInLine + 1} of that line).");
        }
        catch (InvalidOperationException)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"A string or member name cannot be decoded (an escaped unpaired surrogate) near byte {bom + reader.BytesConsumed}.");
        }

        return null;
    }

    // Utf8.IsValid has no position: decode rune by rune to the first invalid sequence.
    private static int FirstInvalidUtf8(ReadOnlySpan<byte> json)
    {
        int offset = 0;
        while (offset < json.Length && Rune.DecodeFromUtf8(json[offset..], out _, out int consumed) == OperationStatus.Done)
        {
            offset += consumed;
        }

        return offset;
    }
}
