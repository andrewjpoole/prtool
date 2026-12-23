using System.Text.RegularExpressions;

namespace PrTooling.Store.Partition;

/// <summary>What <see cref="BugbotBlock.Strip"/> found.</summary>
public enum BugbotStripOutcome
{
    /// <summary>No marker and no marker name: the body is unchanged.</summary>
    NoBlock,

    /// <summary>Every block had a start and an end marker, in order, and was removed.</summary>
    Stripped,

    /// <summary>
    /// The blocks before the last start marker were well formed, and the last start marker had no
    /// end marker: that block was removed to the end of the body.
    /// </summary>
    Unterminated,

    /// <summary>
    /// The shape is not understood: an end marker that does not close an open block (before any
    /// start, or after a block has closed), a start marker inside an open block, or the marker name
    /// left in the kept text. The body is dropped entirely (null).
    /// </summary>
    Unrecognised,
}

/// <summary>
/// Removes the Bugbot summary block from the author-visible PR body (M0-plan WI-06 "Also"; threat
/// model T-EV-2: the summary is written after review and describes it).
/// <para>
/// The markers are read as a sequence and checked against the only shape that is understood:
/// <c>text (START text END text)* [START text]</c>, with no nesting. Fail closed (RA-3):
/// </para>
/// <list type="bullet">
/// <item>Every block that is opened and closed in order is removed (Stripped).</item>
/// <item>A start marker after the last block, with no end, removes everything from it to the end of
/// the body (Unterminated). The text before it is kept.</item>
/// <item>Any other shape returns a null body (Unrecognised): an end marker with no open block (an
/// orphan before the first start, or a second end after a block closed), or a start marker inside an
/// open block (nesting). Nothing from such a body reaches author-visible data.</item>
/// <item>After stripping, the kept text must not contain the marker name in any form (case
/// insensitive). If it does (a malformed marker, or two fragments that join into a marker once a
/// block between them is removed), the body is null (Unrecognised).</item>
/// </list>
/// Markers are matched as HTML comments, case-insensitive, with any whitespace inside the comment.
/// The marker names are provisional until WI-07 confirms them against real bodies; the fail-closed
/// shape rules do not depend on the names.
/// </summary>
public static partial class BugbotBlock
{
    /// <summary>The marker name; the kept text must never contain it.</summary>
    public const string MarkerName = "CURSOR_SUMMARY";

    public static (string? Body, BugbotStripOutcome Outcome) Strip(string body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var kept = new System.Text.StringBuilder(body.Length);
        int position = 0;
        bool open = false;
        bool anyMarker = false;
        foreach (Match marker in Marker().Matches(body))
        {
            anyMarker = true;
            bool isEnd = marker.Groups["end"].Success;
            if (isEnd != open)
            {
                // An end with no open block, or a start inside an open block.
                return (null, BugbotStripOutcome.Unrecognised);
            }

            if (!open)
            {
                kept.Append(body, position, marker.Index - position);
            }

            open = !open;
            position = marker.Index + marker.Length;
        }

        if (!anyMarker)
        {
            return body.Contains(MarkerName, StringComparison.OrdinalIgnoreCase)
                ? (null, BugbotStripOutcome.Unrecognised)
                : (body, BugbotStripOutcome.NoBlock);
        }

        if (!open)
        {
            kept.Append(body, position, body.Length - position);
        }

        string result = kept.ToString().TrimEnd();
        if (result.Contains(MarkerName, StringComparison.OrdinalIgnoreCase))
        {
            return (null, BugbotStripOutcome.Unrecognised);
        }

        return (result, open ? BugbotStripOutcome.Unterminated : BugbotStripOutcome.Stripped);
    }

    [GeneratedRegex(@"<!--\s*(?:(?<end>/)\s*)?CURSOR_SUMMARY\s*-->", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Marker();
}
