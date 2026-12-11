namespace PrTooling.Llm.Tests;

/// <summary>
/// WI-08: the base URL policy (threat model T-CR-4) and the environment reader (T-CR-5). The policy is
/// checked on <see cref="Uri"/>, the type HttpClient connects with (RA-4), so each row is parsed by the
/// same engine that would send the request.
/// </summary>
public sealed class LlmEnvironmentTests
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase) { TestValues.Host, "localhost", "127.0.0.1", "10.0.0.1" };

    /// <summary>Base URLs that are allowed (allowlist: gateway.example.net, localhost, 127.0.0.1, 10.0.0.1).</summary>
    public static TheoryData<string> AllowedUrls { get; } = new(
        "https://gateway.example.net",
        "https://gateway.example.net/",
        "https://gateway.example.net:8443/litellm",
        "https://GATEWAY.Example.NET",
        "http://localhost:4000",
        "http://127.0.0.1:4000",
        "https://localhost");

    [Theory]
    [MemberData(nameof(AllowedUrls))]
    public void Allowed_base_urls(string url) => Assert.Null(LlmEndpointPolicy.Refusal(new Uri(url), Allowed));

    /// <summary>One row per refusal rule (RA-2), with the rule each row isolates.</summary>
    public static TheoryData<string, string> RefusedUrls { get; } = new()
    {
        { "host not allowlisted", "https://elsewhere.example.org" },
        { "allowlisted name as a subdomain prefix", "https://gateway.example.net.elsewhere.example.org" },
        { "allowlisted name as a suffix", "https://evilgateway.example.net" },
        { "parent of allowlisted name", "https://example.net" },
        { "trailing-dot host", "https://gateway.example.net./" },
        { "user information before the host", "https://gateway.example.net@elsewhere.example.org/" },
        { "user information on an allowlisted host", "https://user:pw@gateway.example.net/" },
        { "query", "https://gateway.example.net/?key=1" },
        { "fragment", "https://gateway.example.net/#f" },
        { "plain http, non-loopback name", "http://gateway.example.net" },
        { "plain http, non-loopback address", "http://10.0.0.1" },
        { "scheme ftp", "ftp://gateway.example.net" },
        { "scheme ws", "ws://gateway.example.net" },
        { "scheme wss", "wss://gateway.example.net" },
        { "scheme file", "file://gateway.example.net/x" },
        { "IDN look-alike (Cyrillic a)", "https://gаteway.example.net" },
        { "IPv6 loopback (never allowlistable)", "http://[::1]:4000" },
        { "direct provider host", "https://api.anthropic.com" },
    };

    [Theory]
    [MemberData(nameof(RefusedUrls))]
    public void Refused_base_urls(string rule, string url)
    {
        _ = rule;
        Assert.NotNull(LlmEndpointPolicy.Refusal(new Uri(url), Allowed));
    }

    [Fact]
    public void An_internationalised_host_is_compared_in_its_punycode_form()
    {
        // The loader accepts only ASCII labels, so an IDN gateway is allowlisted as punycode; the
        // policy must compare Uri.IdnHost (what the resolver uses), not the Unicode Uri.Host.
        const string Unicode = "gаteway.example.net";
        string punycode = new System.Globalization.IdnMapping().GetAscii(Unicode);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { punycode };

        Assert.Null(LlmEndpointPolicy.Refusal(new Uri($"https://{Unicode}/"), allowed));
        Assert.Null(LlmEndpointPolicy.Refusal(new Uri($"https://{punycode}/"), allowed));
    }

    [Fact]
    public void Http_to_an_allowlisted_non_loopback_host_is_refused_for_the_scheme_not_the_host()
    {
        // Isolates the loopback rule: the host is on the list, so only the scheme rule can refuse it.
        Assert.Contains("loopback", LlmEndpointPolicy.Refusal(new Uri("http://gateway.example.net"), Allowed), StringComparison.Ordinal);
    }

    /// <summary>RA-2: one row per loopback member and the near misses.</summary>
    [Theory]
    [InlineData("localhost", true)]
    [InlineData("LOCALHOST", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.255.0.9", true)]
    [InlineData("128.0.0.1", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("localhost.example.net", false)]
    [InlineData("::1", false)]
    [InlineData("0.0.0.0", false)]
    public void Loopback_is_localhost_or_127_slash_8(string host, bool expected) => Assert.Equal(expected, LlmEndpointPolicy.IsLoopback(host));

    [Fact]
    public void A_valid_environment_is_read()
    {
        string secret = TestValues.Canary("env");

        LlmSettings settings = TestValues.Settings(secret, "https://gateway.example.net/base/");

        Assert.Equal(new Uri("https://gateway.example.net/base/"), settings.BaseUri);
        Assert.Equal(TestValues.Model, settings.Model);
        Assert.True(settings.AllowedHosts.SetEquals(TestValues.AllowedHosts));
    }

    public static TheoryData<string, string?, LlmFailureKind> EnvironmentRows { get; } = new()
    {
        { "base URL unset", null, LlmFailureKind.MissingEnvironment },
        { "base URL blank", "  ", LlmFailureKind.MissingEnvironment },
        { "base URL relative (on Unix System.Uri reads it as file:///v1; the scheme rule refuses it)", "/v1", OperatingSystem.IsWindows() ? LlmFailureKind.MalformedEnvironment : LlmFailureKind.Refused },
        { "base URL not a URL", "gateway example", LlmFailureKind.MalformedEnvironment },
        { "backslash-at host trick (System.Uri cannot parse the host)", "https://gateway.example.net\\@elsewhere.example.org/", LlmFailureKind.MalformedEnvironment },
        { "scheme-relative URL", "//gateway.example.net/", LlmFailureKind.Refused },
        { "base URL host not allowlisted", "https://elsewhere.example.org", LlmFailureKind.Refused },
        { "base URL plain http", "http://gateway.example.net", LlmFailureKind.Refused },
    };

    [Theory]
    [MemberData(nameof(EnvironmentRows))]
    public void Base_url_problems_name_the_variable(string rule, string? baseUrl, LlmFailureKind kind)
    {
        _ = rule;
        string secret = TestValues.Canary("env");

        LlmException ex = Assert.Throws<LlmException>(() => TestValues.Settings(secret, baseUrl));

        Assert.Equal(kind, ex.Kind);
        Assert.Contains(LlmEnvironment.BaseUrlVariable, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_base_url_carrying_credentials_is_refused_without_quoting_them()
    {
        string secret = TestValues.Canary("userinfo");

        LlmException ex = Assert.Throws<LlmException>(() => TestValues.Settings("v", $"https://user:{secret}@gateway.example.net/"));

        Assert.Equal(LlmFailureKind.Refused, ex.Kind);
        Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_headers_are_reported_as_missing()
    {
        var env = new Dictionary<string, string?> { [LlmEnvironment.BaseUrlVariable] = TestValues.BaseUrl, [LlmEnvironment.ModelVariable] = TestValues.Model };

        LlmException ex = Assert.Throws<LlmException>(() => LlmEnvironment.Read(n => env.GetValueOrDefault(n), TestValues.AllowedHosts));

        Assert.Equal(LlmFailureKind.MissingEnvironment, ex.Kind);
        Assert.Contains(LlmEnvironment.CustomHeadersVariable, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_host_check_runs_before_the_headers_are_parsed()
    {
        // A refused host never reaches the credential parser, so a bad URL plus malformed headers reports the URL.
        var env = new Dictionary<string, string?>
        {
            [LlmEnvironment.BaseUrlVariable] = "https://elsewhere.example.org",
            [LlmEnvironment.CustomHeadersVariable] = "malformed",
            [LlmEnvironment.ModelVariable] = TestValues.Model,
        };

        Assert.Equal(LlmFailureKind.Refused, Assert.Throws<LlmException>(() => LlmEnvironment.Read(n => env.GetValueOrDefault(n), TestValues.AllowedHosts)).Kind);
    }

    [Theory]
    [InlineData("model-a", "model-b", "model-a")]
    [InlineData(null, "model-b", "model-b")]
    [InlineData("  ", "model-b", "model-b")]
    [InlineData(" model-a ", null, "model-a")]
    public void Model_comes_from_ANTHROPIC_MODEL_then_the_sonnet_tier(string? model, string? fallback, string expected)
    {
        Dictionary<string, string?> env = TestValues.Environment("v");
        env[LlmEnvironment.ModelVariable] = model;
        env[LlmEnvironment.DefaultModelVariable] = fallback;
        env["ANTHROPIC_DEFAULT_HAIKU_MODEL"] = "model-haiku";
        env["ANTHROPIC_DEFAULT_OPUS_MODEL"] = "model-opus";

        Assert.Equal(expected, LlmEnvironment.Read(n => env.GetValueOrDefault(n), TestValues.AllowedHosts).Model);
    }

    [Fact]
    public void Other_tiers_are_not_read()
    {
        Dictionary<string, string?> env = TestValues.Environment("v");
        env[LlmEnvironment.ModelVariable] = null;
        env["ANTHROPIC_DEFAULT_HAIKU_MODEL"] = "model-haiku";
        env["ANTHROPIC_DEFAULT_OPUS_MODEL"] = "model-opus";

        LlmException ex = Assert.Throws<LlmException>(() => LlmEnvironment.Read(n => env.GetValueOrDefault(n), TestValues.AllowedHosts));

        Assert.Equal(LlmFailureKind.MissingEnvironment, ex.Kind);
    }

    [Theory]
    [InlineData("model with space")]
    [InlineData("model\u0007")]
    [InlineData("modèle")]
    public void Model_names_must_be_visible_ascii(string model)
    {
        Dictionary<string, string?> env = TestValues.Environment("v");
        env[LlmEnvironment.ModelVariable] = model;

        Assert.Equal(LlmFailureKind.MalformedEnvironment, Assert.Throws<LlmException>(() => LlmEnvironment.Read(n => env.GetValueOrDefault(n), TestValues.AllowedHosts)).Kind);
    }

    [Fact]
    public void Model_names_are_at_most_200_characters()
    {
        Dictionary<string, string?> env = TestValues.Environment("v");
        env[LlmEnvironment.ModelVariable] = new string('m', LlmEnvironment.MaxModelLength);
        Assert.Equal(LlmEnvironment.MaxModelLength, LlmEnvironment.Read(n => env.GetValueOrDefault(n), TestValues.AllowedHosts).Model.Length);

        env[LlmEnvironment.ModelVariable] = new string('m', LlmEnvironment.MaxModelLength + 1);
        Assert.Throws<LlmException>(() => LlmEnvironment.Read(n => env.GetValueOrDefault(n), TestValues.AllowedHosts));
    }

    [Fact]
    public void An_empty_allowlist_is_refused_before_the_environment_is_read()
    {
        var read = new List<string>();

        LlmException ex = Assert.Throws<LlmException>(() => LlmEnvironment.Read(n => { read.Add(n); return null; }, []));

        Assert.Equal(LlmFailureKind.Refused, ex.Kind);
        Assert.Empty(read);
    }

    [Fact]
    public void Only_the_documented_variables_are_read()
    {
        var read = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, string?> env = TestValues.Environment("v");
        env[LlmEnvironment.ModelVariable] = null;
        env[LlmEnvironment.DefaultModelVariable] = TestValues.Model;

        LlmEnvironment.Read(n => { read.Add(n); return env.GetValueOrDefault(n); }, TestValues.AllowedHosts);

        // Listed independently of LlmEnvironment.VariableNames (RA-2).
        Assert.True(read.SetEquals(["ANTHROPIC_BASE_URL", "ANTHROPIC_CUSTOM_HEADERS", "ANTHROPIC_MODEL", "ANTHROPIC_DEFAULT_SONNET_MODEL"]));
        Assert.True(read.SetEquals(LlmEnvironment.VariableNames));
    }
}
