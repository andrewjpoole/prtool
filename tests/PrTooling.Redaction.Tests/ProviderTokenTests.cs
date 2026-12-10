using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>redaction-spec §3.2 and the §3.7 lockfile allowlist: §8 cases 4 to 6, 8, 9, 14 to 17 and 19.</summary>
public sealed class ProviderTokenTests
{
    private static RedactionRecord AssertRedactedOnce(string text, string secret, string category, string? path = null)
    {
        RedactedText result = path is null ? RedactFile(text) : RedactFile(text, path);
        Assert.DoesNotContain(secret, result.Text, StringComparison.Ordinal);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal(category, record.Category);
        Assert.True(record.Redacted);
        Assert.Equal(category, Assert.Single(Categories(result.Text)));
        return record;
    }

    private static void AssertUnchanged(string text, string? path = null)
    {
        RedactedText result = path is null ? RedactFile(text) : RedactFile(text, path);
        Assert.Equal(text, result.Text);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void Case04_jwt_in_a_csharp_string_is_redacted()
    {
        string jwt = new FakeSecretFactory(40).Jwt();
        RedactionRecord record = AssertRedactedOnce($"var token = \"{jwt}\";", jwt, RedactionCategories.Jwt);
        Assert.Equal(Severity.High, record.Severity);
    }

    [Fact]
    public void Case04_negative_eyJ_with_short_segments_is_kept() =>
        AssertUnchanged("var notAToken = \"ey" + "Jabc.ey" + "Jdef.ghi\";");

    [Theory]
    [InlineData('p')]
    [InlineData('o')]
    public void Case05_github_classic_tokens_are_redacted(char kind)
    {
        string token = new FakeSecretFactory(50 + kind).GitHubToken(kind);
        RedactionRecord record = AssertRedactedOnce($"GH_TOKEN={token}", token, RedactionCategories.GitHubToken);
        Assert.Equal(Severity.Critical, record.Severity);
        Assert.Equal("tok.github", record.DetectorId);
    }

    [Fact]
    public void Case05_github_fine_grained_token_is_redacted()
    {
        string token = new FakeSecretFactory(51).GitHubFineGrainedToken();
        AssertRedactedOnce($"\"token\": \"{token}\"", token, RedactionCategories.GitHubToken);
    }

    [Fact]
    public void Case05_negative_short_github_prefix_is_kept() => AssertUnchanged("var name = \"gh" + "p_short\";");

    [Fact]
    public void Case06_llm_keys_in_json_and_env_file_syntax_are_redacted()
    {
        var fakes = new FakeSecretFactory(60);
        string openAi = fakes.LlmKey();
        string anthropic = fakes.LlmKey(anthropic: true);

        AssertRedactedOnce($"{{ \"apiKey\": \"{openAi}\" }}", openAi, RedactionCategories.LlmApiKey, "appsettings.json");
        AssertRedactedOnce($"MODEL_KEY={anthropic}", anthropic, RedactionCategories.LlmApiKey, ".env.sample");
    }

    [Fact]
    public void Case06_negative_short_sk_prefix_is_kept() => AssertUnchanged("var css = \"sk-" + "small\";");

    [Fact]
    public void Case08_bare_88_character_storage_key_shape_is_redacted()
    {
        string key = new FakeSecretFactory(80).StorageKeyShape();
        RedactionRecord record = AssertRedactedOnce($"var accountKey = \"{key}\";", key, RedactionCategories.AzureStorageKey);
        Assert.Equal(Severity.Critical, record.Severity);
    }

    [Fact]
    public void Case08_negative_content_hash_in_packages_lock_json_is_kept()
    {
        string hash = new FakeSecretFactory(81).StorageKeyShape();
        AssertUnchanged($"        \"contentHash\": \"{hash}\",", "src/App/packages.lock.json");
    }

    [Fact]
    public void Case08_negative_sha512_integrity_in_pnpm_lock_yaml_is_kept()
    {
        string hash = new FakeSecretFactory(82).StorageKeyShape();
        AssertUnchanged($"    resolution: {{integrity: sha512-{hash}}}", "web/pnpm-lock.yaml");
    }

    [Fact]
    public void Case08_negative_integrity_line_rule_applies_outside_lockfiles_too()
    {
        string hash = new FakeSecretFactory(83).StorageKeyShape();
        AssertUnchanged($"\"contentHash\": \"{hash}\"", "docs/notes.json");
    }

    [Fact]
    public void Case08_other_detectors_still_run_on_lockfiles()
    {
        string token = new FakeSecretFactory(84).GitHubToken();
        AssertRedactedOnce($"  \"resolved\": \"https://example.invalid/?t={token}\",", token, RedactionCategories.GitHubToken, "web/package-lock.json");
    }

    [Fact]
    public void Case09_sas_url_redacts_only_the_signature()
    {
        string sig = new FakeSecretFactory(90).SasSignature();
        string url = $"https://account.blob.core.windows.net/container/blob.txt?sv=2022-11-02&se=2026-12-31T00%3A00%3A00Z&sp=r&sig={sig}";

        RedactionRecord record = AssertRedactedOnce($"var sasUrl = \"{url}\";", sig, RedactionCategories.AzureSas);

        string output = RedactFile($"var sasUrl = \"{url}\";").Text;
        Assert.Contains("?sv=2022-11-02&se=2026-12-31T00%3A00%3A00Z&sp=r&sig=[[REDACTED:AZURE_SAS:", output, StringComparison.Ordinal);
        Assert.Equal(Severity.Critical, record.Severity);
    }

    [Fact]
    public void Case09_negative_short_sig_is_kept() => AssertUnchanged("var url = \"https://host.example/x?sig=abc\";");

    [Fact]
    public void Case14_entra_client_secret_is_redacted_in_appsettings_json_and_in_csharp()
    {
        var fakes = new FakeSecretFactory(140);
        string jsonSecret = fakes.EntraSecret();
        string csSecret = fakes.EntraSecret();

        AssertRedactedOnce($"    \"ClientSecret\": \"{jsonSecret}\",", jsonSecret, RedactionCategories.AzureClientSecret, "src/App/appsettings.json");
        AssertRedactedOnce($"const string Secret = \"{csSecret}\";", csSecret, RedactionCategories.AzureClientSecret);
    }

    [Fact]
    public void Case14_negative_without_the_digit_before_q_tilde_is_kept()
    {
        var fakes = new FakeSecretFactory(141);
        AssertUnchanged($"var v = \"{fakes.NextAlnum(3)}xQ~{fakes.NextAlnum(34)}\";");
    }

    [Fact]
    public void Case15_function_code_query_and_functions_key_header_are_redacted()
    {
        var fakes = new FakeSecretFactory(150);
        string code = fakes.FunctionKey();
        string header = fakes.FunctionKey();

        string url = $"var url = \"https://fn-app.azurewebsites.net/api/Process?code={code}\";";
        AssertRedactedOnce(url, code, RedactionCategories.AzureFunctionKey);
        Assert.Contains("?code=[[REDACTED:AZURE_FUNCTION_KEY:", RedactFile(url).Text, StringComparison.Ordinal);

        string request = $"client.DefaultRequestHeaders.Add(\"x-functions-key\", \"{header}\");";
        AssertRedactedOnce(request, header, RedactionCategories.AzureFunctionKey);
        AssertRedactedOnce($"x-functions-key: {header}", header, RedactionCategories.AzureFunctionKey, "requests.http");
    }

    [Fact]
    public void Case15_negative_short_code_value_is_kept() => AssertUnchanged("var url = \"/api/items?code=abc123\";");

    [Fact]
    public void Case16_bearer_and_basic_authorization_values_are_redacted()
    {
        var fakes = new FakeSecretFactory(160);
        string bearer = fakes.NextAlnum(40);
        string basic = fakes.NextBase64(28);

        RedactionRecord record = AssertRedactedOnce($"Authorization: Bearer {bearer}", bearer, RedactionCategories.AuthHeader, "requests.http");
        Assert.Equal(Severity.High, record.Severity);
        Assert.StartsWith("Authorization: Bearer [[REDACTED:AUTH_HEADER:", RedactFile($"Authorization: Bearer {bearer}", "r.http").Text, StringComparison.Ordinal);
        AssertRedactedOnce($"Authorization: Basic {basic}", basic, RedactionCategories.AuthHeader, "requests.http");
    }

    [Fact]
    public void Case16_negative_bearer_followed_by_a_short_word_is_kept() =>
        AssertUnchanged("// The Bearer token is read from configuration.");

    [Fact]
    public void Case17_url_credentials_redact_the_password_and_keep_the_user()
    {
        string password = new FakeSecretFactory(170).NextAlnum(12);
        string text = $"\"Broker\": \"amqp://app-user:{password}@broker.internal.example:5672/\"";

        RedactionRecord record = AssertRedactedOnce(text, password, RedactionCategories.UrlCredentials, "appsettings.json");

        Assert.Contains("amqp://app-user:[[REDACTED:URL_CREDENTIALS:", RedactFile(text, "appsettings.json").Text, StringComparison.Ordinal);
        Assert.Equal(Severity.High, record.Severity);
    }

    [Fact]
    public void Case17_negative_url_without_credentials_is_kept() =>
        AssertUnchanged("var u = \"https://broker.example.com:5672/vhost\";");

    [Fact]
    public void Case19_pfx_base64_blob_assigned_to_pfx_variable_is_critical_certificate_blob()
    {
        string blob = new FakeSecretFactory(190).DerBase64();
        RedactedText result = RedactFile($"var PfxBase64 = \"{blob}\";");

        Assert.DoesNotContain(blob, result.Text, StringComparison.Ordinal);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal(RedactionCategories.CertificateBlob, record.Category);
        Assert.Equal(Severity.Critical, record.Severity);
    }

    [Fact]
    public void Case19_der_blob_without_key_context_is_info_and_still_redacted()
    {
        string blob = new FakeSecretFactory(191).DerBase64();
        RedactionRecord record = AssertRedactedOnce($"var data = \"{blob}\";", blob, RedactionCategories.CertificateBlob);
        Assert.Equal(Severity.Info, record.Severity);
    }

    [Fact]
    public void Case19_long_base64_run_on_a_certificate_line_is_redacted()
    {
        string blob = new FakeSecretFactory(192).NextBase64(240);
        RedactionRecord record = AssertRedactedOnce($"\"certificateRawData\": \"{blob}\"", blob, RedactionCategories.CertificateBlob, "settings.json");
        Assert.Equal(Severity.Info, record.Severity);
    }

    [Fact]
    public void Case19_negative_short_base64_is_kept() =>
        AssertUnchanged("var PfxBase64 = \"MI" + "IBadc0ffee\";");

    [Theory]
    [InlineData("AWS")]
    [InlineData("WEBHOOK")]
    public void Remaining_whole_token_detectors_redact(string which)
    {
        var fakes = new FakeSecretFactory(200);
        (string secret, string category) = which == "AWS"
            ? (fakes.AwsAccessKey(), RedactionCategories.AwsAccessKey)
            : (fakes.WebhookSecret(), RedactionCategories.WebhookSecret);

        AssertRedactedOnce($"value = \"{secret}\"", secret, category);
    }

    [Fact]
    public void Placeholder_values_and_repeated_characters_are_allowlisted()
    {
        AssertUnchanged("Authorization: Bearer xxxxxxxxxxxxxxxxxxxxxxxx", "requests.http");
        AssertUnchanged("Authorization: Bearer ${ACCESS_TOKEN_FROM_PIPELINE}", "requests.http");
        AssertUnchanged("\"Broker\": \"amqp://user:<password>@host/\"", "appsettings.json");
    }
}
