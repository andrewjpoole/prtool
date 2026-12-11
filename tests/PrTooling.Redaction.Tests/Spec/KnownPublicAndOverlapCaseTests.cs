using System.Security.Cryptography;
using System.Text;
using static PrTooling.Redaction.Tests.Spec.SpecCase;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// WI-R3b: redaction-spec §8 case 28 (known-public emulator values, §3.7 and the §3.3 probes) and
/// case 35 (overlapping matches, §4 step 4). The emulator keys come from the test's own hashed fixture
/// source: a seeded key-shaped fake whose SHA-256 the test supplies through the redactor's test seam,
/// so no real emulator key is in source. The two non-secret emulator values are built from parts and
/// checked against the built-in set.
/// </summary>
public sealed class KnownPublicAndOverlapCaseTests
{
    private static string Sha256Hex(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static Redactor WithKnownPublic(params string[] values) =>
        new(KeyA(), values.Select(Sha256Hex).ToHashSet(StringComparer.Ordinal));

    /// <summary>Kept, and exactly one INFO KNOWN_PUBLIC flag-only record. The spec does not name the record's detector id.</summary>
    private static void AssertKnownPublic(int seed, string line, Redactor redactor)
    {
        RedactedText result = redactor.Redact(line, File("src/App/appsettings.Development.json"));

        Assert.True(result.Text == line, $"seed {seed}: a known-public value was changed\nexpected: {line}\nactual:   {result.Text}");
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal((RedactionCategories.KnownPublic, Severity.Info, false), (record.Category, record.Severity, record.Redacted));
    }

    // ---- case 28 ----

    [Fact]
    public void Case28_storage_emulator_key_in_a_connection_string_is_kept_and_recorded_once_as_known_public()
    {
        // Both cs.accountkey and §3.2 AZURE_STORAGE_KEY find the span; it is recorded once.
        const int seed = 28001;
        string emulatorKey = new FakeSecretFactory(seed).StorageKeyShape();

        AssertKnownPublic(seed, $"\"Storage\": \"DefaultEndpointsProtocol=http;AccountName=acct01;AccountKey={emulatorKey};\"", WithKnownPublic(emulatorKey));
    }

    [Fact]
    public void Case28_cosmos_emulator_key_in_a_connection_string_is_kept_and_recorded_as_known_public()
    {
        const int seed = 28002;
        string emulatorKey = new FakeSecretFactory(seed).StorageKeyShape();

        AssertKnownPublic(seed, $"AccountEndpoint=https://localhost:8081/;AccountKey={emulatorKey};", WithKnownPublic(emulatorKey));
    }

    [Fact]
    public void Case28_emulator_key_on_its_own_is_kept_and_recorded_as_known_public()
    {
        const int seed = 28003;
        string emulatorKey = new FakeSecretFactory(seed).StorageKeyShape();

        AssertKnownPublic(seed, $"var key = \"{emulatorKey}\";", WithKnownPublic(emulatorKey));
    }

    [Fact]
    public void Case28_negative_a_different_key_is_redacted_even_with_the_emulator_key_known()
    {
        const int seed = 28004;
        var f = new FakeSecretFactory(seed);
        string emulatorKey = f.StorageKeyShape();
        string otherKey = f.StorageKeyShape();

        AssertRedacted(seed, $"AccountName=acct01;AccountKey={otherKey};", $"AccountName=acct01;AccountKey={Ph(RedactionCategories.AzureStorageKey, otherKey)};",
            [new(otherKey, RedactionCategories.AzureStorageKey, Severity.Critical)], WithKnownPublic(emulatorKey));
    }

    [Fact]
    public void Case28_negative_known_public_match_is_exact_not_a_substring()
    {
        // A value that contains the emulator key is not the emulator key. The extra characters lead,
        // so the §3.2 left boundary cannot match inside the value and only cs.accountkey sees it.
        const int seed = 28005;
        string emulatorKey = new FakeSecretFactory(seed).StorageKeyShape();
        string longer = "x1" + emulatorKey;

        AssertRedacted(seed, $"AccountName=acct01;AccountKey={longer};", $"AccountName=acct01;AccountKey={Ph(RedactionCategories.AzureStorageConnectionString, longer)};",
            [new(longer, RedactionCategories.AzureStorageConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey)], WithKnownPublic(emulatorKey));
    }

    [Fact]
    public void Case28_built_in_devstore_account_name_is_kept_and_recorded_as_known_public()
    {
        // Reachable through the 1.1.0 §3.3 probe cs.devstore-account (1.0.0 had no detector for it).
        string account = "devstore" + "account1";

        AssertKnownPublic(28006, $"DefaultEndpointsProtocol=http;AccountName={account};BlobEndpoint=http://127.0.0.1:10000/{account};", new Redactor(KeyA()));
    }

    [Fact]
    public void Case28_built_in_development_storage_shortcut_is_kept_and_recorded_as_known_public()
    {
        string shortcut = "UseDevelopment" + "Storage=true";

        AssertKnownPublic(28007, $"\"AzureWebJobsStorage\": \"{shortcut}\",", new Redactor(KeyA()));
    }

    [Fact]
    public void Case28_negative_other_account_names_are_neither_redacted_nor_recorded() =>
        AssertKept(28008, "AccountName=canaryacct01");

    [Fact]
    public void Case28_negative_a_known_public_value_does_not_protect_a_real_key_on_the_same_line()
    {
        // Allowlisting covers "only the text they cover" (§3.7): the emulator account name is recorded
        // as known-public and the real key beside it is still redacted. (Added after reading Faramir's
        // probes; written from the spec text.)
        const int seed = 28009;
        string key = new FakeSecretFactory(seed).NextBase64(64);
        string account = "devstore" + "account1";
        string line = $"DefaultEndpointsProtocol=http;AccountName={account};AccountKey={key};";

        RedactedText result = new Redactor(KeyA()).Redact(line, File());

        Assert.Equal($"DefaultEndpointsProtocol=http;AccountName={account};AccountKey={Ph(RedactionCategories.AzureStorageConnectionString, key)};", result.Text);
        Assert.Equal(
            [(RedactionCategories.KnownPublic, false), (RedactionCategories.AzureStorageConnectionString, true)],
            result.Records.OrderBy(r => r.StartCol).Select(r => (r.Category, r.Redacted)));
    }

    // ---- case 35 ----

    [Fact]
    public void Case35_jwt_inside_a_keyword_assignment_is_one_jwt_placeholder()
    {
        // JWT (§3.2, HIGH) and GENERIC_SECRET (§3.4, HIGH) cover the same span: the tie goes to the
        // earlier detector.
        const int seed = 35001;
        string jwt = new FakeSecretFactory(seed).Jwt();

        AssertOne(seed, "string token = \"", jwt, "\";", RedactionCategories.Jwt, Severity.High);
    }

    [Fact]
    public void Case35_sas_url_inside_a_connection_string_is_one_placeholder_over_the_merged_span()
    {
        // cs.sharedaccesssignature (CRITICAL) covers the whole value; AZURE_SAS (CRITICAL) covers the
        // sig inside it. One placeholder over the union; the tie goes to §3.2 AZURE_SAS.
        const int seed = 35002;
        string sig = new FakeSecretFactory(seed).SasSignature();
        string value = "sv=2022-11-02&sp=r&se=2030-01-01&sig=" + sig;

        AssertOne(seed, "DefaultEndpointsProtocol=https;AccountName=acct01;SharedAccessSignature=", value, string.Empty, RedactionCategories.AzureSas, Severity.Critical);
    }

    [Fact]
    public void Case35_higher_severity_wins_over_detector_order()
    {
        // A JWT (§3.2, HIGH) used as a SQL password (§3.3, CRITICAL): the later detector has the
        // higher severity, so it wins.
        const int seed = 35003;
        string jwt = new FakeSecretFactory(seed).Jwt();

        AssertOne(seed, "Server=db-canary.example;Password=", jwt, ";", RedactionCategories.DbPassword, Severity.Critical, RedactionDetectorIds.ConnectionStringPassword);
    }

    [Fact]
    public void Case35_keyword_assignment_wins_over_a_high_entropy_literal()
    {
        // GENERIC_SECRET (HIGH) and HIGH_ENTROPY (LOW) on the same quoted value.
        const int seed = 35004;
        string value = new FakeSecretFactory(seed).NextBase64(40);
        Assert.True(Entropy(value) >= 4.0);

        AssertOne(seed, "apiKey = \"", value, "\";", RedactionCategories.GenericSecret, Severity.High, RedactionDetectorIds.KeywordAssignment);
    }
}
