namespace PrTooling.Core.Validation;

/// <summary>The line-counting rule of README section 2, shared so every reader numbers lines the way anchors are checked.</summary>
public static class TextLines
{
    /// <summary>The number of LF bytes, plus 1 if the content is non-empty and does not end with LF.</summary>
    public static long Count(ReadOnlySpan<byte> content)
    {
        long count = content.Count((byte)'\n');
        return content.Length > 0 && content[^1] != (byte)'\n' ? count + 1 : count;
    }
}
