using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PrTooling.Core.Json;

/// <summary>What stage 1 (INV-VER-1) and the schema pattern make of a <c>schemaVersion</c> value.</summary>
public enum SchemaVersionStatus
{
    /// <summary>Readable: MAJOR 1, MINOR no newer than this reader knows, spelled as the schema requires.</summary>
    Supported,

    /// <summary>INV-VER-1: MAJOR.MINOR shape, but MAJOR is not 1 or MINOR is newer than this reader knows.</summary>
    Unsupported,

    /// <summary>
    /// Not INV-VER-1: stage 1 is silent and the schema pattern rejects it (INV-SCHEMA). Covers anything
    /// that is not <c>[0-9]+.[0-9]+</c> ("1", "", "v1.0") and supported values spelled with leading
    /// zeros ("01.0", "1.00").
    /// </summary>
    Invalid,
}

/// <summary>
/// INV-VER-1 (README §1, §9.2 stage 1). Stage 1 applies only to a string matching
/// <c>^[0-9]+\.[0-9]+$</c>. MAJOR and MINOR then compare as integers of any size, so
/// "99999999999999999999.0" is INV-VER-1 and "01.0" compares equal to 1.0. The document is rejected
/// if MAJOR is not 1 or MINOR is greater than the highest MINOR this reader knows; the error tells
/// the user to upgrade the tool. Every other value, including a supported version with leading
/// zeros, is left to the schema check (INV-SCHEMA).
/// </summary>
public static class SchemaVersionPolicy
{
    public const string Code = "INV-VER-1";

    public const int SupportedMajor = 1;

    public const int HighestKnownMinor = 0;

    /// <summary>The version this build writes and the highest it reads: <c>1.0</c>.</summary>
    public static string Current { get; } = $"{SupportedMajor}.{HighestKnownMinor}";

    public static SchemaVersionStatus Classify(string? schemaVersion)
    {
        if (schemaVersion is null)
        {
            return SchemaVersionStatus.Invalid;
        }

        int dot = schemaVersion.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0)
        {
            return SchemaVersionStatus.Invalid;
        }

        ReadOnlySpan<char> major = schemaVersion.AsSpan(0, dot);
        ReadOnlySpan<char> minor = schemaVersion.AsSpan(dot + 1);
        if (!IsAsciiDigits(major) || !IsAsciiDigits(minor))
        {
            return SchemaVersionStatus.Invalid;
        }

        if (CompareInteger(major, SupportedMajor) != 0 || CompareInteger(minor, HighestKnownMinor) > 0)
        {
            return SchemaVersionStatus.Unsupported;
        }

        return HasLeadingZero(major) || HasLeadingZero(minor) ? SchemaVersionStatus.Invalid : SchemaVersionStatus.Supported;
    }

    /// <summary>
    /// True only for <see cref="SchemaVersionStatus.Supported"/>. On false, <paramref name="error"/>
    /// explains why; use <see cref="Classify"/> to tell INV-VER-1 from a schema failure.
    /// </summary>
    public static bool IsSupported(string? schemaVersion, [NotNullWhen(false)] out string? error)
    {
        error = Classify(schemaVersion) switch
        {
            SchemaVersionStatus.Supported => null,
            SchemaVersionStatus.Unsupported => UnsupportedMessage(schemaVersion!),
            _ => InvalidMessage,
        };
        return error is null;
    }

    internal static string InvalidMessage { get; } =
        $"schemaVersion must be MAJOR.MINOR with no leading zeros, for example \"{Current}\" (INV-SCHEMA).";

    internal static string UnsupportedMessage(string schemaVersion) =>
        $"schemaVersion {schemaVersion} is not supported: this tool reads {SupportedMajor}.0 to {Current}. " +
        "Upgrade prtool to read this document.";

    private static bool IsAsciiDigits(ReadOnlySpan<char> s) => !s.IsEmpty && !s.ContainsAnyExceptInRange('0', '9');

    private static bool HasLeadingZero(ReadOnlySpan<char> digits) => digits.Length > 1 && digits[0] == '0';

    // Compares a non-empty ASCII digit string with a non-negative int, at any length, without overflow.
    private static int CompareInteger(ReadOnlySpan<char> digits, int value)
    {
        ReadOnlySpan<char> trimmed = digits.TrimStart('0');
        string target = value.ToString(CultureInfo.InvariantCulture);
        if (target == "0")
        {
            return trimmed.IsEmpty ? 0 : 1;
        }

        int byLength = trimmed.Length.CompareTo(target.Length);
        return byLength != 0 ? byLength : trimmed.SequenceCompareTo(target.AsSpan());
    }
}
