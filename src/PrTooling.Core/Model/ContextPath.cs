using System.Text;

namespace PrTooling.Core.Model;

/// <summary>
/// The path rule for a context file (a file fetched from GitHub on demand, outside the diff). It is
/// stricter than <see cref="RepoPath"/> because the path becomes a <c>gh</c> argument and a cache
/// location: 1 to 400 characters, no leading or trailing '/', no empty, "." or ".." segment, no
/// backslash, no '?' or '#', no control character (C0, DEL, C1), no bidirectional control, no line
/// or paragraph separator, no lone surrogate, and no segment longer than 255 UTF-8 bytes. The caller
/// never normalises a path: a path that fails the rule is refused as written.
/// </summary>
public static class ContextPath
{
    public const int MaxLength = 400;
    public const int MaxSegmentBytes = 255;

    /// <summary>Null when the path is allowed, otherwise a short reason that never echoes the path.</summary>
    public static string? Check(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "the path is empty";
        }

        if (path.Length > MaxLength)
        {
            return $"the path is longer than {MaxLength} characters";
        }

        if (path[0] == '/')
        {
            return "the path starts with '/'";
        }

        if (path[^1] == '/')
        {
            return "the path ends with '/'";
        }

        for (int i = 0; i < path.Length; i++)
        {
            char c = path[i];
            if (char.IsHighSurrogate(c) && i + 1 < path.Length && char.IsLowSurrogate(path[i + 1]))
            {
                i++;
                continue;
            }

            if (char.IsSurrogate(c))
            {
                return "the path contains an unpaired surrogate";
            }

            if (char.IsControl(c) || IsBidiOrSeparator(c))
            {
                return "the path contains a control or bidirectional character";
            }

            if (c is '\\' or '?' or '#')
            {
                return "the path contains a backslash, '?' or '#'";
            }
        }

        foreach (string segment in path.Split('/'))
        {
            if (segment.Length == 0)
            {
                return "the path has an empty segment";
            }

            if (segment is "." or "..")
            {
                return "the path has a '.' or '..' segment";
            }

            if (Encoding.UTF8.GetByteCount(segment) > MaxSegmentBytes)
            {
                return $"a path segment is longer than {MaxSegmentBytes} bytes";
            }
        }

        return null;
    }

    public static bool IsValid(string? path) => Check(path) is null;

    private static bool IsBidiOrSeparator(char c) =>
        c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069')
            or '\u200E' or '\u200F' or '\u061C' or '\u2028' or '\u2029';
}
