namespace PrTooling.Redaction;

/// <summary>
/// Detector ids of the redaction-spec §3.3 to §3.6 detectors (WI-R2), as they appear in
/// <see cref="RedactionRecord.DetectorId"/> and in <c>security-findings.json</c> (§6). Every constant
/// is also in <see cref="All"/> (a test fails if one is missing). The §3.1/§3.2 detector ids are
/// WI-R1's and are not listed here.
/// </summary>
public static class RedactionDetectorIds
{
    // §3.3 connection strings: one id per sensitive key.
    public const string ConnectionStringAccountKey = "cs.accountkey";
    public const string ConnectionStringSharedAccessKey = "cs.sharedaccesskey";
    public const string ConnectionStringSharedAccessSignature = "cs.sharedaccesssignature";
    public const string ConnectionStringSecret = "cs.secret";
    public const string ConnectionStringPassword = "cs.password";
    public const string ConnectionStringPwd = "cs.pwd";
    public const string ConnectionStringAccessKey = "cs.accesskey";
    public const string ConnectionStringClientSecret = "cs.clientsecret";
    public const string ConnectionStringId = "cs.id";

    /// <summary>
    /// The Storage emulator account name (§3.3, WI-R2 addition). Emits the exact span so the §3.7
    /// known-public entry for it is reachable; with the built-in set the result is INFO KNOWN_PUBLIC.
    /// </summary>
    public const string ConnectionStringDevStoreAccount = "cs.devstore-account";

    /// <summary>
    /// The Storage emulator shortcut connection string (§3.3, WI-R2 addition). Emits the exact span so
    /// the §3.7 known-public entry for it is reachable; with the built-in set the result is INFO KNOWN_PUBLIC.
    /// </summary>
    public const string ConnectionStringDevStoreShortcut = "cs.devstore-shortcut";

    // §3.4 keyword assignments.
    public const string KeywordAssignment = "kw.assignment";

    // §3.5 high-entropy quoted literals.
    public const string HighEntropyLiteral = "ent.literal";

    // §3.6 personal, financial and identifier data.
    public const string Email = "pii.email";
    public const string PhoneUkMobile = "pii.phone-uk-mobile";
    public const string PhoneUkGeographic = "pii.phone-uk-geographic";
    public const string UkSortCode = "pii.sort-code";
    public const string UkAccountNumber = "pii.account-number";
    public const string Iban = "pii.iban";
    public const string CardPan = "pii.card-pan";
    public const string NiNumber = "pii.ni-number";
    public const string AzureId = "id.azure";
    public const string CustomTerm = "pii.custom-term";
    public const string PublicIp = "net.public-ip";

    /// <summary>Every WI-R2 detector id.</summary>
    internal static IReadOnlyList<string> All { get; } =
    [
        ConnectionStringAccountKey, ConnectionStringSharedAccessKey, ConnectionStringSharedAccessSignature,
        ConnectionStringSecret, ConnectionStringPassword, ConnectionStringPwd, ConnectionStringAccessKey,
        ConnectionStringClientSecret, ConnectionStringId, ConnectionStringDevStoreAccount, ConnectionStringDevStoreShortcut,
        KeywordAssignment, HighEntropyLiteral,
        Email, PhoneUkMobile, PhoneUkGeographic, UkSortCode, UkAccountNumber, Iban, CardPan, NiNumber, AzureId,
        CustomTerm, PublicIp,
    ];
}
