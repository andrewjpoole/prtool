namespace PrTooling.Core.Model;

/// <summary>The schema's <c>$defs/id</c> pattern: <c>^[A-Za-z][A-Za-z0-9_-]{0,63}$</c>.</summary>
public static class DocumentId
{
    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64 || !char.IsAsciiLetter(id[0]))
        {
            return false;
        }

        foreach (char c in id)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
            {
                return false;
            }
        }

        return true;
    }
}
