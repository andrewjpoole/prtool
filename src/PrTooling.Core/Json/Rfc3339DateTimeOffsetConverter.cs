using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PrTooling.Core.Json;

/// <summary>
/// Schema <c>format: date-time</c> (RFC 3339). Reading requires a full date, time and an explicit
/// offset (<c>Z</c> or <c>±hh:mm</c>), so a timestamp never depends on the machine's time zone.
/// Writing is canonical: the offset is kept, a zero offset is written as <c>Z</c>, and fractional
/// seconds appear only when non-zero, without trailing zeros.
/// </summary>
internal sealed partial class Rfc3339DateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && Parse(reader.GetString()) is { } value)
        {
            return value;
        }

        throw new JsonException("Expected an RFC 3339 date-time with an explicit offset, for example 2026-01-31T12:00:00Z.");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Format(value));

    internal static DateTimeOffset? Parse(string? text)
    {
        if (text is null)
        {
            return null;
        }

        Match m = Rfc3339().Match(text);
        if (!m.Success)
        {
            return null;
        }

        string normalised = text.ToUpperInvariant();
        return DateTimeOffset.TryParseExact(
            normalised,
            ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTimeOffset result)
            ? result
            : null;
    }

    internal static string Format(DateTimeOffset value)
    {
        string text = value.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture).TrimEnd('.');
        return value.Offset == TimeSpan.Zero
            ? text + "Z"
            : text + value.ToString("zzz", CultureInfo.InvariantCulture);
    }

    // Fractional seconds are limited to 7 digits, the precision of DateTimeOffset, so reading is lossless.
    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}[Tt][0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?([Zz]|[+-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex Rfc3339();
}
