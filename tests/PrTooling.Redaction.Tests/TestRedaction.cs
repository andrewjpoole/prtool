using System.Text.RegularExpressions;

namespace PrTooling.Redaction.Tests;

/// <summary>Shared helpers: fixed test keys, a redactor, and placeholder assertions.</summary>
internal static partial class TestRedaction
{
    /// <summary>A fixed, obviously synthetic 32-byte key (bytes 1..32). Never a real installation key.</summary>
    public static RedactionKey KeyA() => RedactionKey.FromBytes(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());

    /// <summary>A second fixed key (bytes 101..132).</summary>
    public static RedactionKey KeyB() => RedactionKey.FromBytes(Enumerable.Range(101, 32).Select(i => (byte)i).ToArray());

    public static Redactor Redactor() => new(KeyA());

    public static RedactionContext File(string path = "src/App/Settings.cs") => new(RedactionInputKind.FileContent, path, DiffSide.Head);

    public static RedactionContext Diff { get; } = new(RedactionInputKind.DiffText);

    public static RedactedText RedactFile(string text, string path = "src/App/Settings.cs") => Redactor().Redact(text, File(path));

    public static string[] Lines(string text) => text.Split('\n');

    [GeneratedRegex(@"\[\[REDACTED:([A-Z0-9_]+):([0-9a-f]{8})\]\]")]
    public static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"^\[\[REDACTED:[A-Z0-9_]+:[0-9a-f]{8}\]\]$")]
    public static partial Regex ExactPlaceholder();

    /// <summary>Categories of the placeholders in <paramref name="text"/>, in order.</summary>
    public static string[] Categories(string text) =>
        PlaceholderPattern().Matches(text).Select(m => m.Groups[1].Value).ToArray();

    /// <summary>Builds a one-file added-file diff whose single hunk holds <paramref name="added"/>.</summary>
    public static string AddedFileDiff(string path, IReadOnlyList<string> added) =>
        string.Join('\n', new[]
        {
            $"diff --git a/{path} b/{path}",
            "new file mode 100644",
            "index 0000000..1111111",
            "--- /dev/null",
            $"+++ b/{path}",
            $"@@ -0,0 +1,{added.Count} @@",
        }.Concat(added.Select(l => "+" + l))) + "\n";
}
