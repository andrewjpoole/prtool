using static PrTooling.Redaction.Tests.Spec.SpecCase;

namespace PrTooling.Redaction.Tests.Spec;

/// <summary>
/// WI-R3b: redaction-spec §8 case 18 (§3.4 keyword assignments, <c>GENERIC_SECRET</c>, HIGH). One row
/// per keyword alternative, operator, quote form and guard (RA-2). Quoted values stay under 32
/// characters so §3.5 cannot fire on them. Rows marked "amendment 1fe7872" follow Galadriel's pending
/// §3.4 wording; on main the literal guard text gives the opposite result (see TRACEABILITY.md notes).
/// </summary>
public sealed class KeywordAssignmentCaseTests
{
    private const string Alnum = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    private static RedactionRecord Generic(int seed, string before, string value, string after) =>
        AssertOne(seed, before, value, after, RedactionCategories.GenericSecret, Severity.High, RedactionDetectorIds.KeywordAssignment);

    // ---- the §8 case 18 clauses ----

    [Fact]
    public void Case18_string_password_literal_is_redacted()
    {
        string value = "hunt" + "er2"; // the spec's example, assembled so no source line is a credential

        Generic(18001, "string password = \"", value, "\";");
    }

    [Fact]
    public void Case18_negative_options_client_secret_from_configuration_is_kept() =>
        AssertKept(18002, "options.ClientSecret = configuration[\"X\"];");

    [Fact]
    public void Case18_negative_property_declaration_without_a_value_is_kept() =>
        AssertKept(18003, "public string ClientSecret { get; set; }");

    [Theory]
    [InlineData("${CLIENT_SECRET}")]
    [InlineData("<your-secret>")]
    public void Case18_negative_placeholder_values_are_kept(string value) =>
        AssertKept(18004, "\"ClientSecret\": \"" + value + "\"");

    // ---- RA-2: each keyword alternative on its own ----

    [Theory]
    [InlineData("secret")]
    [InlineData("password")]
    [InlineData("passwd")]
    [InlineData("pwd")]
    [InlineData("token")]
    [InlineData("api_key")]
    [InlineData("api-key")]
    [InlineData("apikey")]
    [InlineData("access_key")]
    [InlineData("accesskey")]
    [InlineData("private_key")]
    [InlineData("privatekey")]
    [InlineData("client_secret")]
    [InlineData("signing_key")]
    [InlineData("signingkey")]
    [InlineData("hmac_key")]
    [InlineData("hmackey")]
    [InlineData("credential")]
    [InlineData("conn_str")]
    [InlineData("connstr")]
    [InlineData("connection_string")]
    [InlineData("connectionstring")]
    [InlineData("connstring")]
    public void Case18_each_keyword_alternative_is_a_key(string keyword)
    {
        int seed = 18100 + keyword.Length;
        string value = new FakeSecretFactory(seed).NextAlnum(12);

        Generic(seed, $"var {keyword} = \"", value, "\";");
    }

    [Theory]
    [InlineData("DbAdmin.Password-1 = \"", "\";")] // key prefix and suffix characters [A-Za-z0-9_.-]
    [InlineData("PASSWORD = \"", "\";")] // [i]
    [InlineData("\"ClientSecret\": \"", "\"")] // JSON: closing quote after the key, ':' operator
    [InlineData("token: '", "'")] // YAML, single quote
    [InlineData("Token => \"", "\";")] // '=>' operator
    [InlineData("token := \"", "\"")] // ':=' operator
    [InlineData("string password = @\"", "\";")] // verbatim string
    [InlineData("const token = `", "`;")] // backtick
    [InlineData("password=\"", "\"")] // no spaces
    public void Case18_each_operator_and_quote_form_is_recognised(string before, string after)
    {
        const int seed = 18200;
        string value = new FakeSecretFactory(seed).NextAlnum(12);

        Generic(seed, before, value, after);
    }

    // ---- quoted guard: 6+ characters and not allowlisted ----

    [Fact]
    public void Case18_quoted_value_of_six_characters_is_redacted()
    {
        const int seed = 18300;
        Generic(seed, "password = \"", new FakeSecretFactory(seed).NextAlnum(6), "\";");
    }

    [Fact]
    public void Case18_negative_quoted_value_of_five_characters_is_kept()
    {
        const int seed = 18301;
        AssertKept(seed, "password = \"" + new FakeSecretFactory(seed).NextAlnum(5) + "\";");
    }

    [Theory]
    [InlineData("{{CLIENT_SECRET}}")]
    [InlineData("#{ClientSecret}#")]
    [InlineData("%CLIENT_SECRET%")]
    [InlineData("__CLIENT_SECRET__")]
    [InlineData("changeme")]
    [InlineData("CHANGEME")]
    [InlineData("change_me")]
    [InlineData("replace_me")]
    [InlineData("your-secret-here")]
    [InlineData("placeholder")]
    [InlineData("redacted")]
    [InlineData("example")]
    [InlineData("SAS_KEY_VALUE")]
    [InlineData("xxxxxxxx")]
    [InlineData("********")]
    [InlineData("[[REDACTED:GENERIC_SECRET:0123abcd]]")]
    public void Case18_negative_each_allowlisted_quoted_value_is_kept(string value) =>
        AssertKept(18310, "\"ClientSecret\": \"" + value + "\",");

    [Fact]
    public void Case18_a_value_that_only_contains_an_allowlisted_word_is_redacted()
    {
        const int seed = 18311;
        Generic(seed, "\"ClientSecret\": \"", "changeme" + new FakeSecretFactory(seed).NextAlnum(4), "\",");
    }

    // ---- unquoted guard: not an identifier, no call or index, 8+ characters, entropy >= 3.0 ----

    [Fact]
    public void Case18_unquoted_env_value_with_entropy_is_redacted()
    {
        // Starts with a digit, so it is not an identifier under either reading of the guard.
        const int seed = 18400;
        string value = "7" + new FakeSecretFactory(seed).Chars(Alnum + "+/", 15);

        Generic(seed, "API_KEY=", value, string.Empty);
    }

    [Theory]
    [InlineData("token = configuration;")] // identifier
    [InlineData("secret = options.ClientSecret;")] // member access
    [InlineData("password = _settings.Database.Password;")] // member access, leading underscore
    public void Case18_negative_unquoted_identifiers_and_member_access_are_kept(string line) =>
        AssertKept(18401, line);

    [Fact]
    public void Case18_unquoted_value_with_entropy_exactly_3_is_redacted()
    {
        // Eight distinct characters: Shannon entropy is exactly 3.0 bits per character (>= 3.0).
        const string value = "1abcdefg";
        Assert.Equal(3.0, Entropy(value), 12);

        Generic(18402, "token=", value, string.Empty);
    }

    [Fact]
    public void Case18_negative_unquoted_value_with_entropy_below_3_is_kept()
    {
        // Eight characters, seven distinct: 2.75 bits per character.
        const string value = "1abcdefa";
        Assert.True(Entropy(value) < 3.0);

        AssertKept(18403, "token=" + value);
    }

    [Fact]
    public void Case18_negative_long_low_entropy_unquoted_value_is_kept() =>
        AssertKept(18404, "password=12121212121212");

    // ---- 1.1.0 (1fe7872 as corrected by Faramir in e90104c): differ from the literal 1.0.0 text ----

    [Theory]
    [InlineData("token = ReadToken(path);")]
    [InlineData("apiKey = vault.GetSecret(name);")]
    [InlineData("apiKey = GetSecret(\"X\");")]
    [InlineData("secret = config[key];")]
    public void Case18_negative_unquoted_call_or_index_with_no_digit_is_kept(string line) =>
        // 1.0.0 skipped on "the next character after the value is ( or [", but the value group can
        // hold '(' and '[', so these were redacted literally. 1.1.0 matches the whole value instead.
        AssertKept(18500, line);

    [Fact]
    public void Case18_unquoted_letter_first_env_value_with_a_digit_is_redacted()
    {
        // 1.0.0 skipped any letter-first [A-Za-z0-9_.]* value as an identifier (fail open for env files);
        // 1.1.0 skips only identifiers with no digit.
        const int seed = 18501;
        string value = "Kq" + new FakeSecretFactory(seed).NextAlnum(10) + "7";

        Generic(seed, "API_KEY=", value, string.Empty);
    }

    [Theory]
    [InlineData("DB_PASSWORD=", "Summer", "[2024]!")] // Faramir R2: an index-looking value with digits
    [InlineData("password=", "abc", "(Xy7kQ9zP")] // Faramir R2: a call opener that is not followed by an identifier only
    public void Case18_unquoted_value_that_only_starts_like_a_call_or_index_is_redacted(string before, string head, string tail)
    {
        // R2 (e90104c): the call/index skip must cover the whole value and also needs "no digit".
        string value = head + tail;
        Assert.True(Entropy(value) >= 3.0);

        Generic(18502, before, value, string.Empty);
    }
}
