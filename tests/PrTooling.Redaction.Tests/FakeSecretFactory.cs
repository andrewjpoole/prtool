using System.Text;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// Builds secret-shaped test values at runtime from a seeded generator (redaction-spec §8 "Rules for
/// test data"), so no source line looks like a real credential to gitleaks or other scanners. Never
/// produces repeated-character values: those are allowlisted placeholders (§3.7).
/// </summary>
internal sealed class FakeSecretFactory(int seed)
{
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Digits = "0123456789";
    private const string Alnum = Upper + Lower + Digits;
    private const string Base64Chars = Alnum + "+/";
    private const string Base64UrlChars = Alnum + "-_";

#pragma warning disable CA5394 // Deterministic test data, not security randomness.
    private readonly Random _random = new(seed);

    public string Chars(string alphabet, int length)
    {
        var builder = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            builder.Append(alphabet[_random.Next(alphabet.Length)]);
        }

        return builder.ToString();
    }
#pragma warning restore CA5394

    public string NextAlnum(int length) => Chars(Alnum, length);

    public string NextBase64(int length) => Chars(Base64Chars, length);

    public string NextUpperDigits(int length) => Chars(Upper + Digits, length);

    // Token prefixes are split so that no literal in this file forms a recognisable token start.
    public string GitHubToken(char kind = 'p') => "gh" + kind + "_" + NextAlnum(36);

    public string GitHubFineGrainedToken() => "github" + "_pat_" + NextAlnum(22) + "_" + NextAlnum(59);

    public string LlmKey(bool anthropic = false) => "sk" + "-" + (anthropic ? "ant-api03-" : string.Empty) + Chars(Base64UrlChars, 40);

    public string AwsAccessKey() => "AK" + "IA" + NextUpperDigits(16);

    public string WebhookSecret() => "wh" + "sec_" + NextBase64(32);

    public string Jwt() => "ey" + "J" + Chars(Base64UrlChars, 30) + ".ey" + "J" + Chars(Base64UrlChars, 40) + "." + Chars(Base64UrlChars, 43);

    /// <summary>Entra app secret shape: 3 chars, a digit, <c>Q~</c>, then 34 chars.</summary>
    public string EntraSecret() => NextAlnum(3) + Chars(Digits, 1) + "Q" + "~" + NextAlnum(34);

    /// <summary>64 random bytes in base64: the 88-character storage-key shape.</summary>
    public string StorageKeyShape() => NextBase64(86) + "==";

    public string SasSignature() => NextBase64(43) + "%3D";

    public string FunctionKey() => Chars(Base64UrlChars, 54) + "==";

    public string DerBase64(int length = 300) => "MI" + "I" + NextBase64(length);

    /// <summary>A PEM private key with <paramref name="bodyLines"/> body lines (total lines = body + 2).</summary>
    public string[] PemKey(int bodyLines, string kind = "RSA ")
    {
        var lines = new List<string> { Dashes + "BEGIN " + kind + "PRIVATE" + " KEY" + Dashes };
        for (int i = 0; i < bodyLines; i++)
        {
            lines.Add(NextBase64(64));
        }

        lines.Add(Dashes + "END " + kind + "PRIVATE" + " KEY" + Dashes);
        return [.. lines];
    }

    /// <summary>A random digit string whose last digit makes it pass Luhn. Never a published test PAN by construction of the seed.</summary>
    public string LuhnDigits(char first, int length)
    {
        string body = first + Chars(Digits, length - 2);
        for (char check = '0'; check <= '9'; check++)
        {
            if (LuhnSum(body + check) % 10 == 0)
            {
                return body + check;
            }
        }

        throw new InvalidOperationException("unreachable");
    }

    /// <summary>The same digits with the check digit changed, so Luhn fails.</summary>
    public static string BreakLuhn(string digits) =>
        digits[..^1] + (char)('0' + ((digits[^1] - '0' + 1) % 10));

    private static int LuhnSum(string digits)
    {
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 1)
            {
                d = d * 2 > 9 ? (d * 2) - 9 : d * 2;
            }

            sum += d;
        }

        return sum;
    }

    /// <summary>A compact IBAN with correct ISO 13616 check digits over a random upper-alnum BBAN.</summary>
    public string Iban(string country, int bbanLength, bool digitsOnly = false)
    {
        string bban = digitsOnly ? Chars(Digits, bbanLength) : Chars(Upper, 4) + Chars(Digits, bbanLength - 4);
        string check = (98 - Mod97(bban + country + "00")).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        return country + check + bban;
    }

    /// <summary>The same IBAN with its check digits changed, so mod-97 fails.</summary>
    public static string BreakIban(string iban)
    {
        int check = int.Parse(iban.AsSpan(2, 2), System.Globalization.CultureInfo.InvariantCulture);
        return iban[..2] + ((check % 97) + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture) + iban[4..];
    }

    /// <summary>Groups a compact value in fours, separated by <paramref name="separator"/>.</summary>
    public static string Grouped(string compact, char separator = ' ') =>
        string.Join(separator, compact.Chunk(4).Select(c => new string(c)));

    /// <summary>
    /// ISO 13616 check computed independently of the implementation (BigInteger over the rearranged
    /// digits), so test data never depends on the code under test.
    /// </summary>
    public static bool IsMod97Valid(string compact) => compact.Length > 4 && Mod97(compact[4..] + compact[..4]) == 1;

    /// <summary>
    /// Appends the two digits that make <c>head + body + dd</c> pass mod-97 (any four leading characters,
    /// so parts with a digit or letter in an unusual position can be built).
    /// </summary>
    public static string WithMod97Tail(string headAndBody)
    {
        for (int dd = 0; dd < 100; dd++)
        {
            string candidate = headAndBody + dd.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            if (IsMod97Valid(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("unreachable: 100 consecutive values cover every residue mod 97");
    }

    /// <summary>A Luhn check over any digit string (independent of the implementation).</summary>
    public static bool IsLuhnValid(string digits) => LuhnSum(digits) % 10 == 0;

    private static int Mod97(string value)
    {
        var digits = new StringBuilder();
        foreach (char c in value)
        {
            digits.Append(char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return (int)(System.Numerics.BigInteger.Parse(digits.ToString(), System.Globalization.CultureInfo.InvariantCulture) % 97);
    }

    public static string PemBegin(string kind = "") => Dashes + "BEGIN " + kind + "PRIVATE" + " KEY" + Dashes;

    public static string PemEnd(string kind = "") => Dashes + "END " + kind + "PRIVATE" + " KEY" + Dashes;

    private const string Dashes = "-----";
}
