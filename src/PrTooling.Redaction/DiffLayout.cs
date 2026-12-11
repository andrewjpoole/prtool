using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Redaction;

internal enum LineRole
{
    /// <summary>Scanned from <see cref="LineInfo.ScanStart"/> (0): non-diff text, or diff text the parser did not recognise.</summary>
    Plain,

    /// <summary>A diff file header (<c>diff --git</c>, <c>index</c>, <c>---</c>, <c>+++</c>, mode, rename, binary). Not scanned.</summary>
    Header,

    /// <summary>An <c>@@</c> line: only the function context from <see cref="LineInfo.ScanStart"/> is scanned.</summary>
    HunkHeader,

    /// <summary>A hunk body line: scanned after its prefix character.</summary>
    Body,

    /// <summary>A <c>\ No newline at end of file</c> marker. Never changed.</summary>
    Marker,

    /// <summary>Content of an excluded file (§3.8): replaced by the EXCLUDED_FILE placeholder.</summary>
    ExcludedBody,

    /// <summary>Hunk header of an excluded file: its function context is replaced.</summary>
    ExcludedHunkHeader,
}

internal struct LineInfo
{
    public LineRole Role;
    public int ScanStart;
    public int Entry;
    public int Hunk;
    public DiffSide? Side;
    public DiffChange? Change;
    public int? FileLine;
    public string? Path;
}

internal sealed class FileEntry
{
    public const string DevNull = "/dev/null";

    public string? OldPath { get; set; }

    public string? NewPath { get; set; }

    public string? GitOldPath { get; set; }

    public string? GitNewPath { get; set; }

    public bool Binary { get; set; }

    public bool Added { get; set; }

    public bool Deleted { get; set; }

    public string? ExcludedReason { get; set; }

    /// <summary>The path the EXCLUDED_FILE id is computed over: the new path unless the file was deleted.</summary>
    public string IdPath => NewPath is not null and not DevNull ? NewPath : OldPath ?? string.Empty;

    public string? PathFor(DiffSide side) => side == DiffSide.Base ? OldPath : NewPath;
}

/// <summary>
/// Classifies the lines of a unified diff (redaction-spec §2 "Diff handling", docs/schema/README.md §3)
/// and applies the §3.8 file exclusions. Unrecognised lines become <see cref="LineRole.Plain"/> and are
/// scanned in full (fail closed).
/// </summary>
internal static class DiffLayout
{
    /// <summary>Reason for a path the caller excluded that is not a <c>.pem</c>/<c>.crt</c> file.</summary>
    public const string CallerExcludedReason = "caller-excluded";

    private static readonly Regex HunkHeader = new(
        @"^@@ -([0-9]+)(,([0-9]+))? \+([0-9]+)(,([0-9]+))? @@",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        RedactionPolicy.RegexTimeout);

    /// <summary>The only <c>\</c> line left untouched (redaction-spec §2). Any other <c>\</c> line is scanned (B4).</summary>
    public const string NoNewlineMarker = "\\ No newline at end of file";

    private const string GitBinaryPatch = "GIT binary patch";

    /// <summary>
    /// Path-bearing header lines, recognised by prefix and not scanned (spec §2; Faramir A2). Their
    /// text is a path, which the diff, the manifest and the story carry anyway.
    /// </summary>
    private static readonly string[] PathHeaderPrefixes =
    [
        "--- ", "+++ ", "rename from ", "rename to ", "copy from ", "copy to ", "Binary files ",
    ];

    /// <summary>
    /// Header lines that carry no path: recognised only in their exact structural shape (B4). Any other
    /// text after <c>index</c>, a mode keyword or <c>similarity index</c> makes the line Plain, so it is scanned.
    /// </summary>
    private static readonly Regex StructuralHeader = new(
        @"^(index [0-9a-f]+\.\.[0-9a-f]+( [0-7]{6})?|(new file|deleted file|old|new) mode [0-7]{6}|(dis)?similarity index [0-9]{1,3}%)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        RedactionPolicy.RegexTimeout);

    private static readonly Regex BinaryDataHeader = new(
        "^(literal|delta) [0-9]+$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        RedactionPolicy.RegexTimeout);

    private enum State
    {
        Outside,
        FileHeader,
        InHunk,
        AfterHunk,
        BinaryPatch,
    }

    public static LineInfo[] Plain(int count, RedactionContext context)
    {
        var infos = new LineInfo[count];
        for (int i = 0; i < count; i++)
        {
            infos[i] = new LineInfo
            {
                Role = LineRole.Plain,
                Entry = -1,
                Hunk = -1,
                Path = context.Path,
                Side = context.Side,
                FileLine = i + 1,
            };
        }

        return infos;
    }

    public static (LineInfo[] Lines, List<FileEntry> Entries) Analyze(string[] lines, IReadOnlySet<string>? excludedPaths, IReadOnlySet<string>? clearedPaths)
    {
        var infos = new LineInfo[lines.Length];
        var entries = new List<FileEntry>();
        FileEntry? entry = null;
        State state = State.Outside;
        int oldRemaining = 0, newRemaining = 0, oldLine = 0, newLine = 0, hunk = -1;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            ref LineInfo info = ref infos[i];
            info.Entry = entries.Count - 1;
            info.Hunk = -1;

            if (state == State.InHunk)
            {
                if (oldRemaining > 0 || newRemaining > 0)
                {
                    if (TryBodyLine(line, ref info, ref oldRemaining, ref newRemaining, ref oldLine, ref newLine))
                    {
                        info.Hunk = hunk;
                        continue;
                    }

                    // Malformed hunk: the counts do not match. Fall through and classify the line afresh.
                }

                state = State.AfterHunk;
            }

            if (state == State.AfterHunk && line == NoNewlineMarker)
            {
                info.Role = LineRole.Marker;
                continue;
            }

            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                entry = new FileEntry();
                ParseGitHeader(line, entry);
                entries.Add(entry);
                info.Entry = entries.Count - 1;
                info.Role = LineRole.Header;
                state = State.FileHeader;
                continue;
            }

            // A unified diff without a "diff --git" line: a "---" line followed by "+++" starts a file entry.
            if (state is State.Outside or State.AfterHunk && line.StartsWith("--- ", StringComparison.Ordinal)
                && i + 1 < lines.Length && lines[i + 1].StartsWith("+++ ", StringComparison.Ordinal))
            {
                entry = new FileEntry();
                entries.Add(entry);
                info.Entry = entries.Count - 1;
                info.Role = LineRole.Header;
                state = State.FileHeader;
                ApplyHeader(line, entry, ref state);
                continue;
            }

            if (entry is not null && (state is State.FileHeader or State.AfterHunk) && TryHunkHeader(line, out int oS, out int oC, out int nS, out int nC, out int contextStart))
            {
                hunk++;
                info.Role = LineRole.HunkHeader;
                info.ScanStart = contextStart;
                info.Hunk = hunk;
                info.Side = DiffSide.Head;
                info.Change = DiffChange.Context;
                (oldLine, newLine, oldRemaining, newRemaining) = (oS, nS, oC, nC);
                state = State.InHunk;
                continue;
            }

            if (entry is not null && state == State.FileHeader && IsHeaderLine(line))
            {
                info.Role = LineRole.Header;
                ApplyHeader(line, entry, ref state);
                continue;
            }

            if (entry is not null && state == State.BinaryPatch)
            {
                // Base85 patch data is file content: excluded below. Its literal/delta headers are not.
                bool dataHeader = line.Length == 0 || BinaryDataHeader.IsMatch(line);
                info.Role = dataHeader ? LineRole.Header : LineRole.Plain;
                continue;
            }

            info.Role = LineRole.Plain;
        }

        foreach (FileEntry e in entries)
        {
            // Without "---"/"+++" lines (binary, mode-only, pure rename), an added file has no old
            // path and a deleted file no new path (docs/schema/README.md §3).
            e.OldPath ??= e.Added ? FileEntry.DevNull : e.GitOldPath;
            e.NewPath ??= e.Deleted ? FileEntry.DevNull : e.GitNewPath;
        }

        for (int i = 0; i < infos.Length; i++)
        {
            ref LineInfo info = ref infos[i];
            if (info.Entry >= 0 && info.Side is DiffSide side)
            {
                info.Path = entries[info.Entry].PathFor(side);
            }
        }

        ApplyExclusions(lines, infos, entries, excludedPaths, clearedPaths);
        return (infos, entries);
    }

    public static IReadOnlyList<ExcludedFile> ExcludedFiles(List<FileEntry> entries)
    {
        var files = new List<ExcludedFile>();
        foreach (FileEntry e in entries)
        {
            if (e.ExcludedReason is null)
            {
                continue;
            }

            if (e.OldPath is not null and not FileEntry.DevNull)
            {
                files.Add(new ExcludedFile(e.OldPath, DiffSide.Base, e.ExcludedReason));
            }

            if (e.NewPath is not null and not FileEntry.DevNull)
            {
                files.Add(new ExcludedFile(e.NewPath, DiffSide.Head, e.ExcludedReason));
            }
        }

        return files.AsReadOnly();
    }

    private static bool TryBodyLine(string line, ref LineInfo info, ref int oldRemaining, ref int newRemaining, ref int oldLine, ref int newLine)
    {
        // Some tools strip the space of an empty context line; treat an empty line as context.
        char prefix = line.Length == 0 ? ' ' : line[0];
        info.ScanStart = line.Length == 0 ? 0 : 1;
        switch (prefix)
        {
            case ' ' when oldRemaining > 0 && newRemaining > 0:
                info.Change = DiffChange.Context;
                info.Side = DiffSide.Head;
                info.FileLine = newLine;
                oldLine++;
                newLine++;
                oldRemaining--;
                newRemaining--;
                break;
            case '-' when oldRemaining > 0:
                info.Change = DiffChange.Removed;
                info.Side = DiffSide.Base;
                info.FileLine = oldLine++;
                oldRemaining--;
                break;
            case '+' when newRemaining > 0:
                info.Change = DiffChange.Added;
                info.Side = DiffSide.Head;
                info.FileLine = newLine++;
                newRemaining--;
                break;
            case '\\' when line == NoNewlineMarker:
                info.Role = LineRole.Marker;
                info.ScanStart = 0;
                return true;
            default:
                info.ScanStart = 0;
                return false;
        }

        info.Role = LineRole.Body;
        return true;
    }

    private static bool TryHunkHeader(string line, out int oS, out int oC, out int nS, out int nC, out int contextStart)
    {
        oS = oC = nS = nC = contextStart = 0;
        if (!line.StartsWith("@@ -", StringComparison.Ordinal))
        {
            return false;
        }

        Match m = HunkHeader.Match(line);
        if (!m.Success
            || !TryInt(m.Groups[1], 0, out oS) || !TryInt(m.Groups[3], 1, out oC)
            || !TryInt(m.Groups[4], 0, out nS) || !TryInt(m.Groups[6], 1, out nC))
        {
            return false;
        }

        contextStart = m.Index + m.Length;
        return true;
    }

    private static bool TryInt(Group group, int whenAbsent, out int value)
    {
        if (!group.Success)
        {
            value = whenAbsent;
            return true;
        }

        return int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsHeaderLine(string line)
    {
        if (line == GitBinaryPatch)
        {
            return true;
        }

        foreach (string prefix in PathHeaderPrefixes)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return StructuralHeader.IsMatch(line);
    }

    private static void ApplyHeader(string line, FileEntry entry, ref State state)
    {
        if (line.StartsWith("--- ", StringComparison.Ordinal))
        {
            entry.OldPath = ParsePath(line[4..], 'a');
        }
        else if (line.StartsWith("+++ ", StringComparison.Ordinal))
        {
            entry.NewPath = ParsePath(line[4..], 'b');
        }
        else if (line.StartsWith("rename from ", StringComparison.Ordinal) || line.StartsWith("copy from ", StringComparison.Ordinal))
        {
            entry.GitOldPath = Unquote(line[(line.IndexOf(" from ", StringComparison.Ordinal) + 6)..]);
        }
        else if (line.StartsWith("rename to ", StringComparison.Ordinal) || line.StartsWith("copy to ", StringComparison.Ordinal))
        {
            entry.GitNewPath = Unquote(line[(line.IndexOf(" to ", StringComparison.Ordinal) + 4)..]);
        }
        else if (line.StartsWith("new file mode ", StringComparison.Ordinal))
        {
            entry.Added = true;
        }
        else if (line.StartsWith("deleted file mode ", StringComparison.Ordinal))
        {
            entry.Deleted = true;
        }
        else if (line.StartsWith("Binary files ", StringComparison.Ordinal))
        {
            entry.Binary = true;
        }
        else if (line == GitBinaryPatch)
        {
            entry.Binary = true;
            state = State.BinaryPatch;
        }
    }

    private static void ParseGitHeader(string line, FileEntry entry)
    {
        string rest = line["diff --git ".Length..];
        if (rest.StartsWith('"'))
        {
            // Quoted paths: take the two quoted tokens.
            int close = ClosingQuote(rest, 0);
            if (close > 0 && close + 2 < rest.Length)
            {
                entry.GitOldPath = ParsePath(rest[..(close + 1)], 'a');
                entry.GitNewPath = ParsePath(rest[(close + 2)..], 'b');
            }

            return;
        }

        int split = rest.LastIndexOf(" b/", StringComparison.Ordinal);
        if (split > 0)
        {
            entry.GitOldPath = ParsePath(rest[..split], 'a');
            entry.GitNewPath = ParsePath(rest[(split + 1)..], 'b');
        }
    }

    private static int ClosingQuote(string text, int open)
    {
        for (int i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
            }
            else if (text[i] == '"')
            {
                return i;
            }
        }

        return -1;
    }

    private static string ParsePath(string raw, char prefix)
    {
        int tab = raw.IndexOf('\t', StringComparison.Ordinal);
        string path = Unquote(tab >= 0 ? raw[..tab] : raw);
        if (path == FileEntry.DevNull)
        {
            return path;
        }

        return path.Length > 2 && path[0] == prefix && path[1] == '/' ? path[2..] : path;
    }

    /// <summary>Git C-style unquoting (docs/schema/README.md §2): <c>\"</c>, <c>\\</c>, <c>\t</c>, <c>\n</c> and octal bytes.</summary>
    private static string Unquote(string raw)
    {
        if (raw.Length < 2 || raw[0] != '"' || raw[^1] != '"')
        {
            return raw;
        }

        var bytes = new List<byte>(raw.Length);
        for (int i = 1; i < raw.Length - 1; i++)
        {
            char c = raw[i];
            if (c != '\\' || i + 1 >= raw.Length - 1)
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
                continue;
            }

            char n = raw[++i];
            if (n is >= '0' and <= '7' && i + 2 < raw.Length - 1)
            {
                bytes.Add((byte)(((n - '0') * 64) + ((raw[i + 1] - '0') * 8) + (raw[i + 2] - '0')));
                i += 2;
                continue;
            }

            bytes.Add(n switch
            {
                't' => (byte)'\t',
                'n' => (byte)'\n',
                'r' => (byte)'\r',
                'a' => 7,
                'b' => 8,
                'f' => 12,
                'v' => 11,
                _ => (byte)n,
            });
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static void ApplyExclusions(string[] lines, LineInfo[] infos, List<FileEntry> entries, IReadOnlySet<string>? excludedPaths, IReadOnlySet<string>? clearedPaths)
    {
        bool[] privateKeyBegin = EntriesWithPrivateKeyBegin(lines, infos, entries);
        for (int e = 0; e < entries.Count; e++)
        {
            FileEntry entry = entries[e];
            string?[] paths = [entry.OldPath, entry.NewPath];
            bool pemLike = paths.Any(p => p is not null && FileExclusion.IsPemLike(p));

            if (paths.Any(p => p is not null && FileExclusion.HasKeyMaterialExtension(p)))
            {
                entry.ExcludedReason = FileExclusion.KeyMaterialExtension;
            }
            else if (entry.Binary)
            {
                entry.ExcludedReason = FileExclusion.Binary;
            }
            else if (pemLike && (privateKeyBegin[e] || !IsCleared(paths, clearedPaths)))
            {
                // B2: a .pem/.crt is excluded by default, even with no BEGIN marker in the hunks (only
                // part of the file may be visible). Only an explicit clear lifts this, and a BEGIN
                // marker in the hunks excludes it even then.
                entry.ExcludedReason = FileExclusion.PrivateKeyPem;
            }
            else if (excludedPaths is not null && paths.Any(p => p is not null && excludedPaths.Contains(p)))
            {
                entry.ExcludedReason = pemLike ? FileExclusion.PrivateKeyPem : CallerExcludedReason;
            }
        }

        for (int i = 0; i < infos.Length; i++)
        {
            ref LineInfo info = ref infos[i];
            if (info.Entry < 0 || entries[info.Entry].ExcludedReason is null)
            {
                continue;
            }

            info.Role = info.Role switch
            {
                LineRole.Body or LineRole.Plain => LineRole.ExcludedBody,
                LineRole.HunkHeader => LineRole.ExcludedHunkHeader,
                _ => info.Role,
            };
        }
    }

    /// <summary>True when every <c>.pem</c>/<c>.crt</c> path of the entry is in <paramref name="clearedPaths"/>.</summary>
    private static bool IsCleared(string?[] paths, IReadOnlySet<string>? clearedPaths) =>
        clearedPaths is not null && paths.All(p => p is null || !FileExclusion.IsPemLike(p) || clearedPaths.Contains(p));

    private static bool[] EntriesWithPrivateKeyBegin(string[] lines, LineInfo[] infos, List<FileEntry> entries)
    {
        var found = new bool[entries.Count];
        for (int i = 0; i < lines.Length; i++)
        {
            int entry = infos[i].Entry;
            if (entry >= 0 && !found[entry]
                && infos[i].Role is LineRole.Body or LineRole.HunkHeader or LineRole.Plain
                && PrivateKeyMarkers.Begin.IsMatch(lines[i].AsSpan(infos[i].ScanStart)))
            {
                found[entry] = true;
            }
        }

        return found;
    }
}
