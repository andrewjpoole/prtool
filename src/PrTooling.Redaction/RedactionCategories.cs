namespace PrTooling.Redaction;

/// <summary>
/// Category names used in placeholders and records (redaction-spec §2, §3). Upper snake case,
/// <c>[A-Z0-9_]+</c>. WI-R2 adds the §3.3 to §3.6 categories: add each one to <see cref="All"/> too
/// (a test fails if a constant is missing from it).
/// </summary>
public static class RedactionCategories
{
    public const string PrivateKey = "PRIVATE_KEY";
    public const string Jwt = "JWT";
    public const string GitHubToken = "GITHUB_TOKEN";
    public const string LlmApiKey = "LLM_API_KEY";
    public const string AwsAccessKey = "AWS_ACCESS_KEY";
    public const string WebhookSecret = "WEBHOOK_SECRET";
    public const string AzureClientSecret = "AZURE_CLIENT_SECRET";
    public const string AzureStorageKey = "AZURE_STORAGE_KEY";
    public const string AzureSas = "AZURE_SAS";
    public const string AzureFunctionKey = "AZURE_FUNCTION_KEY";
    public const string AuthHeader = "AUTH_HEADER";
    public const string UrlCredentials = "URL_CREDENTIALS";
    public const string CertificateBlob = "CERTIFICATE_BLOB";

    /// <summary>A line over the length cap, or a regex timeout (§2, §3.9).</summary>
    public const string Unscannable = "UNSCANNABLE";

    /// <summary>A hunk body line of an excluded key-material file (§3.8).</summary>
    public const string ExcludedFile = "EXCLUDED_FILE";

    /// <summary>A known public emulator value: recorded as INFO and not redacted (§3.7).</summary>
    public const string KnownPublic = "KNOWN_PUBLIC";

    /// <summary>
    /// The closed set of categories (§2: "one of the categories in §3"). Only text whose category is
    /// in this set is recognised as a placeholder, so the category field cannot hide a value.
    /// </summary>
    internal static IReadOnlyList<string> All { get; } =
    [
        PrivateKey, Jwt, GitHubToken, LlmApiKey, AwsAccessKey, WebhookSecret, AzureClientSecret, AzureStorageKey,
        AzureSas, AzureFunctionKey, AuthHeader, UrlCredentials, CertificateBlob, Unscannable, ExcludedFile, KnownPublic,
    ];
}
