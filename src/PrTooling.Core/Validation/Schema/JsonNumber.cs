using System.Numerics;
using System.Text.Json;

namespace PrTooling.Core.Validation.Schema;

/// <summary>
/// An exact JSON number (RFC 8259 grammar), so the schema keywords <c>type: integer</c>,
/// <c>minimum</c>, <c>enum</c>, <c>const</c> and <c>uniqueItems</c> compare mathematical values at
/// any size, never doubles. The value is <c>(-1)^negative × 0.Digits × 10^Exponent</c>, with no
/// leading or trailing zeros in <see cref="Digits"/>; zero has empty digits and is never negative.
/// </summary>
internal readonly record struct JsonNumber(bool Negative, string Digits, BigInteger Exponent) : IComparable<JsonNumber>
{
    public bool IsZero => Digits.Length == 0;

    /// <summary>True when the value has no fractional part (JSON Schema "integer": 1.0 and 1e2 are integers).</summary>
    public bool IsInteger => IsZero || Exponent >= Digits.Length;

    public static JsonNumber From(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Number)
        {
            throw new ArgumentException("Not a JSON number.", nameof(element));
        }

        return Parse(element.GetRawText());
    }

    /// <summary>Parses a token that already matches the RFC 8259 number grammar.</summary>
    public static JsonNumber Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        int i = 0;
        bool negative = false;
        if (text[i] == '-')
        {
            negative = true;
            i++;
        }

        int intStart = i;
        while (i < text.Length && char.IsAsciiDigit(text[i]))
        {
            i++;
        }

        string intPart = text[intStart..i];
        string fracPart = string.Empty;
        if (i < text.Length && text[i] == '.')
        {
            int fracStart = ++i;
            while (i < text.Length && char.IsAsciiDigit(text[i]))
            {
                i++;
            }

            fracPart = text[fracStart..i];
        }

        BigInteger exponent = BigInteger.Zero;
        if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
        {
            exponent = BigInteger.Parse(text.AsSpan(i + 1), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture);
        }

        // value = 0.(int frac) × 10^(len(int) + exponent); then strip leading and trailing zeros.
        string all = intPart + fracPart;
        BigInteger pointExponent = exponent + intPart.Length;
        int lead = 0;
        while (lead < all.Length && all[lead] == '0')
        {
            lead++;
        }

        string digits = all[lead..].TrimEnd('0');
        if (digits.Length == 0)
        {
            return new JsonNumber(false, string.Empty, BigInteger.Zero);
        }

        return new JsonNumber(negative, digits, pointExponent - lead);
    }

    public int CompareTo(JsonNumber other)
    {
        if (IsZero || other.IsZero)
        {
            return Sign().CompareTo(other.Sign());
        }

        if (Negative != other.Negative)
        {
            return Negative ? -1 : 1;
        }

        int magnitude = Exponent != other.Exponent
            ? Exponent.CompareTo(other.Exponent)
            : string.CompareOrdinal(Digits, other.Digits);
        return Negative ? -magnitude : magnitude;
    }

    private int Sign() => IsZero ? 0 : Negative ? -1 : 1;
}
