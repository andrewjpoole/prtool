using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// Test-only implementation of the content-blind HunkRef (<c>h1-</c>) and diff fingerprint
/// (<c>dfp1-</c>) from docs/schema/README.md §4, used to show that redaction and the §3.8
/// excluded-file replacement leave them unchanged. Checked against the schema's reference vectors.
/// The production implementation belongs to PrTooling.Core (WI-02), which Redaction must not reference.
/// </summary>
internal static partial class DiffShape
{
    public sealed record Shape(string Fingerprint, IReadOnlyList<string> HunkRefs, IReadOnlyList<string> FileRefs);

    [GeneratedRegex(@"^@@ -([0-9]+)(?:,([0-9]+))? \+([0-9]+)(?:,([0-9]+))? @@")]
    private static partial Regex HunkHeader();

    public static Shape Compute(string diff)
    {
        string[] lines = diff.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var fingerprint = new StringBuilder("prtool-diff-fingerprint-v1\n");
        var hunkRefs = new List<string>();
        var fileRefs = new List<string>();

        int i = 0;
        while (i < lines.Length)
        {
            if (!lines[i].StartsWith("diff --git ", StringComparison.Ordinal))
            {
                i++;
                continue;
            }

            string gitLine = lines[i++];
            string? oldPath = null, newPath = null, renameFrom = null, renameTo = null;
            bool binary = false, added = false, deleted = false, renamed = false, copied = false, modeChanged = false;
            var hunks = new List<(int OS, int OC, int NS, int NC, string Prefixes)>();

            while (i < lines.Length && !lines[i].StartsWith("diff --git ", StringComparison.Ordinal))
            {
                string line = lines[i];
                Match m = HunkHeader().Match(line);
                if (m.Success)
                {
                    int oS = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    int oC = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
                    int nS = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                    int nC = m.Groups[4].Success ? int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 1;
                    var prefixes = new StringBuilder();
                    int oldLeft = oC, newLeft = nC;
                    i++;
                    while (i < lines.Length && (oldLeft > 0 || newLeft > 0 || lines[i].StartsWith('\\')))
                    {
                        char c = lines[i].Length == 0 ? ' ' : lines[i][0];
                        prefixes.Append(c);
                        if (c is ' ' or '-')
                        {
                            oldLeft--;
                        }

                        if (c is ' ' or '+')
                        {
                            newLeft--;
                        }

                        i++;
                    }

                    hunks.Add((oS, oC, nS, nC, prefixes.ToString()));
                    continue;
                }

                if (line.StartsWith("--- ", StringComparison.Ordinal))
                {
                    oldPath = StripPrefix(line[4..]);
                }
                else if (line.StartsWith("+++ ", StringComparison.Ordinal))
                {
                    newPath = StripPrefix(line[4..]);
                }
                else if (line.StartsWith("rename from ", StringComparison.Ordinal))
                {
                    renameFrom = line[12..];
                    renamed = true;
                }
                else if (line.StartsWith("rename to ", StringComparison.Ordinal))
                {
                    renameTo = line[10..];
                }
                else if (line.StartsWith("copy from ", StringComparison.Ordinal))
                {
                    copied = true;
                }
                else if (line.StartsWith("new file mode", StringComparison.Ordinal))
                {
                    added = true;
                }
                else if (line.StartsWith("deleted file mode", StringComparison.Ordinal))
                {
                    deleted = true;
                }
                else if (line.StartsWith("old mode", StringComparison.Ordinal))
                {
                    modeChanged = true;
                }
                else if (line.StartsWith("Binary files ", StringComparison.Ordinal) || line.StartsWith("GIT binary patch", StringComparison.Ordinal))
                {
                    binary = true;
                }

                i++;
            }

            string[] gitPaths = gitLine["diff --git ".Length..].Split(" b/");
            oldPath ??= renameFrom ?? StripPrefix(gitPaths[0]);
            newPath ??= renameTo ?? gitPaths[1];
            string status = binary ? "binary" : added ? "added" : deleted ? "deleted" : renamed ? "renamed" : copied ? "copied" : modeChanged ? "modeChanged" : "modified";

            fileRefs.Add("f1-" + Sha256Hex($"prtool-fileref-v1\n{oldPath}\n{newPath}\n{status}\n")[..16]);
            fingerprint.Append(CultureInfo.InvariantCulture, $"F\t{oldPath}\t{newPath}\t{status}\n");
            foreach ((int oS, int oC, int nS, int nC, string prefixes) in hunks)
            {
                hunkRefs.Add("h1-" + Sha256Hex($"prtool-hunkref-v1\n{oldPath}\n{newPath}\n{oS},{oC},{nS},{nC}\n")[..16]);
                fingerprint.Append(CultureInfo.InvariantCulture, $"H\t{oS},{oC},{nS},{nC}\n{prefixes}\n");
            }
        }

        return new Shape("dfp1-" + Sha256Hex(fingerprint.ToString()), hunkRefs, fileRefs);
    }

    private static string StripPrefix(string path) =>
        path == "/dev/null" ? path : path.Length > 2 && path[1] == '/' && path[0] is 'a' or 'b' ? path[2..] : path;

    private static string Sha256Hex(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
