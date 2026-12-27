using System.Text;
using System.Text.RegularExpressions;
using PrTooling.Core.Model;

namespace PrTooling.GitHub;

/// <summary>
/// The two gh shapes that are exempt from the repository allowlist (threat model T-CR-3 exception,
/// decided by the user for context files): they may name ANY repository the signed-in gh user can
/// read. Nothing else is exempt. Both are exact argument lists, in this order, with nothing added:
/// <list type="bullet">
/// <item><c>api repos/&lt;owner&gt;/&lt;repo&gt;/contents/&lt;encoded path&gt;?ref=&lt;full lowercase hex sha&gt; --method GET -H "Accept: application/vnd.github.object+json"</c></item>
/// <item><c>api repos/&lt;owner&gt;/&lt;repo&gt;/commits/HEAD --method GET -H "Accept: application/vnd.github.sha"</c> (the default-branch head, as a bare sha)</item>
/// </list>
/// The path is percent-encoded here (only <c>A-Za-z0-9-._~</c> and '/' stay literal, hex digits are
/// upper case) and the policy requires exactly that canonical form, so an argument can never contain
/// a space, a quote, a brace, a colon (gh fills <c>:owner</c> placeholders), '?' or '#' other than
/// the one <c>?ref=</c>, or an encoded form of "." or "..". The argument starts with <c>repos/</c>, so
/// it can never be read as a flag.
/// </summary>
public static partial class GhContextRead
{
    public const string ContentsAccept = "Accept: application/vnd.github.object+json";
    public const string ShaAccept = "Accept: application/vnd.github.sha";

    /// <summary>The longest argument list entry these shapes may have (a 400 character path can encode to much more than 512).</summary>
    internal const int MaxArgumentLength = 2048;

    private const string HeaderFlag = "-H";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>True when the list has the outline of one of the exempt shapes (then <see cref="Check"/> decides).</summary>
    internal static bool HasShape(IReadOnlyList<string> arguments) =>
        arguments.Count == 6 && arguments[0] == "api" && arguments[2] == "--method" && arguments[3] == "GET" && arguments[4] == HeaderFlag;

    /// <summary>The argument list for a contents read. Throws <see cref="GhException"/> (Refused) for a path that cannot be encoded.</summary>
    public static string[] ContentsArguments(RepositoryName repository, string path, string sha)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(sha);
        string encoded;
        try
        {
            encoded = Encode(path);
        }
        catch (EncoderFallbackException)
        {
            throw new GhException(GhFailureKind.Refused, "gh call refused: the path is not valid text.");
        }

        return ["api", $"repos/{repository.Owner}/{repository.Repo}/contents/{encoded}?ref={sha}", "--method", "GET", HeaderFlag, ContentsAccept];
    }

    /// <summary>The argument list that resolves a repository's default-branch head to a sha.</summary>
    public static string[] DefaultBranchHeadArguments(RepositoryName repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return ["api", $"repos/{repository.Owner}/{repository.Repo}/commits/HEAD", "--method", "GET", HeaderFlag, ShaAccept];
    }

    /// <summary>Null when <paramref name="arguments"/> is exactly one of the two exempt shapes, otherwise a one-line reason.</summary>
    internal static string? Check(IReadOnlyList<string> arguments)
    {
        if (!HasShape(arguments))
        {
            return "not an exempt context-read shape";
        }

        string endpoint = arguments[1];
        string header = arguments[5];

        Match contents = ContentsEndpoint().Match(endpoint);
        if (contents.Success)
        {
            if (header != ContentsAccept)
            {
                return "a contents read takes only the object media type header";
            }

            return CheckRepository(contents) ?? CheckPath(contents.Groups["path"].Value);
        }

        Match head = HeadEndpoint().Match(endpoint);
        if (head.Success)
        {
            return header != ShaAccept ? "a head read takes only the sha media type header" : CheckRepository(head);
        }

        return "'gh api' with a header allows only repos/<owner>/<repo>/contents/<path>?ref=<sha> or repos/<owner>/<repo>/commits/HEAD";
    }

    /// <summary>Percent-encodes a path: unreserved characters and '/' stay, every other UTF-8 byte becomes %XX (upper case).</summary>
    internal static string Encode(string path)
    {
        var builder = new StringBuilder(path.Length + 16);
        foreach (byte b in StrictUtf8.GetBytes(path))
        {
            if (IsUnreserved(b) || b == (byte)'/')
            {
                builder.Append((char)b);
            }
            else
            {
                builder.Append('%').Append("0123456789ABCDEF"[b >> 4]).Append("0123456789ABCDEF"[b & 0xF]);
            }
        }

        return builder.ToString();
    }

    private static string? CheckRepository(Match match) =>
        RepositoryName.TryParse($"{match.Groups["owner"].Value}/{match.Groups["repo"].Value}", out _)
            ? null
            : "'gh api': the owner or repository name is not valid";

    private static string? CheckPath(string encoded)
    {
        string? decoded = Decode(encoded);
        if (decoded is null)
        {
            return "'gh api': the path is not canonically percent-encoded UTF-8";
        }

        string? reason = ContextPath.Check(decoded);
        if (reason is not null)
        {
            return "'gh api': " + reason;
        }

        // Canonical form only: no encoded unreserved character (%2E, %41), no lower-case hex, nothing that
        // decodes to something else than what was checked.
        return string.Equals(Encode(decoded), encoded, StringComparison.Ordinal)
            ? null
            : "'gh api': the path is not in canonical percent-encoded form";
    }

    /// <summary>Strict decoding: '%' must be followed by two hex digits, and the bytes must be valid UTF-8. Null otherwise.</summary>
    private static string? Decode(string encoded)
    {
        var bytes = new List<byte>(encoded.Length);
        for (int i = 0; i < encoded.Length; i++)
        {
            char c = encoded[i];
            if (c == '%')
            {
                if (i + 2 >= encoded.Length)
                {
                    return null;
                }

                int high = HexValue(encoded[i + 1]);
                int low = HexValue(encoded[i + 2]);
                if (high < 0 || low < 0)
                {
                    return null;
                }

                bytes.Add((byte)((high << 4) | low));
                i += 2;
            }
            else if (c < 0x80 && (IsUnreserved((byte)c) || c == '/'))
            {
                bytes.Add((byte)c);
            }
            else
            {
                return null;
            }
        }

        try
        {
            return StrictUtf8.GetString([.. bytes]);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    private static bool IsUnreserved(byte b) =>
        b is (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z') or (>= (byte)'0' and <= (byte)'9')
            or (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~';

    [GeneratedRegex(
        @"^repos/(?<owner>[A-Za-z0-9-]+)/(?<repo>[A-Za-z0-9._-]+)/contents/(?<path>[A-Za-z0-9._~%/-]+)\?ref=(?<ref>[0-9a-f]{40}|[0-9a-f]{64})\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex ContentsEndpoint();

    [GeneratedRegex(
        @"^repos/(?<owner>[A-Za-z0-9-]+)/(?<repo>[A-Za-z0-9._-]+)/commits/HEAD\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex HeadEndpoint();
}
