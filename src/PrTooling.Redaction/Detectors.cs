using System.Text.RegularExpressions;

namespace PrTooling.Redaction;

/// <summary>§3.1 private-key markers.</summary>
internal static class PrivateKeyMarkers
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    // Built by concatenation so that no source line looks like a key header to secret scanners.
    private const string Dashes = "-----";

    public static readonly Regex Begin = new(Dashes + "BEGIN[A-Z0-9 ]*PRIVATE KEY( BLOCK)?" + Dashes, Options, RedactionPolicy.RegexTimeout);

    public static readonly Regex End = new(Dashes + "END[A-Z0-9 ]*PRIVATE KEY( BLOCK)?" + Dashes, Options, RedactionPolicy.RegexTimeout);

    public const string PuttyHeader = "PuTTY-User-Key-File-";

    public const string PuttyMacLine = "Private-MAC:";

    public static bool ContainsBegin(string text) => Begin.IsMatch(text);
}

/// <summary>A detected span before the §3.7 allowlists and the §4 merge.</summary>
internal readonly record struct Candidate(int Start, int Length, string Category, Severity Severity, string DetectorId);

/// <summary>
/// Validates (and may narrow or reclassify) one regex match. Returns null to drop it.
/// <paramref name="text"/> is the text the pattern ran over; <paramref name="lineContext"/> is the
/// line with existing placeholders blanked.
/// </summary>
internal delegate Candidate? Refiner(string text, string lineContext, Match match, Candidate candidate);

/// <summary>
/// A single-line detector (redaction-spec §3.2 to §3.6). The listed order is the merge tie-break order.
/// </summary>
internal sealed record LineDetector(string Id, string Category, Regex? Pattern, int Group, Func<string, Severity> SeverityFor)
{
    /// <summary>
    /// <c>CUSTOM_TERM</c> only: a literal multi-term matcher used in place of <see cref="Pattern"/>, which is
    /// then null (a single alternation regex cannot hold a 10,000-term list; §3.6 capacity).
    /// </summary>
    public CustomTermMatcher? Terms { get; init; }

    /// <summary>
    /// IBAN and CARD_PAN (§3.6 window coverage): every disjoint separator-bounded part of a match that passes
    /// is a span, and scanning resumes after the first separator in the match instead of at its end.
    /// </summary>
    public SeparatedParts? Parts { get; init; }

    /// <summary>The detector runs only on lines (placeholders blanked) for which this returns true.</summary>
    public Func<string, bool>? LineGate { get; init; }

    /// <summary>Skipped in lockfiles and on integrity-hash lines (§3.7).</summary>
    public bool SkipInIntegrityContext { get; init; }

    /// <summary>Skipped on strong-name <c>PublicKey=</c> lines (§3.7).</summary>
    public bool SkipOnPublicKeyLine { get; init; }

    /// <summary>
    /// Match against the line with existing placeholders blanked (§3.3 to §3.6), so placeholder text
    /// (for example the category name <c>GENERIC_SECRET</c>) can never act as a key, value or delimiter.
    /// </summary>
    public bool MatchMasked { get; init; }

    /// <summary>Recorded but never redacted (PUBLIC_IP, §3.6). Not subject to the value allowlists.</summary>
    public bool FlagOnly { get; init; }

    /// <summary>
    /// Emits a span only so the §3.7 known-public set can be checked against it: a known-public value is
    /// recorded as INFO <c>KNOWN_PUBLIC</c>; anything else is dropped (neither redacted nor recorded).
    /// </summary>
    public bool KnownPublicProbe { get; init; }

    public Refiner? Refine { get; init; }
}

internal static class Detectors
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Regex CertificateCriticalContext = Rx(@"pfx|p12|pkcs12|privatekey|private_key", ignoreCase: true);

    /// <summary>§3.2, in table order.</summary>
    public static IReadOnlyList<LineDetector> Section32 { get; } =
    [
        Whole("tok.jwt", RedactionCategories.Jwt, Severity.High, @"eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]*"),

        // A13: no left word boundary on the distinctive prefixes, so "<digits>ghp_..." is detected (as gitleaks does).
        // WI-R2 (Faramir R1): no upper bound and no right \b (.NET \b is Unicode, so "ghp_...é" was missed);
        // a token glued to a longer run is redacted whole (fail closed).
        Whole("tok.github", RedactionCategories.GitHubToken, Severity.Critical, @"gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{22,}"),

        // A13: the left boundary is "not a letter", so a digit or '_' before the prefix no longer hides it.
        Group("tok.llm", RedactionCategories.LlmApiKey, Severity.Critical, @"(^|[^A-Za-z])(sk-[A-Za-z0-9_-]{20,})", 2),
        // WI-R2 (Faramir R1): an ASCII right boundary, so a following non-ASCII letter does not hide the key.
        Group("tok.aws", RedactionCategories.AwsAccessKey, Severity.Critical, @"(^|[^A-Za-z])((AKIA|ASIA)[0-9A-Z]{16})($|[^A-Za-z0-9])", 2),
        Whole("tok.whsec", RedactionCategories.WebhookSecret, Severity.Critical, @"whsec_[A-Za-z0-9+/=]{16,}"),
        // WI-R2 (Faramir R1): no boundary groups and no upper bound. The bounded form missed a secret followed
        // by '.', '-' or '~' (a sentence-ending full stop) or preceded by '_', '-' or '.'.
        Whole("tok.azure-client-secret", RedactionCategories.AzureClientSecret, Severity.Critical, @"[A-Za-z0-9_~.]{3}[0-9]Q~[A-Za-z0-9_~.-]{31,}"),
        Group("tok.azure-storage-key", RedactionCategories.AzureStorageKey, Severity.Critical,
            @"(^|[^A-Za-z0-9+/])([A-Za-z0-9+/]{86}==)", 2) with { SkipInIntegrityContext = true },
        Group("tok.azure-sas", RedactionCategories.AzureSas, Severity.Critical, @"[?&]sig=([A-Za-z0-9%+/=_-]{16,})", 1, ignoreCase: true),
        Group("tok.azure-function-code", RedactionCategories.AzureFunctionKey, Severity.High, @"[?&]code=([A-Za-z0-9_%=-]{20,})", 1, ignoreCase: true),
        Group("tok.azure-function-header", RedactionCategories.AzureFunctionKey, Severity.High,
            @"x-functions-key[""']?\s*[:=,]\s*[""']?([A-Za-z0-9_=-]{20,})", 1, ignoreCase: true),
        Group("tok.auth-header", RedactionCategories.AuthHeader, Severity.High,
            @"\b(bearer|basic|sharedaccesssignature)\s+([A-Za-z0-9._~+/%=-]{16,})", 2, ignoreCase: true),
        Group("tok.url-credentials", RedactionCategories.UrlCredentials, Severity.High,
            @"\b[a-z][a-z0-9+.-]{1,20}://([^/\s:@""']+):([^/\s@""']+)@", 2),
        new LineDetector("tok.cert-der", RedactionCategories.CertificateBlob, Rx(@"\bMII[A-Za-z0-9+/]{200,}={0,2}"), 0, CertificateSeverity),
        new LineDetector("tok.cert-context", RedactionCategories.CertificateBlob, Rx(@"[A-Za-z0-9+/]{200,}={0,2}"), 0, CertificateSeverity)
        {
            LineGate = Rx(@"pfx|p12|pkcs12|cert|certificate|privatekey|rawdata", ignoreCase: true).IsMatch,
        },
    ];

    /// <summary>§3.3 to §3.6, in spec order (after §3.2). <c>CUSTOM_TERM</c> is added per redactor.</summary>
    public static IReadOnlyList<LineDetector> Section33To36 { get; } =
    [
        // §3.3 connection strings.
        Masked(new LineDetector(RedactionDetectorIds.ConnectionStringAccountKey, RedactionCategories.ConnectionStringSecret,
            Rx(@"\b(AccountKey|SharedAccessKey|SharedAccessSignature|Secret|Password|Pwd|AccessKey|ClientSecret|Id)\s*=\s*([^;""'\s]+)", ignoreCase: true),
            2, _ => Severity.High)
        {
            LineGate = ConnectionStrings.IsConnectionStringLine,
            Refine = ConnectionStrings.Classify,
        }),
        Masked(new LineDetector(RedactionDetectorIds.ConnectionStringDevStoreAccount, RedactionCategories.AzureStorageConnectionString,
            Rx(@"\bAccountName\s*=\s*([^;""'\s]+)", ignoreCase: true), 1, _ => Severity.Info)
        {
            KnownPublicProbe = true,
        }),
        Masked(new LineDetector(RedactionDetectorIds.ConnectionStringDevStoreShortcut, RedactionCategories.AzureStorageConnectionString,
            Rx(@"\bUseDevelopmentStorage\s*=\s*[^;""'\s]+", ignoreCase: true), 0, _ => Severity.Info)
        {
            KnownPublicProbe = true,
        }),

        // §3.4 keyword assignments. Groups: 1 key, 2 opening quote, 3 value.
        Masked(new LineDetector(RedactionDetectorIds.KeywordAssignment, RedactionCategories.GenericSecret,
            Rx(@"([A-Za-z0-9_.-]*(?:secret|passw(?:or)?d|pwd|token|api[_-]?key|access[_-]?key|private[_-]?key|client[_-]?secret|signing[_-]?key|hmac[_-]?key|credential|conn(?:ection)?[_-]?str(?:ing)?)[A-Za-z0-9_.-]*)[""']?\s*(?::=|=>|:|=)\s*(@?""|'|`)?([^""'`\s;,)]{6,})", ignoreCase: true),
            3, _ => Severity.High)
        {
            Refine = KeywordAssignments.Guard,
        }),

        // §3.5 high-entropy quoted literals ("...", @"...", """...""" and '...').
        Masked(new LineDetector(RedactionDetectorIds.HighEntropyLiteral, RedactionCategories.HighEntropy,
            Rx(@"""([A-Za-z0-9+/=_-]{32,})"""), 1, _ => Severity.Low)
        {
            SkipInIntegrityContext = true,
            SkipOnPublicKeyLine = true,
            Refine = Entropy.Literal,
        }),
        Masked(new LineDetector(RedactionDetectorIds.HighEntropyLiteral, RedactionCategories.HighEntropy,
            Rx(@"'([A-Za-z0-9+/=_-]{32,})'"), 1, _ => Severity.Low)
        {
            SkipInIntegrityContext = true,
            SkipOnPublicKeyLine = true,
            Refine = Entropy.Literal,
        }),

        // §3.6 personal, financial and identifier data.
        Masked(new LineDetector(RedactionDetectorIds.Email, RedactionCategories.Email,
            Rx(@"\b[A-Za-z0-9._%+-]{1,64}@[A-Za-z0-9.-]{1,253}\.[A-Za-z]{2,24}\b"), 0, _ => Severity.Medium)
        {
            Refine = PersonalData.Email,
        }),
        Masked(new LineDetector(RedactionDetectorIds.PhoneUkMobile, RedactionCategories.PhoneUk,
            Rx(@"(\+44 ?7[0-9]{3}|\b07[0-9]{3}) ?[0-9]{3} ?[0-9]{3}\b"), 0, _ => Severity.Medium)
        {
            Refine = PersonalData.Phone,
        }),
        Masked(new LineDetector(RedactionDetectorIds.PhoneUkGeographic, RedactionCategories.PhoneUk,
            Rx(@"\+44 ?[1-3][0-9 ]{8,12}[0-9]"), 0, _ => Severity.Medium)),
        Masked(new LineDetector(RedactionDetectorIds.UkSortCode, RedactionCategories.UkSortCode,
            Rx(@"\b[0-9]{2}-[0-9]{2}-[0-9]{2}\b"), 0, _ => Severity.Medium)
        {
            LineGate = Rx(@"sort.?code", ignoreCase: true).IsMatch,
        }),
        Masked(new LineDetector(RedactionDetectorIds.UkAccountNumber, RedactionCategories.UkAccountNumber,
            Rx(@"\b[0-9]{8}\b"), 0, _ => Severity.Medium)
        {
            LineGate = Rx(@"account.?(no|num|number)", ignoreCase: true).IsMatch,
        }),
        Masked(new LineDetector(RedactionDetectorIds.Iban, RedactionCategories.Iban,
            Rx(@"\b[A-Z]{2}[0-9]{2}( ?[A-Z0-9]{4}){3,7}( ?[A-Z0-9]{1,4})?\b"), 0, _ => Severity.Medium)
        {
            Parts = FinancialData.IbanParts,
        }),
        Masked(new LineDetector(RedactionDetectorIds.CardPan, RedactionCategories.CardPan,
            Rx(@"\b([0-9][ -]?){12,18}[0-9]\b"), 0, _ => Severity.Medium)
        {
            Parts = FinancialData.PanParts,
        }),
        Masked(new LineDetector(RedactionDetectorIds.NiNumber, RedactionCategories.NiNumber,
            Rx(@"\b[A-CEGHJ-PR-TW-Z][A-CEGHJ-NPR-TW-Z] ?[0-9]{2} ?[0-9]{2} ?[0-9]{2} ?[A-D]\b"), 0, _ => Severity.Medium)
        {
            Refine = PersonalData.NiNumber,
        }),
        Masked(new LineDetector(RedactionDetectorIds.AzureId, RedactionCategories.AzureId,
            Rx(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"), 0, _ => Severity.Low)
        {
            LineGate = Rx(@"(tenant|client|app(lication)?|subscription|object|principal|directory)[_ -]?id|instrumentationkey|azure_(tenant|client)_id", ignoreCase: true).IsMatch,
            Refine = Identifiers.AzureId,
        }),

        // CUSTOM_TERM goes here (see WithCustomTerms).
        Masked(new LineDetector(RedactionDetectorIds.PublicIp, RedactionCategories.PublicIp,
            Rx(@"\b[0-9]{1,3}(\.[0-9]{1,3}){3}\b"), 0, _ => Severity.Info)
        {
            LineGate = NotVersionLine,
            FlagOnly = true,
            Refine = Network.PublicIp,
        }),
    ];

    private static readonly Regex VersionLine = Rx("version", ignoreCase: true);

    /// <summary>
    /// The full run order for one redactor: §3.2, then §3.3 to §3.6 with <c>CUSTOM_TERM</c> (when any
    /// term is given) in its §3.6 table position, before <c>PUBLIC_IP</c>.
    /// </summary>
    public static IReadOnlyList<LineDetector> WithCustomTerms(IReadOnlyList<string> terms)
    {
        var all = new List<LineDetector>(Section32.Count + Section33To36.Count + 1);
        all.AddRange(Section32);
        all.AddRange(Section33To36);
        if (terms.Count > 0)
        {
            all.Insert(all.Count - 1, Masked(new LineDetector(RedactionDetectorIds.CustomTerm, RedactionCategories.CustomTerm,
                null, 0, _ => Severity.Medium)
            {
                Terms = CustomTermMatcher.Create(terms),
            }));
        }

        return all;
    }

    private static bool NotVersionLine(string line) => !VersionLine.IsMatch(line);

    private static LineDetector Masked(LineDetector detector) => detector with { MatchMasked = true };

    private static Severity CertificateSeverity(string line) =>
        CertificateCriticalContext.IsMatch(line) ? Severity.Critical : Severity.Info;

    private static LineDetector Whole(string id, string category, Severity severity, string pattern) =>
        new(id, category, Rx(pattern), 0, _ => severity);

    private static LineDetector Group(string id, string category, Severity severity, string pattern, int group, bool ignoreCase = false) =>
        new(id, category, Rx(pattern, ignoreCase), group, _ => severity);

    internal static Regex Rx(string pattern, bool ignoreCase = false) =>
        new(pattern, ignoreCase ? Options | RegexOptions.IgnoreCase : Options, RedactionPolicy.RegexTimeout);
}
