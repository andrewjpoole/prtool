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

/// <summary>A single-line detector (redaction-spec §3.2). The listed order is the merge tie-break order.</summary>
internal sealed record LineDetector(
    string Id,
    string Category,
    Regex Pattern,
    int Group,
    Func<string, Severity> SeverityFor,
    Regex? LineFilter = null,
    bool SkipInIntegrityContext = false);

internal static class Detectors
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Regex CertificateCriticalContext = Rx(@"pfx|p12|pkcs12|privatekey|private_key", ignoreCase: true);

    /// <summary>§3.2, in table order.</summary>
    public static IReadOnlyList<LineDetector> Section32 { get; } =
    [
        Whole("tok.jwt", RedactionCategories.Jwt, Severity.High, @"eyJ[A-Za-z0-9_-]{10,}\.eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]*"),
        Whole("tok.github", RedactionCategories.GitHubToken, Severity.Critical, @"\b(gh[pousr]_[A-Za-z0-9]{36,255}|github_pat_[A-Za-z0-9_]{22,255})\b"),
        Whole("tok.llm", RedactionCategories.LlmApiKey, Severity.Critical, @"\bsk-[A-Za-z0-9_-]{20,}"),
        Whole("tok.aws", RedactionCategories.AwsAccessKey, Severity.Critical, @"\b(AKIA|ASIA)[0-9A-Z]{16}\b"),
        Whole("tok.whsec", RedactionCategories.WebhookSecret, Severity.Critical, @"\bwhsec_[A-Za-z0-9+/=]{16,}"),
        Group("tok.azure-client-secret", RedactionCategories.AzureClientSecret, Severity.Critical,
            @"(^|[^A-Za-z0-9_~.-])([A-Za-z0-9_~.]{3}[0-9]Q~[A-Za-z0-9_~.-]{31,34})($|[^A-Za-z0-9_~.-])", 2),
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
        new LineDetector("tok.cert-context", RedactionCategories.CertificateBlob, Rx(@"[A-Za-z0-9+/]{200,}={0,2}"), 0, CertificateSeverity,
            LineFilter: Rx(@"pfx|p12|pkcs12|cert|certificate|privatekey|rawdata", ignoreCase: true)),
    ];

    private static Severity CertificateSeverity(string line) =>
        CertificateCriticalContext.IsMatch(line) ? Severity.Critical : Severity.Info;

    private static LineDetector Whole(string id, string category, Severity severity, string pattern) =>
        new(id, category, Rx(pattern), 0, _ => severity);

    private static LineDetector Group(string id, string category, Severity severity, string pattern, int group, bool ignoreCase = false) =>
        new(id, category, Rx(pattern, ignoreCase), group, _ => severity);

    private static Regex Rx(string pattern, bool ignoreCase = false) =>
        new(pattern, ignoreCase ? Options | RegexOptions.IgnoreCase : Options, RedactionPolicy.RegexTimeout);
}
