using System.Text.RegularExpressions;

namespace PrTooling.Redaction;

/// <summary>The placeholder format <c>[[REDACTED:&lt;CATEGORY&gt;:&lt;id&gt;]]</c> (redaction-spec §2).</summary>
public static class Placeholder
{
    public const string Prefix = "[[REDACTED:";

    /// <summary>
    /// A placeholder whose category is one of <see cref="RedactionCategories.All"/> (B3a: an open
    /// <c>[A-Z0-9_]+</c> category would let placeholder-shaped text hide a value such as an access key id).
    /// </summary>
    internal static readonly string Pattern = @"\[\[REDACTED:(" + string.Join('|', RedactionCategories.All) + @"):[0-9a-f]{8}\]\]";

    private static readonly Regex Exact = new("^" + Pattern + "$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static readonly Regex Anywhere = new(Pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>True if <paramref name="text"/> is exactly one placeholder.</summary>
    public static bool IsPlaceholder(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Exact.IsMatch(text);
    }

    internal static string Format(string category, string id) => Prefix + category + ":" + id + "]]";
}
