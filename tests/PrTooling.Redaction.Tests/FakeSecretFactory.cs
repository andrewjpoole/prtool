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

    public static string PemBegin(string kind = "") => Dashes + "BEGIN " + kind + "PRIVATE" + " KEY" + Dashes;

    public static string PemEnd(string kind = "") => Dashes + "END " + kind + "PRIVATE" + " KEY" + Dashes;

    private const string Dashes = "-----";
}
