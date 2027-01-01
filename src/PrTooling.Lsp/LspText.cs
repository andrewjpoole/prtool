namespace PrTooling.Lsp;

/// <summary>
/// Position rules (docs/design/lsp.md, "Positions"): LSP lines are 0-based and columns are UTF-16 code unit indexes (the default position encoding, never
/// negotiated away). The viewer sends 1-based lines and a 0-based UTF-16 index into the line text it shows; the column is never trusted.
/// </summary>
public static class LspText
{
    /// <summary>
    /// Converts a viewer position to an LSP position using the file's own text. Null when the line does not exist, the column is outside the line
    /// (it may equal the line length), or it points between the two halves of a surrogate pair.
    /// </summary>
    public static (int Line, int Character)? ToLspPosition(string fileText, int line1, int utf16Column)
    {
        ArgumentNullException.ThrowIfNull(fileText);
        if (line1 < 1 || utf16Column < 0)
        {
            return null;
        }

        string? line = LineAt(fileText, line1 - 1);
        return line is not null && IsValidColumn(line, utf16Column) ? (line1 - 1, utf16Column) : null;
    }

    /// <summary>True when the index is within the line (or at its end) and not inside a surrogate pair.</summary>
    public static bool IsValidColumn(string line, int utf16Column)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (utf16Column < 0 || utf16Column > line.Length)
        {
            return false;
        }

        return !(utf16Column > 0 && utf16Column < line.Length && char.IsHighSurrogate(line[utf16Column - 1]) && char.IsLowSurrogate(line[utf16Column]));
    }

    /// <summary>The text of a 0-based line without its line ending; null past the end of the file. Lines end at \n, \r\n or \r.</summary>
    public static string? LineAt(string text, int line0)
    {
        ArgumentNullException.ThrowIfNull(text);
        int start = 0;
        for (int current = 0; ; current++)
        {
            int end = start;
            while (end < text.Length && text[end] is not ('\n' or '\r'))
            {
                end++;
            }

            if (current == line0)
            {
                return text[start..end];
            }

            if (end >= text.Length)
            {
                return null;
            }

            start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
            if (start > text.Length)
            {
                return null;
            }
        }
    }
}
