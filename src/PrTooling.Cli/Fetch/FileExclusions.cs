using System.Collections.Frozen;
using System.Globalization;
using PrTooling.Core.Diff;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Fetch;

/// <summary>
/// Files whose content is not stored: key-material extensions, <c>.pem</c>/<c>.crt</c> and binary
/// files. Their diff keeps its shape (every line and every hunk header count) but the content of
/// each line becomes <c>[[EXCLUDED_FILE:&lt;n&gt;]]</c>, where n is the 1-based index of the file in
/// the returned list (the head-side entry when the file has one, else the base-side entry).
/// </summary>
internal static class FileExclusions
{
    public const string KeyMaterialExtension = "key-material-extension";
    public const string PemFile = "private-key-pem";
    public const string Binary = "binary";

    private static readonly FrozenSet<string> KeyMaterialExtensions = new[]
    {
        ".pfx", ".p12", ".snk", ".jks", ".keystore", ".key", ".der", ".kdbx", ".ppk",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> PemExtensions = new[] { ".pem", ".crt" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static string Placeholder(int index) => $"[[EXCLUDED_FILE:{index.ToString(CultureInfo.InvariantCulture)}]]";

    /// <summary>The exclusion reason for a file, or null. A <c>.pem</c>/<c>.crt</c> is always excluded: a hunk may show only part of the file.</summary>
    public static string? Reason(string path, bool isBinary)
    {
        string extension = Path.GetExtension(path);
        if (KeyMaterialExtensions.Contains(extension))
        {
            return KeyMaterialExtension;
        }

        if (isBinary)
        {
            return Binary;
        }

        return PemExtensions.Contains(extension) ? PemFile : null;
    }

    /// <summary>
    /// Replace the content of excluded files in <paramref name="diff"/>. <paramref name="parsed"/> is the
    /// parse of the same text; its file entries match the <c>diff --git</c> sections in order.
    /// </summary>
    public static ExcludedDiff Apply(string diff, ParsedDiff parsed)
    {
        string[] lines = diff.Split('\n');
        var starts = new List<int>();
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("diff --git ", StringComparison.Ordinal))
            {
                starts.Add(i);
            }
        }

        if (starts.Count != parsed.Files.Count)
        {
            throw FetchFailure.Incomplete("the diff's file sections do not match its parse; nothing was written.");
        }

        var excluded = new List<ExcludedFile>();
        for (int f = 0; f < starts.Count; f++)
        {
            DiffFileEntry entry = parsed.Files[f];
            string? reason = Reason(entry.OldPath, entry.Status == DiffFileStatus.Binary) ?? Reason(entry.NewPath, entry.Status == DiffFileStatus.Binary);
            if (reason is null)
            {
                continue;
            }

            if (entry.OldPath != DiffRefs.DevNull)
            {
                excluded.Add(new ExcludedFile(entry.OldPath, Side.Base, reason));
            }

            if (entry.NewPath != DiffRefs.DevNull)
            {
                excluded.Add(new ExcludedFile(entry.NewPath, Side.Head, reason));
            }

            string placeholder = Placeholder(excluded.Count);
            int end = f + 1 < starts.Count ? starts[f + 1] : lines.Length;
            ReplaceContent(lines, starts[f] + 1, end, placeholder);
        }

        return new ExcludedDiff(string.Join('\n', lines), excluded);
    }

    private static void ReplaceContent(string[] lines, int from, int to, string placeholder)
    {
        bool inHunks = false;
        bool inBinaryPatch = false;
        for (int i = from; i < to; i++)
        {
            string line = lines[i];
            string cr = line.EndsWith('\r') ? "\r" : string.Empty;
            string text = cr.Length > 0 ? line[..^1] : line;

            if (text.StartsWith("@@", StringComparison.Ordinal))
            {
                inHunks = true;
                int close = text.IndexOf("@@", 2, StringComparison.Ordinal);
                lines[i] = close < 0 ? text + cr : text[..(close + 2)] + " " + placeholder + cr;
            }
            else if (inHunks && text.Length > 0 && text[0] is ' ' or '+' or '-')
            {
                lines[i] = text[0] + placeholder + cr;
            }
            else if (inHunks && text.Length == 0 && i < to - 1)
            {
                // An empty line inside a hunk is a context line whose space was stripped.
                lines[i] = placeholder + cr;
            }
            else if (!inHunks && text.StartsWith("GIT binary patch", StringComparison.Ordinal))
            {
                inBinaryPatch = true;
            }
            else if (inBinaryPatch && text.Length > 0 && !text.StartsWith("literal ", StringComparison.Ordinal) && !text.StartsWith("delta ", StringComparison.Ordinal))
            {
                lines[i] = placeholder + cr;
            }
        }
    }
}
