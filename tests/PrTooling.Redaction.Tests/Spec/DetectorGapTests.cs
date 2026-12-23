using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// WI-R3a gap fills for redaction-spec §8 cases 4, 5, 8, 14, 15 and 19 (§3.2 detectors). Each row
/// isolates one rule of the detector it names (retro RA-2); the mutant each row kills is listed in
/// Spec/TRACEABILITY.md. Secret-shaped values are built at runtime by <see cref="FakeSecretFactory"/>.
/// Positive rows assert the whole output line (user directive: whole-line granularity). Negative rows
/// assert only that the detector under test did not fire, so a later detector (WI-R2 HIGH_ENTROPY)
/// cannot break them.
/// </summary>
public sealed class DetectorGapTests
{
    private const string Base64Url = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    private static string Id(string category) => @"\[\[REDACTED:" + category + @":[0-9a-f]{8}\]\]";

    /// <summary>Redacts one line as file content and asserts the whole output line matches <paramref name="expectedPattern"/>.</summary>
    private static RedactionRecord AssertLine(string line, string expectedPattern, string category, string path = "src/App/Settings.cs")
    {
        RedactedText result = RedactFile(line, path);

        Assert.Matches("^" + expectedPattern + "$", result.Text);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal(category, record.Category);
        return record;
    }

    private static void AssertNoRecordOf(string line, string category, string path = "src/App/Settings.cs") =>
        Assert.DoesNotContain(RedactFile(line, path).Records, r => r.Category == category);

    // ---- case 4: JWT ----

    [Fact]
    public void Case04_negative_second_segment_of_nine_characters_is_not_a_jwt()
    {
        // The existing boundary row shortens only the first segment; this one shortens only the second.
        var f = new FakeSecretFactory(4001);
        string line = "t = ey" + "J" + f.Chars(Base64Url, 10) + ".ey" + "J" + f.Chars(Base64Url, 9) + "." + f.Chars(Base64Url, 5);

        AssertNoRecordOf(line, RedactionCategories.Jwt);
    }

    [Fact]
    public void Case04_unsigned_jwt_with_an_empty_third_segment_is_redacted()
    {
        // The third segment is "*" in §3.2: an alg=none token ends with the second dot.
        var f = new FakeSecretFactory(4002);
        string line = "t = ey" + "J" + f.Chars(Base64Url, 20) + ".ey" + "J" + f.Chars(Base64Url, 30) + ".";

        AssertLine(line, "t = " + Id(RedactionCategories.Jwt), RedactionCategories.Jwt);
    }

    // ---- case 5: GitHub tokens, every member of gh[pousr]_ ----

    [Theory]
    [InlineData('u')]
    [InlineData('r')]
    public void Case05_github_user_to_server_and_refresh_tokens_are_redacted(char kind)
    {
        // p, o and s already have rows (Case05 and the A5 boundary table); u and r did not (RA-2).
        string token = new FakeSecretFactory(5000 + kind).GitHubToken(kind);

        RedactionRecord record = AssertLine("GH_TOKEN=" + token, "GH_TOKEN=" + Id(RedactionCategories.GitHubToken), RedactionCategories.GitHubToken);
        Assert.Equal(Severity.Critical, record.Severity);
    }

    // ---- case 8: bare storage key at the start of a line ----

    [Fact]
    public void Case08_storage_key_at_the_start_of_a_line_is_redacted()
    {
        // The left boundary is "(^|[^A-Za-z0-9+/])": a key alone on a line (a pasted value, a YAML
        // block scalar) is caught only by "^".
        string key = new FakeSecretFactory(8001).StorageKeyShape();

        AssertLine(key, Id(RedactionCategories.AzureStorageKey), RedactionCategories.AzureStorageKey, "deploy/notes.txt");
    }

    // ---- case 14: Entra client secret at the line boundaries ----

    [Fact]
    public void Case14_entra_secret_at_the_start_of_a_line_is_redacted()
    {
        // Only "^" can satisfy the left boundary; the right boundary is the ';'.
        string secret = new FakeSecretFactory(14001).EntraSecret();

        AssertLine(secret + ";", Id(RedactionCategories.AzureClientSecret) + ";", RedactionCategories.AzureClientSecret);
    }

    [Fact]
    public void Case14_entra_secret_at_the_end_of_a_line_is_redacted()
    {
        // Only "$" can satisfy the right boundary (an unquoted .env value); the left boundary is the '='.
        string secret = new FakeSecretFactory(14002).EntraSecret();

        AssertLine("AZURE_APP_SETTING=" + secret, "AZURE_APP_SETTING=" + Id(RedactionCategories.AzureClientSecret), RedactionCategories.AzureClientSecret, ".env.sample");
    }

    // ---- case 15: Functions key forms ----

    [Fact]
    public void Case15_code_after_another_query_parameter_is_redacted()
    {
        string code = new FakeSecretFactory(15001).FunctionKey();

        AssertLine(
            "var url = \"https://fn.example/api/Process?name=a&code=" + code + "\";",
            @"var url = ""https://fn\.example/api/Process\?name=a&code=" + Id(RedactionCategories.AzureFunctionKey) + @""";",
            RedactionCategories.AzureFunctionKey);
    }

    [Fact]
    public void Case15_code_parameter_is_matched_case_insensitively()
    {
        string code = new FakeSecretFactory(15002).FunctionKey();

        AssertLine(
            "var url = \"https://fn.example/api/Process?CODE=" + code + "\";",
            @"var url = ""https://fn\.example/api/Process\?CODE=" + Id(RedactionCategories.AzureFunctionKey) + @""";",
            RedactionCategories.AzureFunctionKey);
    }

    [Fact]
    public void Case15_functions_key_header_in_canonical_capitalisation_is_redacted()
    {
        // HTTP tools write the header as X-Functions-Key; the existing rows are all lower case.
        string key = new FakeSecretFactory(15003).FunctionKey();

        AssertLine("X-Functions-Key: " + key, "X-Functions-Key: " + Id(RedactionCategories.AzureFunctionKey), RedactionCategories.AzureFunctionKey, "requests.http");
    }

    [Fact]
    public void Case15_functions_key_assigned_with_equals_is_redacted()
    {
        string key = new FakeSecretFactory(15004).FunctionKey();

        AssertLine("x-functions-key=" + key, "x-functions-key=" + Id(RedactionCategories.AzureFunctionKey), RedactionCategories.AzureFunctionKey, "local.settings.txt");
    }

    // ---- case 19: certificate blobs, every context word ----

    /// <summary>§3.2 CRITICAL context words other than "pfx" (Case19 covers it). Each line carries exactly one.</summary>
    [Theory]
    [InlineData("p12")]
    [InlineData("pkcs12")]
    [InlineData("privatekey")]
    [InlineData("private_key")]
    public void Case19_each_critical_context_word_makes_a_der_blob_critical(string word)
    {
        string blob = new FakeSecretFactory(19001).DerBase64();

        RedactionRecord record = AssertLine(word + " = \"" + blob + "\"", word + @" = """ + Id(RedactionCategories.CertificateBlob) + @"""", RedactionCategories.CertificateBlob);
        Assert.Equal(Severity.Critical, record.Severity);
    }

    /// <summary>
    /// §3.2 line-filter words with no row in the A5 table (it has cert, p12, pkcs12 and rawdata). The run
    /// does not start with MII, so only the line-filtered detector can match it. "certificate" contains
    /// "cert", so dropping it from the filter is an equivalent mutant (named in TRACEABILITY.md).
    /// </summary>
    [Theory]
    [InlineData("pfx")]
    [InlineData("privatekey")]
    public void Case19_each_remaining_line_filter_word_enables_the_base64_run_detector(string word)
    {
        string run = "Q" + new FakeSecretFactory(19002).NextAlnum(219);

        AssertLine(word + " = \"" + run + "\"", word + @" = """ + Id(RedactionCategories.CertificateBlob) + @"""", RedactionCategories.CertificateBlob);
    }
}
