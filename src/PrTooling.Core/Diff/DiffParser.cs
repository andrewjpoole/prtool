using System.Text;
using System.Text.Unicode;

namespace PrTooling.Core.Diff;

/// <summary>
/// Parses a git unified diff (as <c>git diff</c> and <c>gh pr diff</c> write it) into the diff model
/// of docs/schema/README.md §3. Pure: bytes in, model out, no I/O.
/// <para>
/// Malformed input never throws: it yields <c>INV-DIFF-2</c> errors. Parsing is strict, because a
/// story is only valid against a diff that parses without error; an unrecognised line is an error
/// rather than something to skip. Line content is never decoded, stored or quoted in an error
/// message; only header lines (paths) are decoded.
/// </para>
/// </summary>
public static class DiffParser
{
    /// <summary>The invariant code every parse error carries.</summary>
    public const string ErrorCode = "INV-DIFF-2";

    /// <summary>Maximum path length in Unicode code points (schema <c>path.maxLength</c>).</summary>
    public const int MaxPathLength = 4096;

    /// <summary>Parses raw diff bytes, exactly as stored in the snapshot.</summary>
    public static DiffParseResult Parse(ReadOnlySpan<byte> diff)
    {
        var parser = new Parser(diff);
        return parser.Run();
    }

    private ref struct Parser
    {
        private readonly ReadOnlySpan<byte> _diff;
        private readonly List<(int Start, int Length)> _lines;
        private readonly List<DiffFileEntry> _files = [];
        private int _index;
        private DiffError? _error;

        public Parser(ReadOnlySpan<byte> diff)
        {
            _diff = diff;
            _lines = SplitLines(diff);
        }

        public DiffParseResult Run()
        {
            while (_index < _lines.Count)
            {
                if (!Line(_index).StartsWith("diff --git "u8))
                {
                    return Fail(_index, "expected a 'diff --git' line to start a file entry");
                }

                if (!ParseEntry())
                {
                    return DiffParseResult.Failure([_error!]);
                }
            }

            List<DiffError> errors = CheckUniqueness(_files);
            return errors.Count > 0
                ? DiffParseResult.Failure(errors)
                : DiffParseResult.Success(new ParsedDiff(_files));
        }

        private readonly ReadOnlySpan<byte> Line(int index)
        {
            (int start, int length) = _lines[index];
            return _diff.Slice(start, length);
        }

        private readonly bool AtEntryBoundary => _index >= _lines.Count || Line(_index).StartsWith("diff --git "u8);

        private DiffParseResult Fail(int index, string message)
        {
            SetError(index, message);
            return DiffParseResult.Failure([_error!]);
        }

        private bool SetError(int index, string message)
        {
            _error = new DiffError(ErrorCode, index + 1, message);
            return false;
        }

        private bool ParseEntry()
        {
            int entryIndex = _index;
            string? gitHeader = DecodeHeader(Line(_index)["diff --git "u8.Length..]);
            if (gitHeader is null)
            {
                return SetError(entryIndex, "'diff --git' line is not valid UTF-8");
            }

            _index++;
            var header = new EntryHeader();
            var hunks = new List<DiffHunk>();

            while (!AtEntryBoundary)
            {
                ReadOnlySpan<byte> line = Line(_index);
                if (line.StartsWith("--- "u8))
                {
                    if (!ParseMinusPlus(header) || !ParseHunks(hunks))
                    {
                        return false;
                    }

                    break;
                }

                if (line.StartsWith("@@"u8))
                {
                    return SetError(_index, "hunk header before the '---' and '+++' lines");
                }

                if (line.StartsWith("Binary files "u8))
                {
                    header.Binary = true;
                    _index++;
                    if (!AtEntryBoundary)
                    {
                        return SetError(_index, "unexpected line after a 'Binary files' line");
                    }

                    break;
                }

                if (line.StartsWith("GIT binary patch"u8))
                {
                    // The base85 payload cannot contain a space, so it can never look like a 'diff --git' line.
                    header.Binary = true;
                    _index++;
                    while (!AtEntryBoundary)
                    {
                        _index++;
                    }

                    break;
                }

                if (!ParseExtendedHeader(line, header))
                {
                    return false;
                }

                _index++;
            }

            return FinishEntry(entryIndex, gitHeader, header, hunks);
        }

        private bool ParseExtendedHeader(ReadOnlySpan<byte> line, EntryHeader header)
        {
            if (line.StartsWith("old mode "u8))
            {
                header.ModeChanged = true;
            }
            else if (line.StartsWith("new mode "u8))
            {
                header.ModeChanged = true;
            }
            else if (line.StartsWith("new file mode "u8))
            {
                header.NewFile = true;
            }
            else if (line.StartsWith("deleted file mode "u8))
            {
                header.DeletedFile = true;
            }
            else if (line.StartsWith("rename from "u8))
            {
                return ParseBarePath(line["rename from "u8.Length..], out header.RenameFrom);
            }
            else if (line.StartsWith("rename to "u8))
            {
                return ParseBarePath(line["rename to "u8.Length..], out header.RenameTo);
            }
            else if (line.StartsWith("copy from "u8))
            {
                return ParseBarePath(line["copy from "u8.Length..], out header.CopyFrom);
            }
            else if (line.StartsWith("copy to "u8))
            {
                return ParseBarePath(line["copy to "u8.Length..], out header.CopyTo);
            }
            else if (!line.StartsWith("index "u8) && !line.StartsWith("similarity index "u8) && !line.StartsWith("dissimilarity index "u8))
            {
                return SetError(_index, "unrecognised line in a file entry header");
            }

            return true;
        }

        private bool ParseBarePath(ReadOnlySpan<byte> rest, out string? path)
        {
            path = null;
            string? text = DecodeHeader(rest);
            if (text is null)
            {
                return SetError(_index, "path is not valid UTF-8");
            }

            if (text.StartsWith('"'))
            {
                if (!TryUnquote(text, 0, out string? unquoted, out int end) || end != text.Length)
                {
                    return SetError(_index, "malformed quoted path");
                }

                text = unquoted;
            }

            path = text;
            return true;
        }

        private bool ParseMinusPlus(EntryHeader header)
        {
            if (!ParseLabelPath(Line(_index)["--- "u8.Length..], "a/", out header.MinusPath))
            {
                return SetError(_index, "malformed '---' path");
            }

            _index++;
            if (_index >= _lines.Count || !Line(_index).StartsWith("+++ "u8))
            {
                return SetError(_index - 1, "'---' line is not followed by a '+++' line");
            }

            if (!ParseLabelPath(Line(_index)["+++ "u8.Length..], "b/", out header.PlusPath))
            {
                return SetError(_index, "malformed '+++' path");
            }

            _index++;
            return true;
        }

        private bool ParseHunks(List<DiffHunk> hunks)
        {
            while (_index < _lines.Count && Line(_index).StartsWith("@@"u8))
            {
                if (!ParseHunk(hunks))
                {
                    return false;
                }
            }

            if (AtEntryBoundary)
            {
                return true;
            }

            byte first = Line(_index).IsEmpty ? (byte)0 : Line(_index)[0];
            return first is (byte)' ' or (byte)'-' or (byte)'+' or (byte)'\\'
                ? SetError(_index, "hunk body is longer than the counts in its header")
                : SetError(_index, "unexpected line after a hunk");
        }

        private bool ParseHunk(List<DiffHunk> hunks)
        {
            int headerIndex = _index;
            if (!TryParseHunkHeader(Line(_index), out int oldStart, out int oldCount, out int newStart, out int newCount))
            {
                return SetError(_index, "malformed hunk header");
            }

            if ((oldCount > 0 && oldStart < 1) || (newCount > 0 && newStart < 1))
            {
                return SetError(_index, "hunk header starts a non-empty range at line 0");
            }

            if (oldCount == 0 && newCount == 0)
            {
                return SetError(_index, "hunk header has zero lines on both sides");
            }

            if ((long)oldStart + oldCount > int.MaxValue || (long)newStart + newCount > int.MaxValue)
            {
                return SetError(_index, "hunk header range is out of bounds");
            }

            _index++;
            var lines = new List<DiffLine>();
            int remainingOld = oldCount;
            int remainingNew = newCount;
            int baseLine = oldStart;
            int headLine = newStart;
            bool previousWasBody = false;

            while (remainingOld > 0 || remainingNew > 0)
            {
                if (_index >= _lines.Count)
                {
                    return SetError(headerIndex, "hunk body ends before the counts in its header are reached");
                }

                ReadOnlySpan<byte> line = Line(_index);
                int diffLine = _index + 1;
                switch (line.IsEmpty ? (byte)0 : line[0])
                {
                    case (byte)' ' when remainingOld > 0 && remainingNew > 0:
                        lines.Add(new DiffLine(DiffLineKind.Context, baseLine++, headLine++, diffLine));
                        remainingOld--;
                        remainingNew--;
                        break;
                    case (byte)'-' when remainingOld > 0:
                        lines.Add(new DiffLine(DiffLineKind.Deleted, baseLine++, null, diffLine));
                        remainingOld--;
                        break;
                    case (byte)'+' when remainingNew > 0:
                        lines.Add(new DiffLine(DiffLineKind.Added, null, headLine++, diffLine));
                        remainingNew--;
                        break;
                    case (byte)'\\' when previousWasBody:
                        lines.Add(new DiffLine(DiffLineKind.NoNewlineMarker, null, null, diffLine));
                        previousWasBody = false;
                        _index++;
                        continue;
                    case (byte)' ' or (byte)'-' or (byte)'+':
                        return SetError(_index, "hunk body line exceeds the counts in its header");
                    case (byte)'\\':
                        return SetError(_index, "'\\' marker does not follow a hunk body line");
                    default:
                        return SetError(_index, "hunk body line does not start with ' ', '-', '+' or '\\' (body shorter than its header counts)");
                }

                previousWasBody = true;
                _index++;
            }

            if (previousWasBody && _index < _lines.Count && Line(_index).StartsWith("\\"u8))
            {
                lines.Add(new DiffLine(DiffLineKind.NoNewlineMarker, null, null, _index + 1));
                _index++;
            }

            hunks.Add(new DiffHunk(Ref: string.Empty, oldStart, oldCount, newStart, newCount, headerIndex + 1, lines));
            return true;
        }

        private bool FinishEntry(int entryIndex, string gitHeader, EntryHeader header, List<DiffHunk> hunks)
        {
            string? oldPath;
            string? newPath;
            if (header.MinusPath is not null)
            {
                (oldPath, newPath) = (header.MinusPath, header.PlusPath);
            }
            else if (header.RenameFrom is not null || header.RenameTo is not null)
            {
                (oldPath, newPath) = (header.RenameFrom, header.RenameTo);
            }
            else if (header.CopyFrom is not null || header.CopyTo is not null)
            {
                (oldPath, newPath) = (header.CopyFrom, header.CopyTo);
            }
            else if (!TryParseGitHeaderNames(gitHeader, out oldPath, out newPath))
            {
                return SetError(entryIndex, "cannot read the paths from the 'diff --git' line");
            }

            if (oldPath is null || newPath is null)
            {
                return SetError(entryIndex, "rename or copy header is missing its 'from' or 'to' line");
            }

            if (header.NewFile && header.DeletedFile)
            {
                return SetError(entryIndex, "file entry is marked both new and deleted");
            }

            if (header.NewFile)
            {
                oldPath = DiffRefs.DevNull;
            }

            if (header.DeletedFile)
            {
                newPath = DiffRefs.DevNull;
            }

            if (oldPath == DiffRefs.DevNull && newPath == DiffRefs.DevNull)
            {
                return SetError(entryIndex, "file entry has /dev/null on both sides");
            }

            if ((oldPath != DiffRefs.DevNull && !IsValidPath(oldPath)) || (newPath != DiffRefs.DevNull && !IsValidPath(newPath)))
            {
                return SetError(entryIndex, "path is not a valid repository-relative path (schema 'path')");
            }

            DiffFileStatus status =
                header.Binary ? DiffFileStatus.Binary
                : oldPath == DiffRefs.DevNull ? DiffFileStatus.Added
                : newPath == DiffRefs.DevNull ? DiffFileStatus.Deleted
                : header.RenameFrom is not null ? DiffFileStatus.Renamed
                : header.CopyFrom is not null ? DiffFileStatus.Copied
                : header.ModeChanged ? DiffFileStatus.ModeChanged
                : DiffFileStatus.Modified;

            DiffHunk[] withRefs = hunks
                .Select(h => h with { Ref = DiffRefs.HunkRef(oldPath, newPath, h.OldStart, h.OldCount, h.NewStart, h.NewCount) })
                .ToArray();
            _files.Add(new DiffFileEntry(DiffRefs.FileRef(oldPath, newPath, status), oldPath, newPath, status, entryIndex + 1, withRefs));
            return true;
        }
    }

    private sealed class EntryHeader
    {
        public bool Binary;
        public bool NewFile;
        public bool DeletedFile;
        public bool ModeChanged;
        public string? RenameFrom;
        public string? RenameTo;
        public string? CopyFrom;
        public string? CopyTo;
        public string? MinusPath;
        public string? PlusPath;
    }

    private static List<(int Start, int Length)> SplitLines(ReadOnlySpan<byte> diff)
    {
        var lines = new List<(int, int)>();
        int start = 0;
        while (start < diff.Length)
        {
            int lf = diff[start..].IndexOf((byte)'\n');
            if (lf < 0)
            {
                lines.Add((start, diff.Length - start));
                break;
            }

            lines.Add((start, lf));
            start += lf + 1;
        }

        return lines;
    }

    /// <summary>INV-DIFF-2: unique (oldPath, newPath) per entry, and no ref collision on the 64-bit truncation.</summary>
    private static List<DiffError> CheckUniqueness(List<DiffFileEntry> files)
    {
        var errors = new List<DiffError>();
        var pairs = new Dictionary<(string, string), int>();
        var refs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (DiffFileEntry file in files)
        {
            if (!pairs.TryAdd((file.OldPath, file.NewPath), file.DiffLineNumber))
            {
                errors.Add(new DiffError(ErrorCode, file.DiffLineNumber, $"file entry repeats the (oldPath, newPath) pair of the entry at line {pairs[(file.OldPath, file.NewPath)]}"));
                continue;
            }

            if (!refs.TryAdd(file.FileRef, file.DiffLineNumber))
            {
                errors.Add(new DiffError(ErrorCode, file.DiffLineNumber, $"file ref collides with the ref of line {refs[file.FileRef]}"));
            }

            foreach (DiffHunk hunk in file.Hunks)
            {
                if (!refs.TryAdd(hunk.Ref, hunk.DiffLineNumber))
                {
                    errors.Add(new DiffError(ErrorCode, hunk.DiffLineNumber, $"hunk ref collides with the ref of line {refs[hunk.Ref]}"));
                }
            }
        }

        return errors;
    }

    /// <summary>Parses <c>@@ -oS[,oC] +nS[,nC] @@</c>; an omitted count is 1. Text after the closing <c>@@</c> is ignored.</summary>
    internal static bool TryParseHunkHeader(ReadOnlySpan<byte> line, out int oldStart, out int oldCount, out int newStart, out int newCount)
    {
        oldStart = oldCount = newStart = newCount = 0;
        if (!line.StartsWith("@@ -"u8))
        {
            return false;
        }

        int pos = "@@ -"u8.Length;
        if (!TryReadRange(line, ref pos, out oldStart, out oldCount) || !line[pos..].StartsWith(" +"u8))
        {
            return false;
        }

        pos += 2;
        return TryReadRange(line, ref pos, out newStart, out newCount) && line[pos..].StartsWith(" @@"u8);
    }

    private static bool TryReadRange(ReadOnlySpan<byte> line, ref int pos, out int start, out int count)
    {
        count = 1;
        if (!TryReadNumber(line, ref pos, out start))
        {
            return false;
        }

        if (pos < line.Length && line[pos] == (byte)',')
        {
            pos++;
            return TryReadNumber(line, ref pos, out count);
        }

        return true;
    }

    private static bool TryReadNumber(ReadOnlySpan<byte> line, ref int pos, out int value)
    {
        value = 0;
        int begin = pos;
        long accumulator = 0;
        while (pos < line.Length && line[pos] is >= (byte)'0' and <= (byte)'9')
        {
            accumulator = (accumulator * 10) + (line[pos] - (byte)'0');
            if (accumulator > int.MaxValue)
            {
                return false;
            }

            pos++;
        }

        value = (int)accumulator;
        return pos > begin;
    }

    private static string? DecodeHeader(ReadOnlySpan<byte> bytes) =>
        Utf8.IsValid(bytes) ? Encoding.UTF8.GetString(bytes) : null;

    /// <summary>
    /// A <c>---</c>/<c>+++</c> path: quoted or not, then an optional TAB and trailer (git appends a
    /// TAB when the name contains a space). <c>/dev/null</c> is kept; otherwise the prefix is removed.
    /// </summary>
    private static bool ParseLabelPath(ReadOnlySpan<byte> rest, string prefix, out string? path)
    {
        path = null;
        string? text = DecodeHeader(rest);
        if (text is null)
        {
            return false;
        }

        string raw;
        if (text.StartsWith('"'))
        {
            if (!TryUnquote(text, 0, out string? unquoted, out int end) || (end != text.Length && text[end] != '\t'))
            {
                return false;
            }

            raw = unquoted;
        }
        else
        {
            int tab = text.IndexOf('\t', StringComparison.Ordinal);
            raw = tab < 0 ? text : text[..tab];
        }

        if (raw == DiffRefs.DevNull)
        {
            path = raw;
            return true;
        }

        if (!raw.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        path = raw[prefix.Length..];
        return true;
    }

    /// <summary>
    /// Reads the two names of a <c>diff --git a/X b/Y</c> line. Unquoted names may contain spaces;
    /// the split is the one whose two names agree, as git itself resolves it. Used only when no
    /// <c>---</c>/<c>+++</c> or rename/copy lines name the paths.
    /// </summary>
    internal static bool TryParseGitHeaderNames(string rest, out string? oldPath, out string? newPath)
    {
        oldPath = newPath = null;
        string? a = null;
        string? b = null;
        if (rest.StartsWith('"'))
        {
            if (!TryUnquote(rest, 0, out a, out int end) || end >= rest.Length || rest[end] != ' ')
            {
                return false;
            }

            string second = rest[(end + 1)..];
            if (second.StartsWith('"'))
            {
                if (!TryUnquote(second, 0, out b, out int secondEnd) || secondEnd != second.Length)
                {
                    return false;
                }
            }
            else
            {
                b = second;
            }
        }
        else if (rest.EndsWith('"'))
        {
            for (int i = rest.IndexOf(" \"", StringComparison.Ordinal); i >= 0; i = rest.IndexOf(" \"", i + 1, StringComparison.Ordinal))
            {
                if (TryUnquote(rest, i + 1, out string? candidate, out int end) && end == rest.Length)
                {
                    a = rest[..i];
                    b = candidate;
                    break;
                }
            }
        }
        else
        {
            var splits = new List<int>();
            for (int i = rest.IndexOf(" b/", StringComparison.Ordinal); i >= 0; i = rest.IndexOf(" b/", i + 1, StringComparison.Ordinal))
            {
                splits.Add(i);
            }

            int chosen = splits.FindIndex(i => rest.Length - i - 1 == i && string.CompareOrdinal(rest, 2, rest, i + 3, i - 2) == 0);
            int split = chosen >= 0 ? splits[chosen] : splits.Count == 1 ? splits[0] : -1;
            if (split < 0)
            {
                return false;
            }

            a = rest[..split];
            b = rest[(split + 1)..];
        }

        if (a is null || b is null || !a.StartsWith("a/", StringComparison.Ordinal) || !b.StartsWith("b/", StringComparison.Ordinal))
        {
            return false;
        }

        oldPath = a[2..];
        newPath = b[2..];
        return true;
    }

    /// <summary>
    /// Undoes git's C-style quoting starting at the opening quote <paramref name="start"/>: escapes
    /// <c>\a \b \t \n \v \f \r \" \\</c> and three-digit octal bytes. The bytes must be UTF-8.
    /// </summary>
    internal static bool TryUnquote(string text, int start, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value, out int end)
    {
        value = null;
        end = -1;
        if (start >= text.Length || text[start] != '"')
        {
            return false;
        }

        var bytes = new List<byte>();
        Span<byte> buffer = stackalloc byte[4];
        int i = start + 1;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '"')
            {
                byte[] array = [.. bytes];
                if (!Utf8.IsValid(array))
                {
                    return false;
                }

                value = Encoding.UTF8.GetString(array);
                end = i + 1;
                return true;
            }

            if (c == '\\')
            {
                if (i + 1 >= text.Length)
                {
                    return false;
                }

                char e = text[i + 1];
                byte? simple = e switch
                {
                    'a' => 0x07,
                    'b' => 0x08,
                    't' => 0x09,
                    'n' => 0x0A,
                    'v' => 0x0B,
                    'f' => 0x0C,
                    'r' => 0x0D,
                    '"' => (byte)'"',
                    '\\' => (byte)'\\',
                    _ => null,
                };
                if (simple is not null)
                {
                    bytes.Add(simple.Value);
                    i += 2;
                    continue;
                }

                if (i + 3 < text.Length && e is >= '0' and <= '3' && text[i + 2] is >= '0' and <= '7' && text[i + 3] is >= '0' and <= '7')
                {
                    bytes.Add((byte)(((e - '0') << 6) | ((text[i + 2] - '0') << 3) | (text[i + 3] - '0')));
                    i += 4;
                    continue;
                }

                return false;
            }

            if (Rune.DecodeFromUtf16(text.AsSpan(i), out Rune rune, out int consumed) != System.Buffers.OperationStatus.Done)
            {
                return false;
            }

            int written = rune.EncodeToUtf8(buffer);
            for (int k = 0; k < written; k++)
            {
                bytes.Add(buffer[k]);
            }

            i += consumed;
        }

        return false;
    }

    /// <summary>
    /// The schema <c>path</c> rule: 1..4096 Unicode code points (JSON Schema <c>maxLength</c>
    /// counts code points, not UTF-16 units), no leading '/', no empty, '.' or '..' segments, no
    /// backslash, no control characters (so TAB and LF cannot make the ref and fingerprint
    /// encodings ambiguous). Paths reach here from validated UTF-8, so surrogates are paired.
    /// </summary>
    internal static bool IsValidPath(string path)
    {
        if (path.Length == 0)
        {
            return false;
        }

        int codePoints = 0;
        foreach (char c in path)
        {
            if (c < 0x20 || c == 0x7F || c == '\\')
            {
                return false;
            }

            if (!char.IsLowSurrogate(c))
            {
                codePoints++;
            }
        }

        if (codePoints > MaxPathLength)
        {
            return false;
        }

        foreach (string segment in path.Split('/'))
        {
            if (segment is "" or "." or "..")
            {
                return false;
            }
        }

        return true;
    }
}
