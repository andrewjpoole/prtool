using System.Text;
using System.Text.Json;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// A planted fake value: what must never appear (<c>Secrets</c>; for a PEM block, every key line), and
/// the finding it must produce. <c>Label</c> names the plant in failure messages; the value is never printed.
/// <c>MustBeRedacted</c> is false only for the flag-only categories (<c>PUBLIC_IP</c>, <c>KNOWN_PUBLIC</c>),
/// whose values stay in the text by design (§3.6, §3.7) and are therefore not leak-checked.
/// </summary>
internal sealed record PlantedValue(
    string Label,
    string Category,
    Severity Severity,
    IReadOnlyList<string> Secrets,
    int FileLine,
    DiffSide Side,
    DiffChange Change,
    bool MustBeRedacted = true);

/// <summary>
/// The synthetic PR diff for the redaction-spec §8 test 38 canary: one planted fake value per category
/// in <see cref="RedactionCategories.All"/> (WI-R1 §3.1/§3.2 and WI-R2 §3.3 to §3.6 detectors, plus
/// UNSCANNABLE, EXCLUDED_FILE and KNOWN_PUBLIC), on known lines, on both diff sides.
/// All values come from <see cref="FakeSecretFactory"/> (seed <see cref="Seed"/>).
/// </summary>
internal static class CanaryFixture
{
    public const int Seed = 38_000;

    public const string Path = "src/Canary/Settings.cs";

    /// <summary>Every category (WI-R3b): the closed placeholder set, so a new category without a plant fails.</summary>
    public static IReadOnlySet<string> PlantedCategories { get; } = new HashSet<string>(RedactionCategories.All, StringComparer.Ordinal);

    /// <summary>The CUSTOM_TERM denylist the canary redactor is built with (§3.6, passed in as data).</summary>
    public static IReadOnlyList<string> CustomTerms { get; } = ["Northwind Canary"];

    /// <summary>The second, excluded file of the diff (§3.8: <c>.key</c> is a key-material extension).</summary>
    public const string ExcludedPath = "certs/canary.key";

    /// <summary>The redactor every canary test uses: the fixed test key and <see cref="CustomTerms"/>.</summary>
    public static Redactor Redactor() => new(TestRedaction.KeyA(), CustomTerms);

    public static (string Diff, IReadOnlyList<PlantedValue> Plants) Build()
    {
        var f = new FakeSecretFactory(Seed);
        var plants = new List<PlantedValue>();

        // Base side: one removed line at base line 10.
        string removedToken = f.GitHubToken();
        plants.Add(new("github token (removed)", RedactionCategories.GitHubToken, Severity.Critical, [removedToken], 10, DiffSide.Base, DiffChange.Removed));

        // Head side: added lines from head line 11 (line 10 is the shared context line).
        var added = new List<string>();
        void Add(string label, string category, Severity severity, string secret, string line)
        {
            plants.Add(new(label, category, severity, [secret], 11 + added.Count, DiffSide.Head, DiffChange.Added));
            added.Add(line);
        }

        string token = f.GitHubToken('o');
        Add("github token", RedactionCategories.GitHubToken, Severity.Critical, token, $"    var gh = \"{token}\";");
        string llm = f.LlmKey(anthropic: true);
        Add("llm key", RedactionCategories.LlmApiKey, Severity.Critical, llm, $"    var model = \"{llm}\";");
        string jwt = f.Jwt();
        Add("jwt", RedactionCategories.Jwt, Severity.High, jwt, $"    var session = \"{jwt}\";");
        string aws = f.AwsAccessKey();
        Add("aws access key", RedactionCategories.AwsAccessKey, Severity.Critical, aws, $"    var aws = \"{aws}\";");
        string webhook = f.WebhookSecret();
        Add("webhook secret", RedactionCategories.WebhookSecret, Severity.Critical, webhook, $"    var hook = \"{webhook}\";");
        string entra = f.EntraSecret();
        Add("entra secret", RedactionCategories.AzureClientSecret, Severity.Critical, entra, $"    var app = \"{entra}\";");
        string storage = f.StorageKeyShape();
        Add("storage key", RedactionCategories.AzureStorageKey, Severity.Critical, storage, $"    var store = \"{storage}\";");
        string sig = f.SasSignature();
        Add("sas sig", RedactionCategories.AzureSas, Severity.Critical, sig, $"    var sas = \"https://acct.blob.example/c/b?sv=2022-11-02&sp=r&sig={sig}\";");
        string code = f.FunctionKey();
        Add("function code", RedactionCategories.AzureFunctionKey, Severity.High, code, $"    var fn = \"https://fn.example/api/Run?code={code}\";");
        string bearer = f.NextAlnum(40);
        Add("bearer", RedactionCategories.AuthHeader, Severity.High, bearer, $"    // Authorization: Bearer {bearer}");
        string password = f.NextAlnum(14);
        Add("url password", RedactionCategories.UrlCredentials, Severity.High, password, $"    var bus = \"amqp://svc:{password}@bus.example/\";");
        string pfx = f.DerBase64();
        Add("pfx blob", RedactionCategories.CertificateBlob, Severity.Critical, pfx, $"    var PfxBase64 = \"{pfx}\";");

        string[] pem = f.PemKey(bodyLines: 4);
        plants.Add(new("pem key", RedactionCategories.PrivateKey, Severity.Critical, pem, 11 + added.Count, DiffSide.Head, DiffChange.Added));
        added.AddRange(pem);

        // WI-R3b: the §3.3 to §3.6 categories.
        string cfgId = f.NextAlnum(4) + "-l0-s0:" + f.NextAlnum(20);
        string cfgSecret = f.NextBase64(64);
        Add("app configuration secret", RedactionCategories.AzureAppConfigConnectionString, Severity.Critical, cfgSecret, $"    var cfg = \"Endpoint=https://cfg-canary.azconfig.io;Id={cfgId};Secret={cfgSecret}\";");
        plants[^1] = plants[^1] with { Secrets = [cfgSecret, cfgId] };
        string sbKey = f.NextBase64(64);
        Add("service bus key", RedactionCategories.AzureServiceBusConnectionString, Severity.Critical, sbKey, $"    var sb = \"Endpoint=sb://ns-canary.servicebus.windows.net/;SharedAccessKeyName=send;SharedAccessKey={sbKey}\";");
        string cosmosKey = f.NextBase64(64);
        Add("cosmos key", RedactionCategories.AzureCosmosKey, Severity.Critical, cosmosKey, $"    var cosmos = \"AccountEndpoint=https://canary-db.documents.azure.com:443/;AccountKey={cosmosKey};\";");
        string storageConnKey = f.NextBase64(64);
        Add("storage connection string key", RedactionCategories.AzureStorageConnectionString, Severity.Critical, storageConnKey, $"    var blob = \"DefaultEndpointsProtocol=https;AccountName=canaryacct;AccountKey={storageConnKey};EndpointSuffix=core.windows.net\";");
        string dbPassword = f.NextAlnum(18);
        Add("db password", RedactionCategories.DbPassword, Severity.Critical, dbPassword, $"    var db = \"Server=tcp:db-canary.example,1433;User Id=svc;Password={dbPassword};\";");
        string connSecret = f.NextBase64(64);
        Add("connection string secret", RedactionCategories.ConnectionStringSecret, Severity.High, connSecret, $"    var api = \"Endpoint=https://api-canary.example/;AccessKey={connSecret}\";");
        string generic = f.NextAlnum(14);
        Add("keyword assignment", RedactionCategories.GenericSecret, Severity.High, generic, $"    var password = \"{generic}\";");
        string entropy = f.NextBase64(40);
        Add("high-entropy literal", RedactionCategories.HighEntropy, Severity.Low, entropy, $"    var nonce = \"{entropy}\";");
        string email = f.Chars("abcdefghijklmnopqrstuvwxyz", 6) + "." + f.Chars("abcdefghijklmnopqrstuvwxyz", 6) + "@canary-corp.co.uk";
        Add("email", RedactionCategories.Email, Severity.Medium, email, $"    // owner: {email}");
        string phone = "079" + f.Chars("0123456789", 8);
        Add("uk mobile", RedactionCategories.PhoneUk, Severity.Medium, phone, $"    // phone: {phone}");
        string sortCode = f.Chars("0123456789", 2) + "-" + f.Chars("0123456789", 2) + "-" + f.Chars("0123456789", 2);
        Add("sort code", RedactionCategories.UkSortCode, Severity.Medium, sortCode, $"    var sortCode = \"{sortCode}\";");
        string account = f.Chars("123456789", 8);
        Add("account number", RedactionCategories.UkAccountNumber, Severity.Medium, account, $"    var accountNumber = \"{account}\";");
        string iban = f.Iban("GB", 18);
        Add("iban", RedactionCategories.Iban, Severity.Medium, iban, $"    var iban = \"{iban}\";");
        string pan = f.LuhnDigits('4', 16);
        Add("card pan", RedactionCategories.CardPan, Severity.Medium, pan, $"    var card = \"{pan}\";");
        string ni = "CE" + f.Chars("0123456789", 6) + "B";
        Add("ni number", RedactionCategories.NiNumber, Severity.Medium, ni, $"    var ni = \"{ni}\";");
        string guid = f.Chars("0123456789ab", 8) + "-" + f.Chars("0123456789ab", 4) + "-" + f.Chars("0123456789ab", 4) + "-" + f.Chars("0123456789ab", 4) + "-" + f.Chars("0123456789ab", 12);
        Add("tenant id", RedactionCategories.AzureId, Severity.Low, guid, $"    var tenantId = \"{guid}\";");
        Add("custom term", RedactionCategories.CustomTerm, Severity.Medium, CustomTerms[0], $"    // migrated for {CustomTerms[0]}");

        // Flag-only: recorded, not redacted (not leak-checked).
        string ip = "52." + f.Chars("123456789", 2) + "." + f.Chars("123456789", 2) + "." + f.Chars("123456789", 2);
        Add("public ip", RedactionCategories.PublicIp, Severity.Info, ip, $"    // egress via {ip}");
        plants[^1] = plants[^1] with { MustBeRedacted = false };
        string shortcut = "UseDevelopment" + "Storage=true";
        Add("known public", RedactionCategories.KnownPublic, Severity.Info, shortcut, $"    var dev = \"{shortcut}\";");
        plants[^1] = plants[^1] with { MustBeRedacted = false };

        // Engine categories: an over-length line (§3.9) hiding a token, and an excluded key file (§3.8).
        string hidden = f.GitHubToken('s');
        Add("unscannable line", RedactionCategories.Unscannable, Severity.Info, hidden, "    // " + f.NextAlnum(8_200) + " " + hidden);
        string keyLine = f.NextBase64(64);
        plants.Add(new("excluded key file", RedactionCategories.ExcludedFile, Severity.Info, [keyLine], 1, DiffSide.Head, DiffChange.Added));

        string diff = string.Join('\n', new[]
        {
            $"diff --git a/{Path} b/{Path}",
            "index 1111111..2222222 100644",
            $"--- a/{Path}",
            $"+++ b/{Path}",
            $"@@ -10,3 +10,{added.Count + 2} @@ class Settings",
            $"-    var gh = \"{removedToken}\";",
            " {",
        }.Concat(added.Select(l => "+" + l)).Append(" }").Concat(new[]
        {
            $"diff --git a/{ExcludedPath} b/{ExcludedPath}",
            "new file mode 100644",
            "index 0000000..3333333",
            "--- /dev/null",
            $"+++ b/{ExcludedPath}",
            "@@ -0,0 +1 @@",
            "+" + keyLine,
        })) + "\n";

        return (diff, plants);
    }
}

/// <summary>
/// Looks for planted values in captured bytes (requests, cache and debug files, logs, spans). A value
/// can reach a sink re-encoded, so each is searched as UTF-8, UTF-16LE, JSON-escaped UTF-8 (the
/// System.Text.Json default encoder escapes '+', so a base64 secret in a JSON body is not a plain
/// UTF-8 substring) and URL-encoded. Results name plants by label and encoding, never by value.
/// </summary>
internal static class PlantedValueScanner
{
    public static IEnumerable<(string Encoding, byte[] Bytes)> Encodings(string value)
    {
        yield return ("utf-8", Encoding.UTF8.GetBytes(value));
        yield return ("utf-16le", Encoding.Unicode.GetBytes(value));
        yield return ("json-escaped", JsonEncodedText.Encode(value).EncodedUtf8Bytes.ToArray());
        yield return ("url-encoded", Encoding.UTF8.GetBytes(Uri.EscapeDataString(value)));
    }

    /// <summary>Labels of the plants found in <paramref name="captured"/>, as "sink: plant (encoding)".</summary>
    public static IReadOnlyList<string> Find(IEnumerable<(string Sink, byte[] Bytes)> captured, IEnumerable<PlantedValue> plants)
    {
        PlantedValue[] all = [.. plants];
        var found = new List<string>();
        foreach ((string sink, byte[] bytes) in captured)
        {
            foreach (PlantedValue plant in all)
            {
                for (int s = 0; s < plant.Secrets.Count; s++)
                {
                    foreach ((string encoding, byte[] needle) in Encodings(plant.Secrets[s]).DistinctBy(e => Convert.ToHexString(e.Bytes)))
                    {
                        if (needle.Length > 0 && bytes.AsSpan().IndexOf(needle) >= 0)
                        {
                            found.Add($"{sink}: {plant.Label}[{s}] ({encoding})");
                        }
                    }
                }
            }
        }

        return found;
    }
}
