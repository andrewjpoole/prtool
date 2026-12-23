using System.Buffers;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrTooling.Store.Json;

/// <summary>
/// JSON conventions for snapshot files: strict reading (no duplicate members, no comments, no
/// trailing commas) and canonical writing (2-space indent, LF, final LF, UTF-8 without BOM, relaxed
/// escaping, the same settings as Core's PrToolJson). RFC 3339 timestamps with an explicit offset.
/// </summary>
internal static partial class StoreJson
{
    public static readonly JsonDocumentOptions StrictRead = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 64,
    };

    private static readonly JsonWriterOptions CanonicalWriterOptions = new()
    {
        Indented = true,
        IndentSize = 2,
        IndentCharacter = ' ',
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Parses strictly; any JSON error, including a duplicate member, is a <see cref="SnapshotException"/>.</summary>
    public static JsonDocument Parse(ReadOnlyMemory<byte> utf8, string what)
    {
        try
        {
            return JsonDocument.Parse(utf8, StrictRead);
        }
        catch (JsonException ex)
        {
            throw new SnapshotException($"{what} is not valid JSON (duplicate members are refused).", ex);
        }
    }

    /// <summary>Writes one document canonically and returns its bytes, ending with a single LF.</summary>
    public static byte[] Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, CanonicalWriterOptions))
        {
            write(writer);
        }

        byte[] bytes = new byte[buffer.WrittenCount + 1];
        buffer.WrittenSpan.CopyTo(bytes);
        bytes[^1] = (byte)'\n';
        return bytes;
    }

    /// <summary>RFC 3339 with an explicit offset; null when the text is anything else (fail closed at the caller).</summary>
    public static DateTimeOffset? ParseTimestamp(string? text)
    {
        if (text is null || !Rfc3339().IsMatch(text))
        {
            return null;
        }

        return DateTimeOffset.TryParseExact(
            text.ToUpperInvariant(),
            ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTimeOffset value)
            ? value
            : null;
    }

    /// <summary>Canonical UTC form: <c>yyyy-MM-ddTHH:mm:ss[.fffffff]Z</c>, fraction only when non-zero.</summary>
    public static string FormatTimestamp(DateTimeOffset value)
    {
        string text = value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture).TrimEnd('.') + "Z";

        // Never false for a DateTimeOffset (four-digit year, at most seven fraction digits); kept so
        // the written value is checked against the schema port like every other value.
        ValueRules.Require(ValueRules.Timestamp().IsMatch(text), "a timestamp");
        return text;
    }

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}[Tt][0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?([Zz]|[+-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Rfc3339();
}
