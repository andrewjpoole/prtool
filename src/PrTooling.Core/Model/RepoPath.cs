namespace PrTooling.Core.Model;

/// <summary>
/// The schema's <c>$defs/path</c> rule in code: repository-relative and '/'-separated, 1 to 4096
/// code points, no leading '/', no empty ("//"), "." or ".." segments, no backslash and no control
/// characters (U+0000 to U+001F, U+007F).
/// </summary>
public static class RepoPath
{
    public const int MaxLength = 4096;

    public static bool IsValid(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] == '/' || path.Contains("//", StringComparison.Ordinal))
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
