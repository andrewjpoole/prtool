using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PrTooling.Core.Json;

/// <summary>
/// Schema <c>format: date-time</c> (RFC 3339) with the README §9.2 stage 2 restrictions (see
/// <see cref="Parse"/>). Reading requires a full date, time and an explicit offset (<c>Z</c> or
/// <c>±HH:MM</c>), so a timestamp never depends on the machine's time zone.
/// Writing is canonical: the offset is kept, a zero offset is written as <c>Z</c>, and fractional
/// seconds appear only when non-zero, without trailing zeros.
/// </summary>
internal sealed class Rfc3339DateTimeOffsetConverter : JsonConverter<DateTimeOffset>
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

    /// <summary>
    /// README §9.2 stage 2 "Typed values": <c>YYYY-MM-DDTHH:MM:SS</c>, then optionally <c>.</c> and 1 to 7
    /// digits, then <c>Z</c>, <c>+HH:MM</c> or <c>-HH:MM</c>. Upper-case <c>T</c> and <c>Z</c>; a real date
    /// with year 0001 to 9999; hour 00 to 23, minute and second 00 to 59 (no leap second); offset at most
    /// 14:00 either way; the UTC instant within DateTimeOffset's range. Returns null for anything else.
    /// </summary>
    internal static DateTimeOffset? Parse(string? text)
    {
        // Fixed positions: 0123456789012345678
        //                  YYYY-MM-DDTHH:MM:SS
        if (text is null || text.Length < 20
            || text[4] != '-' || text[7] != '-' || text[10] != 'T' || text[13] != ':' || text[16] != ':'
            || !TryDigits(text, 0, 4, out int year) || !TryDigits(text, 5, 2, out int month) || !TryDigits(text, 8, 2, out int day)
            || !TryDigits(text, 11, 2, out int hour) || !TryDigits(text, 14, 2, out int minute) || !TryDigits(text, 17, 2, out int second))
        {
            return null;
        }

        int i = 19;
        long fractionTicks = 0;
        if (text[i] == '.')
        {
            int digits = 0;
            i++;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                if (++digits > 7)
                {
                    return null;
                }

                fractionTicks = (fractionTicks * 10) + (text[i] - '0');
                i++;
            }

            if (digits == 0)
            {
                return null;
            }

            for (int pad = digits; pad < 7; pad++)
            {
                fractionTicks *= 10;
            }
        }

        int offsetMinutes;
        if (i == text.Length - 1 && text[i] == 'Z')
        {
            offsetMinutes = 0;
        }
        else if (i == text.Length - 6 && (text[i] == '+' || text[i] == '-') && text[i + 3] == ':'
            && TryDigits(text, i + 1, 2, out int offsetHour) && TryDigits(text, i + 4, 2, out int offsetMinute)
            && offsetMinute <= 59 && (offsetHour * 60) + offsetMinute <= 14 * 60)
        {
            offsetMinutes = ((offsetHour * 60) + offsetMinute) * (text[i] == '-' ? -1 : 1);
        }
        else
        {
            return null;
        }

        if (year < 1 || month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)
            || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        long localTicks = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified).Ticks + fractionTicks;
        long utcTicks = localTicks - (offsetMinutes * TimeSpan.TicksPerMinute);
        if (utcTicks < DateTime.MinValue.Ticks || utcTicks > DateTime.MaxValue.Ticks)
        {
            return null;
        }

        return new DateTimeOffset(localTicks, TimeSpan.FromMinutes(offsetMinutes));
    }

    // ASCII digits only (char.IsAsciiDigit), so no culture or Unicode digit ever parses.
    private static bool TryDigits(string text, int start, int count, out int value)
    {
        value = 0;
        if (start + count > text.Length)
        {
            return false;
        }

        for (int k = start; k < start + count; k++)
        {
            if (!char.IsAsciiDigit(text[k]))
            {
                return false;
            }

            value = (value * 10) + (text[k] - '0');
        }

        return true;
    }

    internal static string Format(DateTimeOffset value)
    {
        string text = value.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture).TrimEnd('.');
        return value.Offset == TimeSpan.Zero
            ? text + "Z"
            : text + value.ToString("zzz", CultureInfo.InvariantCulture);
    }
}
