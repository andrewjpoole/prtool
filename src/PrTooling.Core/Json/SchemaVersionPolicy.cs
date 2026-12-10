using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace PrTooling.Core.Json;

/// <summary>
/// INV-VER-1 (README §1, §8): a document is rejected if its MAJOR is not 1, or if its MINOR is
/// greater than the highest MINOR this reader knows. The error tells the user to upgrade the tool.
/// </summary>
public static class SchemaVersionPolicy
{
    public const string Code = "INV-VER-1";

    public const int SupportedMajor = 1;

    public const int HighestKnownMinor = 0;

    /// <summary>The version this build writes and the highest it reads: <c>1.0</c>.</summary>
    public static string Current { get; } = $"{SupportedMajor}.{HighestKnownMinor}";

    /// <summary>
    /// Checks <paramref name="schemaVersion"/> against INV-VER-1. A value that is not
    /// <c>MAJOR.MINOR</c> (decimal, no leading zeros) is also rejected.
    /// </summary>
    public static bool IsSupported(string? schemaVersion, [NotNullWhen(false)] out string? error)
    {
        if (!TryParse(schemaVersion, out int major, out int? minor))
        {
            error = $"schemaVersion must be MAJOR.MINOR, for example \"{Current}\".";
            return false;
        }

        if (major != SupportedMajor || minor is null || minor > HighestKnownMinor)
        {
            error = $"schemaVersion {schemaVersion} is not supported: this tool reads {SupportedMajor}.0 to {Current}. " +
                "Upgrade prtool to read this document.";
            return false;
        }

        error = null;
        return true;
    }

    // minor is null when it is a valid number too large for int: certainly newer than anything known.
    private static bool TryParse(string? text, out int major, out int? minor)
    {
        major = 0;
        minor = null;
        if (text is null)
        {
            return false;
        }

        int dot = text.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0 || !IsDecimal(text.AsSpan(0, dot)) || !IsDecimal(text.AsSpan(dot + 1)))
        {
            return false;
        }

        if (!int.TryParse(text.AsSpan(0, dot), NumberStyles.None, CultureInfo.InvariantCulture, out major))
        {
            major = int.MaxValue;
        }

        if (int.TryParse(text.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int parsedMinor))
        {
            minor = parsedMinor;
        }

        return true;
    }

    private static bool IsDecimal(ReadOnlySpan<char> s) =>
        s.Length > 0 && (s.Length == 1 || s[0] != '0') && !s.ContainsAnyExceptInRange('0', '9');
}
