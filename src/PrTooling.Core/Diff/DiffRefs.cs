using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PrTooling.Core.Diff;

/// <summary>
/// HunkRef (<c>h1-</c>), file ref (<c>f1-</c>) and diff fingerprint (<c>dfp1-</c>), algorithm v1
/// (docs/schema/README.md §4). Inputs are paths, header numbers, status and line-prefix characters
/// only: nothing here ever sees line content (redaction-spec §1.4).
/// </summary>
public static class DiffRefs
{
    /// <summary>The path git uses for the missing side of an added or deleted file.</summary>
    public const string DevNull = "/dev/null";

    public const string HunkRefPrefix = "h1-";
    public const string FileRefPrefix = "f1-";
    public const string FingerprintPrefix = "dfp1-";

    private const int RefHexLength = 16;

    /// <summary><c>h1-</c> + 16 hex of SHA-256("prtool-hunkref-v1" LF old LF new LF "oS,oC,nS,nC" LF).</summary>
    public static string HunkRef(string oldPath, string newPath, int oldStart, int oldCount, int newStart, int newCount)
    {
        ArgumentNullException.ThrowIfNull(oldPath);
        ArgumentNullException.ThrowIfNull(newPath);
        string input = string.Create(
            CultureInfo.InvariantCulture,
            $"prtool-hunkref-v1\n{oldPath}\n{newPath}\n{oldStart},{oldCount},{newStart},{newCount}\n");
        return HunkRefPrefix + ShortHash(input);
    }

    /// <summary><c>f1-</c> + 16 hex of SHA-256("prtool-fileref-v1" LF old LF new LF status LF).</summary>
    public static string FileRef(string oldPath, string newPath, DiffFileStatus status)
    {
        ArgumentNullException.ThrowIfNull(oldPath);
        ArgumentNullException.ThrowIfNull(newPath);
        return FileRefPrefix + ShortHash($"prtool-fileref-v1\n{oldPath}\n{newPath}\n{StatusName(status)}\n");
    }

    /// <summary>The status word hashed into <c>f1-</c> refs and the fingerprint.</summary>
    public static string StatusName(DiffFileStatus status) => status switch
    {
        DiffFileStatus.Binary => "binary",
        DiffFileStatus.Added => "added",
        DiffFileStatus.Deleted => "deleted",
        DiffFileStatus.Renamed => "renamed",
        DiffFileStatus.Copied => "copied",
        DiffFileStatus.ModeChanged => "modeChanged",
        DiffFileStatus.Modified => "modified",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown file status."),
    };

    /// <summary>
    /// The <c>dfp1-</c> fingerprint over file entries, hunk header numbers and the first character
    /// of every hunk body line, in diff order.
    /// </summary>
    public static string Fingerprint(IEnumerable<DiffFileEntry> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var builder = new StringBuilder("prtool-diff-fingerprint-v1\n");
        foreach (DiffFileEntry file in files)
        {
            builder.Append('F').Append('\t').Append(file.OldPath)
                .Append('\t').Append(file.NewPath)
                .Append('\t').Append(StatusName(file.Status)).Append('\n');
            foreach (DiffHunk hunk in file.Hunks)
            {
                builder.Append(CultureInfo.InvariantCulture, $"H\t{hunk.OldStart},{hunk.OldCount},{hunk.NewStart},{hunk.NewCount}\n");
                foreach (DiffLine line in hunk.Lines)
                {
                    builder.Append(PrefixChar(line.Kind));
                }

                builder.Append('\n');
            }
        }

        return FingerprintPrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    internal static char PrefixChar(DiffLineKind kind) => kind switch
    {
        DiffLineKind.Context => ' ',
        DiffLineKind.Deleted => '-',
        DiffLineKind.Added => '+',
        DiffLineKind.NoNewlineMarker => '\\',
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown line kind."),
    };

    private static string ShortHash(string input)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(input), hash);
        return Convert.ToHexStringLower(hash)[..RefHexLength];
    }
}
