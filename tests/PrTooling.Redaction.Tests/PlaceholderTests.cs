using System.Reflection;
using static PrTooling.Redaction.Tests.TestRedaction;

namespace PrTooling.Redaction.Tests;

/// <summary>
/// Existing placeholders in the input (redaction-spec §2, §3.7; Galadriel decision item 4):
/// Faramir B3 (only the closed category set is a placeholder; only text wholly inside placeholders is
/// allowlisted) and Elrond R1 (c) (line-context rules ignore placeholders).
/// </summary>
public sealed class PlaceholderTests
{
    private const string JwtPlaceholder = "[[REDACTED:JWT:0123abcd]]";

    public static TheoryData<string> AllCategories() => [.. RedactionCategories.All];

    [Fact]
    public void B3a_the_category_set_is_every_category_constant()
    {
        string[] constants = typeof(RedactionCategories)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(constants, RedactionCategories.All.Order(StringComparer.Ordinal));
        Assert.All(constants, c => Assert.Matches("^[A-Z0-9_]+$", c));
    }

    [Theory]
    [MemberData(nameof(AllCategories))]
    public void B3a_a_placeholder_of_each_category_is_recognised_and_kept(string category)
    {
        string placeholder = $"[[REDACTED:{category}:0123abcd]]";

        Assert.True(Placeholder.IsPlaceholder(placeholder));
        RedactedText result = RedactFile($"v = \"{placeholder}\" and amqp://user:{placeholder}@host.example/");
        Assert.Equal($"v = \"{placeholder}\" and amqp://user:{placeholder}@host.example/", result.Text);
        Assert.Empty(result.Records);
    }

    [Theory]
    [InlineData("NOT_A_CATEGORY")]
    [InlineData("JWTX")]
    [InlineData("XJWT")]
    [InlineData("4929123412341234")]
    public void B3a_a_placeholder_shape_with_an_unknown_category_is_not_a_placeholder(string category) =>
        Assert.False(Placeholder.IsPlaceholder($"[[REDACTED:{category}:0123abcd]]"));

    [Fact]
    public void B3a_an_access_key_id_in_the_category_field_is_redacted()
    {
        // Faramir probe P1.
        string aws = new FakeSecretFactory(500).AwsAccessKey();
        string text = $"var k = \"[[REDACTED:{aws}:0123abcd]]\";";

        RedactedText result = RedactFile(text);

        Assert.DoesNotContain(aws, result.Text, StringComparison.Ordinal);
        Assert.Equal(RedactionCategories.AwsAccessKey, Assert.Single(result.Records).Category);
        Assert.Equal(result.Text, RedactFile(result.Text).Text);
    }

    [Fact]
    public void B3a_a_value_shaped_like_a_placeholder_with_an_unknown_category_is_not_allowlisted()
    {
        string fake = "[[REDACTED:NOT_A_CATEGORY:0123abcd]]";

        RedactedText result = RedactFile($"amqp://user:{fake}@host.example/");

        Assert.DoesNotContain(fake, result.Text, StringComparison.Ordinal);
        Assert.Equal(RedactionCategories.UrlCredentials, Assert.Single(result.Records).Category);
    }

    [Fact]
    public void B3a_an_unknown_category_name_does_not_mask_line_context()
    {
        // "CERTIFICATE" is not a category, so the text is line context and satisfies the "cert" filter.
        string blob = Base64Run(501);

        RedactedText result = RedactFile("[[REDACTED:CERTIFICATE:0123abcd]] " + blob);

        Assert.DoesNotContain(blob, result.Text, StringComparison.Ordinal);
        Assert.Equal(RedactionCategories.CertificateBlob, Assert.Single(result.Records).Category);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void B3b_a_url_password_next_to_a_placeholder_is_redacted(bool passwordAfter)
    {
        // Faramir probe P2 and P2b.
        string password = new FakeSecretFactory(502).NextAlnum(20);
        string text = passwordAfter
            ? $"amqp://user:{JwtPlaceholder}{password}@host.example/"
            : $"amqp://user:{password}{JwtPlaceholder}@host.example/";

        RedactedText result = RedactFile(text);

        Assert.DoesNotContain(password, result.Text, StringComparison.Ordinal);
        Assert.Contains(JwtPlaceholder, result.Text, StringComparison.Ordinal);
        RedactionRecord record = Assert.Single(result.Records);
        Assert.Equal(RedactionCategories.UrlCredentials, record.Category);
        Assert.Equal($"[[REDACTED:{record.Category}:{record.PlaceholderId}]]", result.Text[(record.StartCol - 1)..(record.EndCol - 1)]);
        Assert.Equal(result.Text, RedactFile(result.Text).Text);
    }

    [Fact]
    public void B3b_a_token_adjacent_to_a_placeholder_is_redacted()
    {
        // Faramir probe P3.
        string token = new FakeSecretFactory(503).GitHubToken();

        RedactedText result = RedactFile(JwtPlaceholder + token);

        Assert.Equal(JwtPlaceholder + $"[[REDACTED:GITHUB_TOKEN:{Assert.Single(result.Records).PlaceholderId}]]", result.Text);
    }

    [Fact]
    public void B3b_a_span_wholly_inside_placeholders_is_dropped()
    {
        string text = $"amqp://user:{JwtPlaceholder}@host.example/ amqp://user:{JwtPlaceholder}[[REDACTED:AWS_ACCESS_KEY:89abcdef]]@host.example/";

        RedactedText result = RedactFile(text);

        Assert.Equal(text, result.Text);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void B3b_parts_on_both_sides_of_a_placeholder_are_redacted_separately()
    {
        var fakes = new FakeSecretFactory(504);
        string before = fakes.NextAlnum(12), after = fakes.NextAlnum(12);

        RedactedText result = RedactFile($"amqp://user:{before}{JwtPlaceholder}{after}@host.example/");

        Assert.Matches(@"^amqp://user:\[\[REDACTED:URL_CREDENTIALS:[0-9a-f]{8}\]\]\[\[REDACTED:JWT:0123abcd\]\]\[\[REDACTED:URL_CREDENTIALS:[0-9a-f]{8}\]\]@host\.example/$", result.Text);
        Assert.Equal(2, result.Records.Count);
        Assert.Equal(result.Text, RedactFile(result.Text).Text);
    }

    [Fact]
    public void R1_an_existing_certificate_placeholder_does_not_satisfy_the_cert_line_filter()
    {
        // Elrond's probe: without masking, "CERTIFICATE_BLOB" matches the "cert" filter and the run is redacted.
        string text = "[[REDACTED:CERTIFICATE_BLOB:0123abcd]] " + Base64Run(505);

        RedactedText result = RedactFile(text);

        Assert.Equal(text, result.Text);
        Assert.Empty(result.Records);
    }

    [Fact]
    public void R1_an_existing_private_key_placeholder_does_not_raise_certificate_severity()
    {
        // Without masking, "PRIVATE_KEY" matches the critical-context words and the DER blob becomes CRITICAL.
        string der = new FakeSecretFactory(506).DerBase64(220);

        RedactionRecord record = Assert.Single(RedactFile($"[[REDACTED:PRIVATE_KEY:0123abcd]] blob = \"{der}\"").Records);

        Assert.Equal((RedactionCategories.CertificateBlob, Severity.Info), (record.Category, record.Severity));
    }

    /// <summary>A 220-character base64 run that no detector matches on its own (no <c>MII</c> start, no <c>==</c>).</summary>
    private static string Base64Run(int seed) => "Q" + new FakeSecretFactory(seed).NextAlnum(219);
}
