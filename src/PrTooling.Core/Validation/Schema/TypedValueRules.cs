using System.Text.Json;
using PrTooling.Core.Json;

namespace PrTooling.Core.Validation.Schema;

/// <summary>
/// README §9.2 stage 2 "Typed values": the values the JSON Schema accepts but the C# types cannot hold
/// exactly. The validator reports them as INV-SCHEMA at the value's pointer; the WI-03 reader rejects
/// the same values, because both use these rules (the integer rule through System.Text.Json's strict
/// Int32 read, the date-time rule through <see cref="Rfc3339DateTimeOffsetConverter.Parse"/>).
/// </summary>
internal static class TypedValueRules
{
    public const string IntegerMessage =
        "must be an integer literal with no fraction or exponent, at most 2147483647 (README §9.2 typed values).";

    public const string DateTimeMessage =
        "must be a date-time of the form YYYY-MM-DDTHH:MM:SS[.1-7 digits](Z|+HH:MM|-HH:MM): upper-case T and Z, a real date in years 0001 to 9999, no leap second, offset at most 14:00 (README §9.2 typed values).";

    /// <summary>A JSON number written with no fraction or exponent that fits Int32 (the schema's minimums keep it non-negative).</summary>
    public static bool IsInt32Literal(JsonElement number)
    {
        string raw = number.GetRawText();
        return raw.AsSpan().IndexOfAny('.', 'e', 'E') < 0 && number.TryGetInt32(out _);
    }

    public static bool IsDateTime(string text) => Rfc3339DateTimeOffsetConverter.Parse(text) is not null;
}
