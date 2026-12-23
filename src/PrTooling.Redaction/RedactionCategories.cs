namespace PrTooling.Redaction;

/// <summary>
/// Category names used in placeholders and records (redaction-spec §2, §3). Upper snake case,
/// <c>[A-Z0-9_]+</c>. Every constant must also be in <see cref="All"/> (a test fails if one is missing).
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

    // §3.3 connection strings (value-group; category by line context).
    public const string AzureAppConfigConnectionString = "AZURE_APPCONFIG_CONNSTR";
    public const string AzureServiceBusConnectionString = "AZURE_SB_CONNSTR";
    public const string AzureCosmosKey = "AZURE_COSMOS_KEY";
    public const string AzureStorageConnectionString = "AZURE_STORAGE_CONNSTR";
    public const string DbPassword = "DB_PASSWORD";
    public const string ConnectionStringSecret = "CONNSTR_SECRET";

    // §3.4 keyword assignments.
    public const string GenericSecret = "GENERIC_SECRET";

    // §3.5 high-entropy literals.
    public const string HighEntropy = "HIGH_ENTROPY";

    // §3.6 personal, financial and identifier data.
    public const string Email = "EMAIL";
    public const string PhoneUk = "PHONE_UK";
    public const string UkSortCode = "UK_SORT_CODE";
    public const string UkAccountNumber = "UK_ACCOUNT_NUMBER";
    public const string Iban = "IBAN";
    public const string CardPan = "CARD_PAN";
    public const string NiNumber = "NI_NUMBER";
    public const string AzureId = "AZURE_ID";
    public const string CustomTerm = "CUSTOM_TERM";

    /// <summary>A public IPv4 address: recorded as INFO and not redacted in v1 (§3.6).</summary>
    public const string PublicIp = "PUBLIC_IP";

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
        AzureSas, AzureFunctionKey, AuthHeader, UrlCredentials, CertificateBlob,
        AzureAppConfigConnectionString, AzureServiceBusConnectionString, AzureCosmosKey, AzureStorageConnectionString,
        DbPassword, ConnectionStringSecret, GenericSecret, HighEntropy,
        Email, PhoneUk, UkSortCode, UkAccountNumber, Iban, CardPan, NiNumber, AzureId, CustomTerm, PublicIp,
        Unscannable, ExcludedFile, KnownPublic,
    ];
}
