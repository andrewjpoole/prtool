using System.Text.RegularExpressions;

namespace PrTooling.Store.Partition;

/// <summary>What <see cref="BugbotBlock.Strip"/> found.</summary>
public enum BugbotStripOutcome
{
    /// <summary>No marker: the body is unchanged.</summary>
    NoBlock,

    /// <summary>Every block had a start and an end marker and was removed.</summary>
    Stripped,

    /// <summary>A start marker had no end marker: everything from it to the end of the body was removed.</summary>
    Unterminated,

    /// <summary>
    /// An end marker had no start marker (the shape is not understood): everything up to and
    /// including the last such end marker was removed.
    /// </summary>
    Unrecognised,
}

/// <summary>
/// Removes the Bugbot summary block from the author-visible PR body (M0-plan WI-06 "Also"; threat
/// model T-EV-2: the summary is written after review and describes it). Fails closed: an
/// unterminated block is removed to the end of the body, and an end marker without a start removes
/// everything before it. Markers are matched as HTML comments, case-insensitive, with any
/// whitespace inside the comment.
/// The marker names are provisional until WI-07 confirms them against real bodies; the fail-closed
/// shape rules do not depend on the names.
/// </summary>
public static partial class BugbotBlock
{
    public static (string Body, BugbotStripOutcome Outcome) Strip(string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var kept = new System.Text.StringBuilder(body.Length);
        BugbotStripOutcome outcome = BugbotStripOutcome.NoBlock;

        // An end marker before any start: drop everything up to the last such end marker.
        int position = 0;
        Match firstStart = StartMarker().Match(body);
        int searchLimit = firstStart.Success ? firstStart.Index : body.Length;
        Match orphan = Match.Empty;
        for (Match end = EndMarker().Match(body); end.Success && end.Index < searchLimit; end = end.NextMatch())
        {
            orphan = end;
        }

        if (orphan.Success)
        {
            position = orphan.Index + orphan.Length;
            outcome = BugbotStripOutcome.Unrecognised;
        }

        while (position < body.Length)
        {
            Match start = StartMarker().Match(body, position);
            if (!start.Success)
            {
                kept.Append(body, position, body.Length - position);
                break;
            }

            kept.Append(body, position, start.Index - position);
            Match end = EndMarker().Match(body, start.Index + start.Length);
            if (!end.Success)
            {
                return (kept.ToString().TrimEnd(), BugbotStripOutcome.Unterminated);
            }

            position = end.Index + end.Length;
            if (outcome == BugbotStripOutcome.NoBlock)
            {
                outcome = BugbotStripOutcome.Stripped;
            }
        }

        return outcome == BugbotStripOutcome.NoBlock ? (body, outcome) : (kept.ToString().TrimEnd(), outcome);
    }

    [GeneratedRegex(@"<!--\s*CURSOR_SUMMARY\s*-->", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex StartMarker();

    [GeneratedRegex(@"<!--\s*/\s*CURSOR_SUMMARY\s*-->", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex EndMarker();
}
