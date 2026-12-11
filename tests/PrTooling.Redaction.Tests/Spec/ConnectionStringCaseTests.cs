using static PrTooling.Redaction.Tests.Spec.SpecCase;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// WI-R3b: redaction-spec §8 cases 7, 10, 11, 12 and 13 (§3.3 connection strings), written from the
/// spec on main and the WI-R2 contract commit 85f8da3 only (RA-6). Each enumerated member of §3.3 gets
/// its own row (RA-2): every line-gate key, every sensitive key, every category context, and the
/// first-match precedence between adjacent contexts. Rows that have no §8 case of their own (the
/// <c>CONNSTR_SECRET</c> fallback, <c>AccessKey</c>, <c>ClientSecret</c>, precedence) are listed
/// under case 13 in TRACEABILITY.md.
/// </summary>
public sealed class ConnectionStringCaseTests
{
    private const string Password = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!#*";

    /// <summary>A key value that only §3.3 can see: 64 base64 characters (not the 88-character §3.2 shape), unquoted.</summary>
    /// <summary>The §3.2 storage-key detector id, as the spec names it in the §3.3 tie-break ruling (e90104c).</summary>
    private const string StorageKeyDetector = "tok.azure-storage-key";

    private static string KeyValue(FakeSecretFactory f) => f.NextBase64(64);

    // ---- case 7: Storage ----

    [Fact]
    public void Case07_storage_connection_string_redacts_the_account_key_and_keeps_account_name_and_endpoint_suffix()
    {
        const int seed = 7001;
        var f = new FakeSecretFactory(seed);
        string key = KeyValue(f);
        string account = "canary" + f.Chars("abcdefghijklmnopqrstuvwxyz0123456789", 8);

        AssertOne(seed, $"  \"Storage\": \"DefaultEndpointsProtocol=https;AccountName={account};AccountKey=", key, ";EndpointSuffix=core.windows.net\",",
            RedactionCategories.AzureStorageConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey);
    }

    [Theory]
    [InlineData("AccountName=acct01;AccountKey=")] // AccountName alone: gate and context
    [InlineData("DefaultEndpointsProtocol=https;AccountKey=")] // DefaultEndpointsProtocol alone: gate and context
    public void Case07_each_storage_context_key_alone_makes_a_storage_connection_string(string before)
    {
        const int seed = 7002;
        string key = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, before, key, ";", RedactionCategories.AzureStorageConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey);
    }

    [Fact]
    public void Case07_an_88_character_account_key_is_reported_as_azure_storage_key()
    {
        // Tie-break ruled by Faramir (e90104c): both CRITICAL on the same span, §4 step 4 gives it to
        // the earlier detector, §3.2 AZURE_STORAGE_KEY. The 64-character row above gets the §3.3 category.
        const int seed = 7003;
        string key = new FakeSecretFactory(seed).StorageKeyShape();

        AssertOne(seed, "DefaultEndpointsProtocol=https;AccountName=acct01;AccountKey=", key, ";EndpointSuffix=core.windows.net",
            RedactionCategories.AzureStorageKey, Severity.Critical, StorageKeyDetector);
    }

    // ---- case 10: Service Bus ----

    [Fact]
    public void Case10_service_bus_connection_string_redacts_shared_access_key_and_keeps_shared_access_key_name()
    {
        const int seed = 10001;
        string key = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, "Endpoint=sb://ns-canary.servicebus.windows.net/;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=", key, ";EntityPath=orders",
            RedactionCategories.AzureServiceBusConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringSharedAccessKey);
    }

    [Theory]
    [InlineData("Endpoint=sb://ns-canary.example/;SharedAccessKey=")] // sb:// alone selects the category
    [InlineData("Endpoint=https://ns-canary.example/;SharedAccessKeyName=reader;SharedAccessKey=")] // SharedAccessKeyName alone
    public void Case10_each_service_bus_context_alone_selects_the_service_bus_category(string before)
    {
        const int seed = 10002;
        string key = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, before, key, string.Empty, RedactionCategories.AzureServiceBusConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringSharedAccessKey);
    }

    [Fact]
    public void Case10_shared_access_signature_value_is_redacted()
    {
        const int seed = 10003;
        string token = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, "Endpoint=sb://ns-canary.example/;SharedAccessSignature=", token, string.Empty,
            RedactionCategories.AzureServiceBusConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringSharedAccessSignature);
    }

    [Fact]
    public void Case10_negative_service_bus_string_without_a_key_is_kept()
    {
        // SharedAccessKeyName is not a sensitive key: "SharedAccessKey" must be followed by '='.
        AssertKept(10004, "Endpoint=sb://ns-canary.example/;SharedAccessKeyName=RootManageSharedAccessKey;EntityPath=orders");
    }

    // ---- case 11: App Configuration ----

    [Fact]
    public void Case11_app_configuration_connection_string_redacts_id_and_secret()
    {
        const int seed = 11001;
        var f = new FakeSecretFactory(seed);
        string id = f.NextAlnum(4) + "-l0-s0:" + f.NextAlnum(20);
        string secret = KeyValue(f);
        string line = $"Endpoint=https://cfg-canary.azconfig.io;Id={id};Secret={secret}";

        AssertRedacted(seed, line, $"Endpoint=https://cfg-canary.azconfig.io;Id={Ph(RedactionCategories.AzureAppConfigConnectionString, id)};Secret={Ph(RedactionCategories.AzureAppConfigConnectionString, secret)}",
        [
            new(id, RedactionCategories.AzureAppConfigConnectionString, Severity.Low, RedactionDetectorIds.ConnectionStringId),
            new(secret, RedactionCategories.AzureAppConfigConnectionString, Severity.Critical, RedactionDetectorIds.ConnectionStringSecret),
        ]);
    }

    [Fact]
    public void Case11_negative_id_on_a_line_that_is_not_a_connection_string_is_kept()
    {
        const int seed = 11002;
        var f = new FakeSecretFactory(seed);

        AssertKept(seed, $"Id={f.NextAlnum(4)}-l0-s0:{f.NextAlnum(20)};Name=orders");
    }

    [Fact]
    public void Case11_negative_id_on_a_connection_string_that_is_not_app_configuration_is_kept()
    {
        // "The key Id is redacted only on .azconfig.io lines": the same shape on another endpoint keeps
        // Id; Secret falls to the CONNSTR_SECRET fallback (HIGH, ties GENERIC_SECRET, §3.3 runs first).
        const int seed = 11003;
        var f = new FakeSecretFactory(seed);
        string id = f.NextAlnum(4) + "-l0-s0:" + f.NextAlnum(20);
        string secret = KeyValue(f);

        AssertOne(seed, $"Endpoint=https://cfg-canary.example;Id={id};Secret=", secret, string.Empty,
            RedactionCategories.ConnectionStringSecret, Severity.High, RedactionDetectorIds.ConnectionStringSecret);
    }

    // ---- case 12: Cosmos ----

    [Fact]
    public void Case12_cosmos_connection_string_redacts_the_account_key()
    {
        // 64 characters: the §3.3 category. The 88-character row is below.
        const int seed = 12001;
        string key = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, "AccountEndpoint=https://canary-db.documents.azure.com:443/;AccountKey=", key, ";",
            RedactionCategories.AzureCosmosKey, Severity.Critical, RedactionDetectorIds.ConnectionStringAccountKey);
    }

    [Fact]
    public void Case12_an_88_character_cosmos_account_key_is_reported_as_azure_storage_key()
    {
        // Tie-break ruled by Faramir (e90104c), as for case 7.
        const int seed = 12002;
        string key = new FakeSecretFactory(seed).StorageKeyShape();

        AssertOne(seed, "AccountEndpoint=https://canary-db.documents.azure.com:443/;AccountKey=", key, ";",
            RedactionCategories.AzureStorageKey, Severity.Critical, StorageKeyDetector);
    }

    // ---- case 13: SQL and the rest of §3.3 ----

    [Theory]
    [InlineData("Server=tcp:db-canary.example,1433;Database=app;User Id=svc;Password=", "Password")]
    [InlineData("Server=tcp:db-canary.example,1433;Database=app;User Id=svc;Pwd=", "Pwd")]
    public void Case13_sql_connection_string_redacts_password_and_pwd_and_keeps_user_id(string before, string key)
    {
        const int seed = 13001;
        string password = new FakeSecretFactory(seed).Chars(Password, 16);
        string detector = key == "Pwd" ? RedactionDetectorIds.ConnectionStringPwd : RedactionDetectorIds.ConnectionStringPassword;

        AssertOne(seed, before, password, ";Encrypt=True;", RedactionCategories.DbPassword, Severity.Critical, detector);
    }

    [Theory]
    [InlineData("Server=db-canary.example;Password=")] // Server alone: gate and context
    [InlineData("Data Source=db-canary.example;Password=")] // Data Source alone
    [InlineData("Host=db-canary.example;Password=")] // Host alone
    [InlineData("server=db-canary.example;password=")] // [i]: gate, context and key
    public void Case13_each_database_context_alone_makes_a_db_password(string before)
    {
        const int seed = 13002;
        string password = new FakeSecretFactory(seed).Chars(Password, 16);

        AssertOne(seed, before, password, ";", RedactionCategories.DbPassword, Severity.Critical);
    }

    [Fact]
    public void Case13_negative_without_a_semicolon_the_line_is_not_a_connection_string()
    {
        // §3.4 may still redact the value as GENERIC_SECRET; §3.3 must not claim it.
        const int seed = 13003;
        string password = new FakeSecretFactory(seed).Chars(Password, 16);

        AssertNoRecordOf(seed, $"Server=db-canary.example Password={password}", RedactionCategories.DbPassword);
    }

    [Theory]
    [InlineData("AccessKey", "cs.accesskey")]
    [InlineData("ClientSecret", "cs.clientsecret")]
    [InlineData("Secret", "cs.secret")]
    public void Case13_remaining_sensitive_keys_on_a_plain_endpoint_line_are_connstr_secret(string key, string detector)
    {
        // "otherwise" row of the category table: Endpoint= opens the gate, no context matches.
        // These keys also match §3.4 (HIGH): the tie goes to §3.3, which runs first (§4 step 4).
        const int seed = 13004;
        string value = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, $"Endpoint=https://api-canary.example/;{key}=", value, string.Empty, RedactionCategories.ConnectionStringSecret, Severity.High, detector);
    }

    [Fact]
    public void Case13_account_key_is_redacted_on_a_plain_endpoint_line()
    {
        // AccountKey has no §3.4 keyword, so only §3.3 can redact it here.
        const int seed = 13005;
        string value = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, "Endpoint=https://api-canary.example/;AccountKey=", value, string.Empty,
            RedactionCategories.ConnectionStringSecret, Severity.High, RedactionDetectorIds.ConnectionStringAccountKey);
    }

    [Theory]
    [InlineData("Endpoint=https://cfg-canary.azconfig.io;SharedAccessKeyName=r;Secret=", "AZURE_APPCONFIG_CONNSTR")] // .azconfig.io before SharedAccessKeyName
    [InlineData("Endpoint=sb://ns-canary.example/;AccountEndpoint=x;Secret=", "AZURE_SB_CONNSTR")] // sb:// before AccountEndpoint=
    [InlineData("AccountEndpoint=https://c.example/;AccountName=a;Secret=", "AZURE_COSMOS_KEY")] // AccountEndpoint= before AccountName=
    [InlineData("AccountName=a;Server=s;Secret=", "AZURE_STORAGE_CONNSTR")] // AccountName= before Server=
    public void Case13_category_context_first_match_wins(string before, string category)
    {
        const int seed = 13006;
        string value = KeyValue(new FakeSecretFactory(seed));

        AssertOne(seed, before, value, string.Empty, category, Severity.Critical, RedactionDetectorIds.ConnectionStringSecret);
    }
}
