using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.GitHub;

/// <summary>
/// Redacts gh stderr before it reaches a message, an exception or a log (M0-plan WI-05 (b)).
/// The WI-R1 redactor replaces <see cref="InterimStderrRedactor"/> once it lands.
/// </summary>
public interface IGhStderrRedactor
{
    string Redact(string stderr);
}

/// <summary>
/// Stand-in until the WI-R1 redactor lands. It over-redacts on purpose, and fails closed: if
/// anything goes wrong, the whole text is withheld.
/// <list type="bullet">
/// <item>GitHub token prefixes (<c>ghp_</c>, <c>gho_</c>, <c>ghu_</c>, <c>ghs_</c>, <c>ghr_</c>, <c>github_pat_</c>).</item>
/// <item>Any token-shaped word: 20 or more characters from the token alphabet that mixes letters and digits.</item>
/// <item><c>Authorization</c>/<c>Bearer</c>/<c>token</c> values.</item>
/// </list>
/// Control characters are removed and the result is cut to one bounded line.
/// </summary>
public sealed partial class InterimStderrRedactor : IGhStderrRedactor
{
    public const string Withheld = "[stderr withheld]";
    public const string Placeholder = "[REDACTED]";
    private const int MaxLength = 300;

    public string Redact(string stderr)
    {
        try
        {
            if (string.IsNullOrEmpty(stderr))
            {
                return string.Empty;
            }

            string text = GitHubTokenPattern().Replace(stderr, Placeholder);
            text = CredentialValuePattern().Replace(text, m => m.Groups["label"].Value + Placeholder);
            text = TokenShapedPattern().Replace(text, m => LooksLikeSecret(m.Value) ? Placeholder : m.Value);
            return OneLine(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return Withheld;
        }
        catch (ArgumentException)
        {
            return Withheld;
        }
    }

    private static bool LooksLikeSecret(string word) =>
        word.Any(char.IsAsciiDigit) && word.Any(char.IsAsciiLetter);

    private static string OneLine(string text)
    {
        var builder = new StringBuilder(Math.Min(text.Length, MaxLength));
        bool space = false;
        foreach (char c in text)
        {
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                space = builder.Length > 0;
                continue;
            }

            if (space)
            {
                builder.Append(' ');
                space = false;
            }

            builder.Append(c);
            if (builder.Length >= MaxLength)
            {
                builder.Append("...");
                break;
            }
        }

        return builder.ToString();
    }

    [GeneratedRegex(@"(?:gh[pousr]_|github_pat_)[A-Za-z0-9_]+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex GitHubTokenPattern();

    [GeneratedRegex(
        @"(?<label>(?:authorization|bearer|token|password|secret)\s*[:=]?\s*)(?:bearer\s+|token\s+)?[^\s""']+",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex CredentialValuePattern();

    [GeneratedRegex(@"[A-Za-z0-9_\-+/=.]{20,}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex TokenShapedPattern();
}
