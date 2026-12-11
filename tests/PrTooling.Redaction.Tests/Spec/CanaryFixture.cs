using System.Text;
using System.Text.Json;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// A planted fake value: what must never appear (<c>Secrets</c>; for a PEM block, every key line), and
/// the finding it must produce. <c>Label</c> names the plant in failure messages; the value is never printed.
/// </summary>
internal sealed record PlantedValue(
    string Label,
    string Category,
    Severity Severity,
    IReadOnlyList<string> Secrets,
    int FileLine,
    DiffSide Side,
    DiffChange Change);

/// <summary>
/// The synthetic PR diff for the redaction-spec §8 test 38 canary: one planted fake value per §3
/// category that WI-R1 implements, on known lines, on both diff sides. WI-R3b adds one plant per
/// WI-R2 category and moves <see cref="PlantedCategories"/> to the full category set.
/// All values come from <see cref="FakeSecretFactory"/> (seed <see cref="Seed"/>).
/// </summary>
internal static class CanaryFixture
{
    public const int Seed = 38_000;

    public const string Path = "src/Canary/Settings.cs";

    /// <summary>The §3.1 and §3.2 detector categories (WI-R1). Not UNSCANNABLE, EXCLUDED_FILE or KNOWN_PUBLIC.</summary>
    public static IReadOnlySet<string> PlantedCategories { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        RedactionCategories.PrivateKey, RedactionCategories.Jwt, RedactionCategories.GitHubToken, RedactionCategories.LlmApiKey,
        RedactionCategories.AwsAccessKey, RedactionCategories.WebhookSecret, RedactionCategories.AzureClientSecret,
        RedactionCategories.AzureStorageKey, RedactionCategories.AzureSas, RedactionCategories.AzureFunctionKey,
        RedactionCategories.AuthHeader, RedactionCategories.UrlCredentials, RedactionCategories.CertificateBlob,
    };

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

        string diff = string.Join('\n', new[]
        {
            $"diff --git a/{Path} b/{Path}",
            "index 1111111..2222222 100644",
            $"--- a/{Path}",
            $"+++ b/{Path}",
            $"@@ -10,3 +10,{added.Count + 2} @@ class Settings",
            $"-    var gh = \"{removedToken}\";",
            " {",
        }.Concat(added.Select(l => "+" + l)).Append(" }")) + "\n";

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
