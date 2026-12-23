using System.Buffers;
using System.Collections.Frozen;
using System.Text;
using System.Text.RegularExpressions;

namespace PrTooling.Redaction;

/// <summary>§3.3 connection strings: the line gate and the category, severity and detector id per key.</summary>
internal static class ConnectionStrings
{
    private static readonly Regex LineKey = Detectors.Rx(@"\b(Endpoint|AccountName|AccountEndpoint|DefaultEndpointsProtocol|Server|Data Source|Host)\s*=", ignoreCase: true);
    private static readonly Regex ServiceBus = Detectors.Rx(@"sb://|SharedAccessKeyName", ignoreCase: true);
    private static readonly Regex Cosmos = Detectors.Rx(@"\bAccountEndpoint\s*=", ignoreCase: true);
    private static readonly Regex Storage = Detectors.Rx(@"\b(AccountName|DefaultEndpointsProtocol)\s*=", ignoreCase: true);
    private static readonly Regex Database = Detectors.Rx(@"\b(Server|Data Source|Host)\s*=", ignoreCase: true);

    /// <summary>The line names a connection-string endpoint key and contains <c>;</c>.</summary>
    public static bool IsConnectionStringLine(string line) => line.Contains(';', StringComparison.Ordinal) && LineKey.IsMatch(line);

    public static Candidate? Classify(string text, string lineContext, Match match, Candidate candidate)
    {
        string key = match.Groups[1].Value.ToUpperInvariant();
        bool appConfig = lineContext.Contains(".azconfig.io", StringComparison.OrdinalIgnoreCase);

        // The key Id is redacted only on App Configuration lines.
        if (key == "ID" && !appConfig)
        {
            return null;
        }

        string detectorId = key switch
        {
            "ACCOUNTKEY" => RedactionDetectorIds.ConnectionStringAccountKey,
            "SHAREDACCESSKEY" => RedactionDetectorIds.ConnectionStringSharedAccessKey,
            "SHAREDACCESSSIGNATURE" => RedactionDetectorIds.ConnectionStringSharedAccessSignature,
            "SECRET" => RedactionDetectorIds.ConnectionStringSecret,
            "PASSWORD" => RedactionDetectorIds.ConnectionStringPassword,
            "PWD" => RedactionDetectorIds.ConnectionStringPwd,
            "ACCESSKEY" => RedactionDetectorIds.ConnectionStringAccessKey,
            "CLIENTSECRET" => RedactionDetectorIds.ConnectionStringClientSecret,
            "ID" => RedactionDetectorIds.ConnectionStringId,
            _ => throw new InvalidOperationException("Unknown connection-string key."),
        };

        // Category by line context, first match wins (§3.3 table).
        (string category, Severity severity) =
            appConfig ? (RedactionCategories.AzureAppConfigConnectionString, key == "ID" ? Severity.Low : Severity.Critical)
            : ServiceBus.IsMatch(lineContext) ? (RedactionCategories.AzureServiceBusConnectionString, Severity.Critical)
            : Cosmos.IsMatch(lineContext) ? (RedactionCategories.AzureCosmosKey, Severity.Critical)
            : Storage.IsMatch(lineContext) ? (RedactionCategories.AzureStorageConnectionString, Severity.Critical)
            : Database.IsMatch(lineContext) ? (RedactionCategories.DbPassword, Severity.Critical)
            : (RedactionCategories.ConnectionStringSecret, Severity.High);

        return candidate with { Category = category, Severity = severity, DetectorId = detectorId };
    }
}

/// <summary>§3.4 keyword-assignment guards.</summary>
internal static class KeywordAssignments
{
    private const int QuoteGroup = 2;
    private const int MinUnquotedLength = 8;
    private const double MinUnquotedEntropy = 3.0;

    // WI-R2 (Faramir R2): the whole value must be code-shaped: an identifier or member access, optionally
    // followed by one call or index opener and an identifier argument.
    private static readonly Regex CodeShaped = Detectors.Rx(@"^[A-Za-z_@$][A-Za-z0-9_.]*([(\[][A-Za-z0-9_.]*\]?)?$");

    public static Candidate? Guard(string text, string lineContext, Match match, Candidate candidate)
    {
        // Quoted: the pattern already requires 6+ characters; the §3.7 value allowlists run later.
        if (match.Groups[QuoteGroup].Success)
        {
            return candidate;
        }

        ReadOnlySpan<char> value = text.AsSpan(candidate.Start, candidate.Length);
        if (value.Length < MinUnquotedLength)
        {
            return null;
        }

        // Code, not a value, only when the value has no digit AND the whole value is code-shaped
        // (`configuration`, `options.ClientSecret`, `configuration[`, `GetSecret(`, `config[key]`). Any digit,
        // or any text after the call or index form, makes it a value (fail closed): `API_KEY=Kq7Wm2xP`,
        // `DB_PASSWORD=Summer[2024]!` and `password=abc(Xy7kQ9zP` are redacted.
        if (!value.ContainsAnyInRange('0', '9') && CodeShaped.IsMatch(value))
        {
            return null;
        }

        return Entropy.Shannon(value) >= MinUnquotedEntropy ? candidate : null;
    }
}

/// <summary>§3.5 high-entropy literals.</summary>
internal static class Entropy
{
    private const int MinBase64Length = 32;
    private const double MinBase64Entropy = 4.0;
    private const int MinHexLength = 40;
    private const double MinHexEntropy = 3.0;

    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    private static readonly Regex HashContext = Detectors.Rx("sha|commit|hash|digest|etag|checksum", ignoreCase: true);

    /// <summary>Shannon entropy in bits per character.</summary>
    public static double Shannon(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return 0;
        }

        var counts = new Dictionary<char, int>();
        foreach (char c in value)
        {
            counts[c] = counts.GetValueOrDefault(c) + 1;
        }

        double entropy = 0;
        foreach (int count in counts.Values)
        {
            double p = (double)count / value.Length;
            entropy -= p * Math.Log2(p);
        }

        return entropy;
    }

    public static Candidate? Literal(string text, string lineContext, Match match, Candidate candidate)
    {
        ReadOnlySpan<char> value = text.AsSpan(candidate.Start, candidate.Length);
        bool hex = !value.ContainsAnyExcept(HexDigits);

        // A pure 40- or 64-character hex string on a hash-context line is a commit id or digest.
        if (hex && value.Length is 40 or 64 && HashContext.IsMatch(lineContext))
        {
            return null;
        }

        double entropy = Shannon(value);
        bool base64Rule = value.Length >= MinBase64Length && entropy >= MinBase64Entropy;
        bool hexRule = hex && value.Length >= MinHexLength && entropy >= MinHexEntropy;
        return base64Rule || hexRule ? candidate : null;
    }
}

/// <summary>§3.6 personal data: EMAIL, PHONE_UK and NI_NUMBER allowlists and checks.</summary>
internal static class PersonalData
{
    private static readonly FrozenSet<string> AllowedDomains =
        new[] { "example.com", "example.org", "example.net" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] AllowedDomainSuffixes = [".example", ".test", ".invalid", ".localhost"];

    private static readonly FrozenSet<string> AllowedAddresses =
        new[] { "git@github.com", "git@ssh.dev.azure.com" }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Prefixes HMRC never issues (§3.6).</summary>
    internal static FrozenSet<string> RejectedNiPrefixes { get; } =
        new[] { "BG", "GB", "NK", "KN", "NT", "TN", "ZZ" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The HMRC example prefix (§3.6).</summary>
    internal const string ExampleNiPrefix = "QQ";

    public static Candidate? Email(string text, string lineContext, Match match, Candidate candidate)
    {
        string address = text.Substring(candidate.Start, candidate.Length);
        if (AllowedAddresses.Contains(address))
        {
            return null;
        }

        string domain = address[(address.LastIndexOf('@') + 1)..];
        if (AllowedDomains.Contains(domain))
        {
            return null;
        }

        foreach (string suffix in AllowedDomainSuffixes)
        {
            if (domain.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return candidate;
    }

    /// <summary>Drops the Ofcom drama range 07700 900000 to 07700 900999 (and its +44 form).</summary>
    public static Candidate? Phone(string text, string lineContext, Match match, Candidate candidate)
    {
        string digits = Digits(text.AsSpan(candidate.Start, candidate.Length));
        string national = digits.StartsWith("44", StringComparison.Ordinal) ? "0" + digits[2..] : digits;
        return national.Length == 11 && national.StartsWith("07700900", StringComparison.Ordinal) ? null : candidate;
    }

    public static Candidate? NiNumber(string text, string lineContext, Match match, Candidate candidate)
    {
        string prefix = text.Substring(candidate.Start, 2);

        // The QQ example prefix cannot match the first-letter class (Q is not issued); the check keeps
        // the allowlist explicit should the class ever widen.
        return RejectedNiPrefixes.Contains(prefix) || prefix == ExampleNiPrefix ? null : candidate;
    }

    internal static string Digits(ReadOnlySpan<char> value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            if (char.IsAsciiDigit(c))
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}

/// <summary>§3.6 financial data: IBAN mod-97 and card PAN Luhn checks.</summary>
internal static class FinancialData
{
    private const int MinIbanLength = 15;
    private const int MaxIbanLength = 34;
    private const int MinPanDigits = 13;
    private const int MaxPanDigits = 19;

    // Published examples and test numbers, built by concatenation so no source line is PAN- or IBAN-shaped.
    private static readonly FrozenSet<string> AllowedIbans =
        new[] { "GB82" + "WEST" + "1234" + "5698" + "7654" + "32" }.ToFrozenSet(StringComparer.Ordinal);

    internal static FrozenSet<string> AllowedPans { get; } = new[]
    {
        "4111" + "1111" + "1111" + "1111",
        "4242" + "4242" + "4242" + "4242",
        "5555" + "5555" + "5555" + "4444",
        "3782" + "8224" + "6310" + "005",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>IBAN parts: space-separated; ISO 13616 shape and mod-97, minus the published example.</summary>
    internal static SeparatedParts IbanParts { get; } = new(SearchValues.Create(" "), static compact =>
        compact.Length is >= MinIbanLength and <= MaxIbanLength
        && char.IsAsciiLetterUpper(compact[0]) && char.IsAsciiLetterUpper(compact[1])
        && char.IsAsciiDigit(compact[2]) && char.IsAsciiDigit(compact[3])
        && !AllowedIbans.Contains(compact)
        && IsMod97Valid(compact));

    /// <summary>Card PAN parts: space- or dash-separated digit runs of 13 to 19 digits starting 2 to 6 that pass Luhn.</summary>
    internal static SeparatedParts PanParts { get; } = new(SearchValues.Create(" -"), static digits =>
        digits.Length is >= MinPanDigits and <= MaxPanDigits
        && digits[0] is >= '2' and <= '6'
        && !AllowedPans.Contains(digits)
        && IsLuhnValid(digits));

    /// <summary>ISO 13616: move the first four characters to the end, map letters to 10..35, mod 97 == 1.</summary>
    internal static bool IsMod97Valid(string iban)
    {
        int remainder = 0;
        for (int i = 0; i < iban.Length; i++)
        {
            char c = iban[(i + 4) % iban.Length];
            if (char.IsAsciiDigit(c))
            {
                remainder = ((remainder * 10) + (c - '0')) % 97;
            }
            else if (char.IsAsciiLetterUpper(c))
            {
                remainder = ((remainder * 100) + (c - 'A' + 10)) % 97;
            }
            else
            {
                return false;
            }
        }

        return remainder == 1;
    }

    internal static bool IsLuhnValid(string digits)
    {
        int sum = 0;
        bool doubleIt = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (doubleIt)
            {
                d *= 2;
                if (d > 9)
                {
                    d -= 9;
                }
            }

            sum += d;
            doubleIt = !doubleIt;
        }

        return sum % 10 == 0;
    }

    /// <summary>
    /// Every disjoint part of the match that starts and ends at a separator boundary and whose compact form
    /// (separators removed) passes, longest first (ties: leftmost first). A neighbouring word or digit group
    /// swallowed by the greedy pattern cannot hide a valid number, and two numbers in one match are both
    /// found (§3.6 window coverage, fail closed).
    /// </summary>
    internal static List<Candidate> PassingParts(string text, Candidate candidate, SeparatedParts rule)
    {
        ReadOnlySpan<char> value = text.AsSpan(candidate.Start, candidate.Length);
        var starts = new List<int> { 0 };
        var ends = new List<int>();
        for (int i = 0; i < value.Length; i++)
        {
            if (rule.Separators.Contains(value[i]))
            {
                ends.Add(i);
                starts.Add(i + 1);
            }
        }

        ends.Add(value.Length);

        var parts = new List<(int Start, int End)>();
        foreach (int s in starts)
        {
            foreach (int e in ends)
            {
                if (e > s)
                {
                    parts.Add((s, e));
                }
            }
        }

        parts.Sort(static (a, b) => a.End - a.Start != b.End - b.Start ? (b.End - b.Start).CompareTo(a.End - a.Start) : a.Start.CompareTo(b.Start));
        var kept = new List<Candidate>();
        var taken = new List<(int Start, int End)>();
        foreach ((int s, int e) in parts)
        {
            if (taken.Exists(t => s < t.End && t.Start < e))
            {
                continue;
            }

            ReadOnlySpan<char> part = value[s..e];
            var compact = new StringBuilder(part.Length);
            foreach (char c in part)
            {
                if (!rule.Separators.Contains(c))
                {
                    compact.Append(c);
                }
            }

            if (rule.Passes(compact.ToString()))
            {
                taken.Add((s, e));
                kept.Add(candidate with { Start = candidate.Start + s, Length = e - s });
            }
        }

        return kept;
    }
}

/// <summary>The separators and the check for a §3.6 separator-bounded number (IBAN, CARD_PAN).</summary>
internal sealed record SeparatedParts(SearchValues<char> Separators, Func<string, bool> Passes);

/// <summary>§3.6 AZURE_ID allowlist.</summary>
internal static class Identifiers
{
    /// <summary>Drops the all-zero GUID and GUIDs made of one repeated hex digit.</summary>
    public static Candidate? AzureId(string text, string lineContext, Match match, Candidate candidate)
    {
        string hex = text.Substring(candidate.Start, candidate.Length).Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        return hex.AsSpan().ContainsAnyExcept(hex[0]) ? candidate : null;
    }
}

/// <summary>§3.6 PUBLIC_IP: IPv4 outside private, loopback, link-local and documentation ranges.</summary>
internal static class Network
{
    public static Candidate? PublicIp(string text, string lineContext, Match match, Candidate candidate)
    {
        string[] parts = text.Substring(candidate.Start, candidate.Length).Split('.');
        var octets = new int[4];
        for (int i = 0; i < 4; i++)
        {
            octets[i] = int.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
            if (octets[i] > 255)
            {
                return null;
            }
        }

        return IsNonPublic(octets[0], octets[1], octets[2]) ? null : candidate;
    }

    internal static bool IsNonPublic(int a, int b, int c) =>
        a == 10                                   // 10.0.0.0/8 private
        || (a == 172 && b is >= 16 and <= 31)     // 172.16.0.0/12 private
        || (a == 192 && b == 168)                 // 192.168.0.0/16 private
        || a == 127                               // 127.0.0.0/8 loopback
        || (a == 169 && b == 254)                 // 169.254.0.0/16 link-local
        || (a == 192 && b == 0 && c == 2)         // 192.0.2.0/24 documentation
        || (a == 198 && b == 51 && c == 100)      // 198.51.100.0/24 documentation
        || (a == 203 && b == 0 && c == 113);      // 203.0.113.0/24 documentation
}
