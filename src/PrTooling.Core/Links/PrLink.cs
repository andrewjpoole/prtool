using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using PrTooling.Core.Model;

namespace PrTooling.Core.Links;

/// <summary>
/// A <c>pr://</c> anchor URI (README §7.1):
/// <code>
/// pr-uri   = "pr://" owner "/" repo "/" number "@" headSha "/" enc-path [ "?side=base" ] [ "#" range ]
/// range       = "L" start [ "-L" end ]          ; start, end: decimal, no leading zeros, >= 1
/// enc-path    = segment *( "/" segment )
/// segment     = 1*( unreserved / pct-encoded )
/// unreserved  = ALPHA / DIGIT / "-" / "." / "_" / "~"
/// pct-encoded = "%" HEXDIG HEXDIG             ; HEXDIG: 0-9 A-F a-f
/// </code>
/// Unreserved bytes are literal; every other byte of the UTF-8 path is <c>%XX</c>. Parsing accepts
/// upper- or lowercase hex; <see cref="Format()"/> writes uppercase. <c>/</c> only separates
/// segments: <c>%2F</c> is rejected. The only query is <c>?side=base</c>; no query means head, and an
/// explicit <c>?side=head</c> is rejected, so each side has one spelling.
/// <see cref="HeadSha"/> is always the PR head, even for base-side anchors. The parsed
/// <see cref="Anchor"/> never has a <see cref="Anchor.Symbol"/>, and <see cref="Format()"/> ignores it.
/// Parsing checks the grammar and the schema patterns of each part. It does not check
/// <c>start &lt;= end</c>: a reversed range in a link is INV-LNK-1 (README §9.3), which the validator
/// reports. The path must also satisfy the schema <c>$defs/path</c> rule (<see cref="RepoPath"/>). An
/// empty last segment (a trailing '/') is rejected by both that rule and the grammar's <c>1*</c>
/// segment; parsing and the constructor also check it directly, so <see cref="Format()"/> never emits
/// one (INV-LNK-1).
/// </summary>
public sealed record PrLink : Link
{
    public const string Scheme = "pr://";

    private const string BaseQuery = "side=base";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <exception cref="ArgumentException">A part does not satisfy its schema pattern, or the anchor has only one of startLine and endLine, or a line below 1.</exception>
    public PrLink(string owner, string repo, int number, string headSha, Anchor anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        string? error = CheckOwner(owner) ?? CheckRepo(repo) ?? CheckNumber(number) ?? CheckSha(headSha) ?? CheckAnchor(anchor);
        if (error is not null)
        {
            throw new ArgumentException(error);
        }

        Owner = owner;
        Repo = repo;
        Number = number;
        HeadSha = headSha;
        Anchor = anchor with { Symbol = null };
    }

    public string Owner { get; }

    public string Repo { get; }

    public int Number { get; }

    public string HeadSha { get; }

    public Anchor Anchor { get; }

    /// <summary>A link to <paramref name="anchor"/> in the PR named by <paramref name="prRef"/> at its head.</summary>
    public static PrLink For(PrRef prRef, Anchor anchor)
    {
        ArgumentNullException.ThrowIfNull(prRef);
        return new PrLink(prRef.Owner, prRef.Repo, prRef.Number, prRef.HeadSha, anchor);
    }

    /// <summary>Formats a link to <paramref name="anchor"/> without building a <see cref="PrLink"/> first.</summary>
    public static string Format(PrRef prRef, Anchor anchor) => For(prRef, anchor).Format();

    /// <summary>
    /// The canonical form: uppercase percent-encoding, <c>?side=base</c> only for base,
    /// <c>#Ln</c> when start equals end and <c>#Ln-Lm</c> otherwise.
    /// </summary>
    public override string Format()
    {
        var sb = new StringBuilder(Scheme.Length + 128);
        sb.Append(Scheme).Append(Owner).Append('/').Append(Repo).Append('/')
            .Append(Number.ToString(CultureInfo.InvariantCulture)).Append('@').Append(HeadSha).Append('/');
        AppendEncodedPath(sb, Anchor.Path);

        if (Anchor.Side == Side.Base)
        {
            sb.Append('?').Append(BaseQuery);
        }

        if (Anchor.StartLine is int start && Anchor.EndLine is int end)
        {
            sb.Append("#L").Append(start.ToString(CultureInfo.InvariantCulture));
            if (end != start)
            {
                sb.Append("-L").Append(end.ToString(CultureInfo.InvariantCulture));
            }
        }

        return sb.ToString();
    }

    public override string ToString() => Format();

    public static bool TryParse(string? text, [NotNullWhen(true)] out PrLink? link, [NotNullWhen(false)] out string? error)
    {
        link = null;
        error = TryParseCore(text, out link);
        return error is null;
    }

    /// <exception cref="FormatException">The text is not a valid pr:// URI.</exception>
    public static new PrLink Parse(string text) =>
        TryParse(text, out PrLink? link, out string? error) ? link : throw new FormatException(error);

    private static string? TryParseCore(string? text, out PrLink? link)
    {
        link = null;
        if (text is null || !text.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return "A pr:// link must start with \"pr://\".";
        }

        ReadOnlySpan<char> rest = text.AsSpan(Scheme.Length);

        int? start = null;
        int? end = null;
        int hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            string? rangeError = ParseRange(rest[(hash + 1)..], out start, out end);
            if (rangeError is not null)
            {
                return rangeError;
            }

            rest = rest[..hash];
        }

        Side side = Side.Head;
        int question = rest.IndexOf('?');
        if (question >= 0)
        {
            if (!rest[(question + 1)..].SequenceEqual(BaseQuery))
            {
                return "The only query allowed in a pr:// link is \"?side=base\".";
            }

            side = Side.Base;
            rest = rest[..question];
        }

        if (!TakeSegment(ref rest, out ReadOnlySpan<char> owner) ||
            !TakeSegment(ref rest, out ReadOnlySpan<char> repo) ||
            !TakeSegment(ref rest, out ReadOnlySpan<char> numberAndSha))
        {
            return "A pr:// link needs owner/repo/number@headSha/path.";
        }

        int at = numberAndSha.IndexOf('@');
        if (at < 0)
        {
            return "A pr:// link needs number@headSha after the repository.";
        }

        if (!TryParseDecimal(numberAndSha[..at], out int number))
        {
            return "The PR number must be a decimal of at least 1 with no leading zeros.";
        }

        string ownerText = owner.ToString();
        string repoText = repo.ToString();
        string sha = numberAndSha[(at + 1)..].ToString();
        string? partError = CheckOwner(ownerText) ?? CheckRepo(repoText) ?? CheckSha(sha);
        if (partError is not null)
        {
            return partError;
        }

        string? pathError = DecodePath(rest, out string? path);
        if (pathError is not null)
        {
            return pathError;
        }

        link = new PrLink(ownerText, repoText, number, sha, new Anchor { Path = path!, Side = side, StartLine = start, EndLine = end });
        return null;
    }

    private static bool TakeSegment(ref ReadOnlySpan<char> rest, out ReadOnlySpan<char> segment)
    {
        int slash = rest.IndexOf('/');
        if (slash <= 0)
        {
            segment = default;
            return false;
        }

        segment = rest[..slash];
        rest = rest[(slash + 1)..];
        return true;
    }

    private static string? ParseRange(ReadOnlySpan<char> fragment, out int? start, out int? end)
    {
        start = null;
        end = null;
        const string Error = "The fragment must be #L<start> or #L<start>-L<end>, decimals of at least 1 with no leading zeros.";
        if (fragment.Length < 2 || fragment[0] != 'L')
        {
            return Error;
        }

        fragment = fragment[1..];
        int dash = fragment.IndexOf('-');
        ReadOnlySpan<char> first = dash < 0 ? fragment : fragment[..dash];
        if (!TryParseDecimal(first, out int s))
        {
            return Error;
        }

        int e = s;
        if (dash >= 0)
        {
            ReadOnlySpan<char> second = fragment[(dash + 1)..];
            if (second.Length < 2 || second[0] != 'L' || !TryParseDecimal(second[1..], out e))
            {
                return Error;
            }
        }

        start = s;
        end = e;
        return null;
    }

    private static bool TryParseDecimal(ReadOnlySpan<char> digits, out int value)
    {
        value = 0;
        return digits.Length > 0 &&
            digits[0] != '0' &&
            !digits.ContainsAnyExceptInRange('0', '9') &&
            int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static void AppendEncodedPath(StringBuilder sb, string path)
    {
        Span<byte> buffer = stackalloc byte[4];
        foreach (Rune rune in path.EnumerateRunes())
        {
            if (rune.Value == '/' || (rune.IsAscii && IsUnreserved((char)rune.Value)))
            {
                sb.Append((char)rune.Value);
                continue;
            }

            int written = rune.EncodeToUtf8(buffer);
            for (int i = 0; i < written; i++)
            {
                sb.Append('%').Append(buffer[i].ToString("X2", CultureInfo.InvariantCulture));
            }
        }
    }

    private static string? DecodePath(ReadOnlySpan<char> encoded, out string? path)
    {
        path = null;
        if (encoded.IsEmpty)
        {
            return "A pr:// link needs a file path after the head SHA.";
        }

        if (encoded[^1] == '/')
        {
            return "A pr:// path cannot end in '/' (empty segment).";
        }

        var bytes = new List<byte>(encoded.Length);
        for (int i = 0; i < encoded.Length; i++)
        {
            char c = encoded[i];
            if (c == '%')
            {
                if (i + 2 >= encoded.Length || !char.IsAsciiHexDigit(encoded[i + 1]) || !char.IsAsciiHexDigit(encoded[i + 2]))
                {
                    return "A '%' in the path must be followed by two hex digits.";
                }

                byte b = (byte)((HexValue(encoded[i + 1]) << 4) | HexValue(encoded[i + 2]));
                if (b == (byte)'/')
                {
                    return "An encoded '/' (%2F) is not allowed in a path segment.";
                }

                bytes.Add(b);
                i += 2;
            }
            else if (c == '/' || (char.IsAscii(c) && IsUnreserved(c)))
            {
                bytes.Add((byte)c);
            }
            else
            {
                return "Path characters outside A-Z a-z 0-9 - . _ ~ and '/' must be percent-encoded.";
            }
        }

        try
        {
            path = StrictUtf8.GetString(bytes.ToArray());
        }
        catch (DecoderFallbackException)
        {
            return "The decoded path is not valid UTF-8.";
        }

        return RepoPath.IsValid(path) ? null : "The decoded path is not a valid repository path (schema $defs/path).";
    }

    private static bool IsWellFormedUtf16(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(s[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static int HexValue(char c) => c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10;

    private static bool IsUnreserved(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~';

    private static string? CheckOwner(string? owner)
    {
        // ^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$
        bool ok = !string.IsNullOrEmpty(owner) && owner.Length <= 39 && char.IsAsciiLetterOrDigit(owner[0]) &&
            owner.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
        return ok ? null : "The owner does not match the schema prRef.owner pattern.";
    }

    private static string? CheckRepo(string? repo)
    {
        // ^[A-Za-z0-9._-]{1,100}$
        bool ok = !string.IsNullOrEmpty(repo) && repo.Length <= 100 &&
            repo.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');
        return ok ? null : "The repository does not match the schema prRef.repo pattern.";
    }

    private static string? CheckNumber(int number) =>
        number >= 1 ? null : "The PR number must be at least 1.";

    private static string? CheckSha(string? sha)
    {
        // ^([0-9a-f]{40}|[0-9a-f]{64})$
        bool ok = sha is { Length: 40 or 64 } && sha.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');
        return ok ? null : "The head SHA must be 40 or 64 lowercase hex characters.";
    }

    private static string? CheckAnchor(Anchor anchor)
    {
        if (!RepoPath.IsValid(anchor.Path))
        {
            return "The anchor path is not a valid repository path (schema $defs/path).";
        }

        if (anchor.Path.EndsWith('/'))
        {
            return "A pr:// anchor path cannot end in '/' (empty segment).";
        }

        if (anchor.Path.AsSpan().ContainsAnyInRange('\uD800', '\uDFFF') && !IsWellFormedUtf16(anchor.Path))
        {
            return "The anchor path contains an unpaired surrogate and cannot be encoded as UTF-8.";
        }

        if (anchor.StartLine.HasValue != anchor.EndLine.HasValue)
        {
            return "An anchor has both startLine and endLine or neither.";
        }

        if (anchor.StartLine < 1 || anchor.EndLine < 1)
        {
            return "Anchor lines start at 1.";
        }

        if (!Enum.IsDefined(anchor.Side))
        {
            return "The anchor side is not base or head.";
        }

        return null;
    }
}
