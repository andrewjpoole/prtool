namespace PrTooling.Core.Model;

/// <summary>
/// The schema's <c>$defs/path</c> rule in code: repository-relative and '/'-separated, 1 to 4096
/// code points, no leading '/', no empty segments ("//" or a trailing '/'), no "." or ".." segments,
/// no backslash and no control characters (U+0000 to U+001F, U+007F). This is the one path check in
/// Core: the diff parser, pr:// links and the validator all call it.
/// <para>
/// The schema pattern is ECMA-262. This hand-coded rule matches it on every input, including U+2028,
/// U+2029 and a trailing LF, where a .NET or Python copy of the pattern ending in <c>$</c> would not
/// (README §2); the committed cross-engine vectors (tests, <c>Model/path-pattern-vectors.json</c>)
/// pin that.
/// </para>
/// </summary>
public static class RepoPath
{
    public const int MaxLength = 4096;

    public static bool IsValid(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] == '/' || path[^1] == '/' || path.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        int codePoints = 0;
        foreach (char c in path)
        {
            if (c <= '\u001f' || c == '\u007f' || c == '\\')
            {
                return false;
            }

            if (!char.IsLowSurrogate(c))
            {
                codePoints++;
            }
        }

        if (codePoints > MaxLength)
        {
            return false;
        }

        foreach (string segment in path.Split('/'))
        {
            if (segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }
}
