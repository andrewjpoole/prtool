using System.Diagnostics;
using System.Net.Http.Headers;

namespace PrTooling.Llm;

/// <summary>
/// The gateway credential headers from <c>ANTHROPIC_CUSTOM_HEADERS</c> (threat model T-CR-1, T-CR-5).
/// Held in memory only. Nothing about them is observable from outside this type except
/// <see cref="ApplyTo"/>: <see cref="ToString"/> is constant, there are no public members, it is not
/// a record (a record would print its members), and parse errors give a line number only, never a
/// name, value, prefix, suffix or length.
/// </summary>
[DebuggerDisplay("GatewayCredentials")]
internal sealed class GatewayCredentials
{
    /// <summary>Upper bounds that keep a malformed variable from producing huge requests.</summary>
    internal const int MaxHeaders = 32;
    internal const int MaxTotalLength = 16 * 1024;

    /// <summary>
    /// Header names prtool sets itself or that change how the request is framed or routed. A
    /// credential variable that tries to set one is refused (fail closed), compared case-insensitively.
    /// </summary>
    internal static readonly IReadOnlySet<string> ReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Host",
        "Content-Length",
        "Content-Type",
        "Content-Encoding",
        "Transfer-Encoding",
        "Connection",
        "Keep-Alive",
        "Upgrade",
        "Expect",
        "TE",
        "Trailer",
        "anthropic-version",
    };

    /// <summary>Any header starting with this prefix is refused too (Proxy-Authorization, Proxy-Connection, ...).</summary>
    internal const string ReservedPrefix = "Proxy-";

    private readonly KeyValuePair<string, string>[] _headers;

    private GatewayCredentials(KeyValuePair<string, string>[] headers) => _headers = headers;

    /// <summary>
    /// Parses the <c>Name: Value</c> lines of <c>ANTHROPIC_CUSTOM_HEADERS</c> (newline-separated, the
    /// Claude Code format). Blank lines are skipped. Returns null when the variable is unset or holds only
    /// whitespace. Every other problem throws <see cref="LlmException"/> naming the variable and a line
    /// number only.
    /// </summary>
    internal static GatewayCredentials? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (value.Length > MaxTotalLength)
        {
            throw Malformed("it is longer than prtool accepts");
        }

        var headers = new List<KeyValuePair<string, string>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[] lines = value.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].EndsWith('\r') ? lines[i][..^1] : lines[i];
            if (line.Trim(' ', '\t').Length == 0)
            {
                continue;
            }

            int lineNumber = i + 1;
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                throw Malformed($"line {lineNumber} is not 'Name: Value'");
            }

            string name = line[..colon];
            string headerValue = line[(colon + 1)..].Trim(' ', '\t');
            if (!IsToken(name))
            {
                throw Malformed($"line {lineNumber} has an invalid header name");
            }

            if (headerValue.Length == 0 || !IsFieldValue(headerValue))
            {
                throw Malformed($"line {lineNumber} has an empty or invalid header value");
            }

            if (ReservedNames.Contains(name) || name.StartsWith(ReservedPrefix, StringComparison.OrdinalIgnoreCase))
            {
                throw Malformed($"line {lineNumber} sets a header prtool does not allow");
            }

            if (!seen.Add(name))
            {
                throw Malformed($"line {lineNumber} repeats a header name");
            }

            headers.Add(new KeyValuePair<string, string>(name, headerValue));
            if (headers.Count > MaxHeaders)
            {
                throw Malformed("it has more headers than prtool accepts");
            }
        }

        return headers.Count == 0 ? null : new GatewayCredentials([.. headers]);
    }

    /// <summary>Adds the headers to one outbound request. Only <see cref="GatewayGuardHandler"/> calls this.</summary>
    internal void ApplyTo(HttpRequestHeaders headers)
    {
        foreach (KeyValuePair<string, string> header in _headers)
        {
            headers.Remove(header.Key);
            if (!headers.TryAddWithoutValidation(header.Key, header.Value))
            {
                // Cannot happen for a parsed token name that is not a content header; fail closed anyway.
                throw new LlmException(LlmFailureKind.MalformedEnvironment, $"error: {LlmEnvironment.CustomHeadersVariable} holds a header prtool cannot send.");
            }
        }
    }

    public override string ToString() => nameof(GatewayCredentials);

    private static LlmException Malformed(string problem) =>
        new(LlmFailureKind.MalformedEnvironment, $"error: {LlmEnvironment.CustomHeadersVariable} is malformed: {problem}. Use one 'Name: Value' header per line; prtool never prints the content.");

    /// <summary>RFC 9110 token: one or more tchar.</summary>
    private static bool IsToken(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        foreach (char c in name)
        {
            bool tchar = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9')
                || "!#$%&'*+-.^_`|~".Contains(c, StringComparison.Ordinal);
            if (!tchar)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Visible ASCII, space and tab only (no CR, LF, NUL, other controls or non-ASCII).</summary>
    private static bool IsFieldValue(string value)
    {
        foreach (char c in value)
        {
            if (c != '\t' && (c < 0x20 || c > 0x7E))
            {
                return false;
            }
        }

        return true;
    }
}
