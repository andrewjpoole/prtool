using System.Buffers;

namespace PrTooling.Redaction;

/// <summary>
/// The <c>CUSTOM_TERM</c> matcher (redaction-spec §3.6): case-insensitive literal matching of the user's
/// denylist. A single NonBacktracking alternation exceeds the engine's automaton limit at roughly 800
/// terms, so this uses <see cref="SearchValues{T}"/> of strings (OrdinalIgnoreCase) to find the leftmost
/// position where any term starts, then takes the longest term at that position. The result is the same as
/// an alternation ordered longest first. Capacity: at least 10,000 terms of up to 100 characters.
/// </summary>
internal sealed class CustomTermMatcher
{
    private readonly SearchValues<string> _starts;
    private readonly HashSet<string> _terms;
    private readonly int[] _lengthsDescending;

    private CustomTermMatcher(SearchValues<string> starts, HashSet<string> terms, int[] lengthsDescending)
    {
        _starts = starts;
        _terms = terms;
        _lengthsDescending = lengthsDescending;
    }

    /// <summary>
    /// Builds the matcher. Any construction failure becomes a <see cref="RedactionException"/> that quotes no
    /// term and carries no inner exception (whose message could quote one). Callers must not fall back to a
    /// redactor without the terms.
    /// </summary>
    public static CustomTermMatcher Create(IReadOnlyList<string> terms) => Create(terms, static t => SearchValues.Create(t, StringComparison.OrdinalIgnoreCase));

    /// <summary>Test seam: supplies the multi-string search construction so a failure can be exercised.</summary>
    internal static CustomTermMatcher Create(IReadOnlyList<string> terms, Func<string[], SearchValues<string>> createSearch)
    {
        ArgumentNullException.ThrowIfNull(terms);
        ArgumentNullException.ThrowIfNull(createSearch);
        try
        {
            string[] array = [.. terms];
            var set = new HashSet<string>(array, StringComparer.OrdinalIgnoreCase);
            int[] lengths = [.. set.Select(static t => t.Length).Distinct().OrderDescending()];
            return new CustomTermMatcher(createSearch(array), set, lengths);
        }
#pragma warning disable CA1031 // Fail closed (§1.1): any construction fault becomes a RedactionException that quotes no term.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            throw new RedactionException($"The CUSTOM_TERM list could not be compiled ({ex.GetType().Name}); no redactor was created.");
        }
    }

    /// <summary>Non-overlapping matches, leftmost first, longest term at each position.</summary>
    public List<(int Start, int Length)> Matches(string text)
    {
        var found = new List<(int Start, int Length)>();
        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = _terms.GetAlternateLookup<ReadOnlySpan<char>>();
        int position = 0;
        while (position < text.Length)
        {
            int at = text.AsSpan(position).IndexOfAny(_starts);
            if (at < 0)
            {
                break;
            }

            at += position;
            int length = 0;
            foreach (int candidate in _lengthsDescending)
            {
                if (candidate <= text.Length - at && lookup.Contains(text.AsSpan(at, candidate)))
                {
                    length = candidate;
                    break;
                }
            }

            // The search and the set use the same comparer, so a start always has a term. If they ever
            // disagree, fail closed (the engine turns this into a RedactionException) rather than skip.
            if (length == 0)
            {
                throw new InvalidOperationException("The CUSTOM_TERM search and term set disagree.");
            }

            found.Add((at, length));
            position = at + length;
        }

        return found;
    }
}
