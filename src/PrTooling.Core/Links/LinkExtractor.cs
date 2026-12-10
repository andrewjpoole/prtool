using System.Text.RegularExpressions;

namespace PrTooling.Core.Links;

/// <summary>
/// Link extraction from a comment's raw <c>bodyMarkdown</c> (README §7.3). It does not parse
/// markdown, so links in code spans and fenced blocks are extracted too. Trailing punctuation is
/// NOT stripped: a bare <c>comment://cm1.</c> is extracted as written and then fails INV-LNK-1.
/// </summary>
public static partial class LinkExtractor
{
    /// <summary>The normative pattern from README §7.3.</summary>
    public const string Pattern = """(?:pr|comment|group)://[^\s<>()\[\]"'`]+""";

    /// <summary>Every match, in order of appearance, including repeats. Callers compare as exact strings (INV-LNK-2).</summary>
    public static IReadOnlyList<string> Extract(string bodyMarkdown)
    {
        ArgumentNullException.ThrowIfNull(bodyMarkdown);
        MatchCollection matches = LinkRegex().Matches(bodyMarkdown);
        var links = new string[matches.Count];
        for (int i = 0; i < matches.Count; i++)
        {
            links[i] = matches[i].Value;
        }

        return links;
    }

    // The pattern has no nested quantifiers or alternation under repetition, so matching is linear;
    // bodyMarkdown is also capped at 20,000 characters by the schema.
    [GeneratedRegex(Pattern, RegexOptions.CultureInvariant)]
    private static partial Regex LinkRegex();
}
