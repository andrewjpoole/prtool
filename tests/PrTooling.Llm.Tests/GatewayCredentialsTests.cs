namespace PrTooling.Llm.Tests;

/// <summary>
/// WI-08: ANTHROPIC_CUSTOM_HEADERS parsing (threat model T-CR-1, T-CR-5). Every refusal names the
/// variable and never quotes a header name or value (RA-3: unknown shapes are refused).
/// </summary>
public sealed class GatewayCredentialsTests
{
    [Fact]
    public void One_header_is_parsed_and_applied()
    {
        string secret = TestValues.Canary("one");

        GatewayCredentials credentials = GatewayCredentials.Parse($"{TestValues.HeaderName}: {secret}")!;

        using var request = new HttpRequestMessage();
        credentials.ApplyTo(request.Headers);
        Assert.Equal([secret], request.Headers.GetValues(TestValues.HeaderName));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\n\n  \n")]
    public void Several_headers_with_blank_lines_and_crlf_are_parsed(string separator)
    {
        string first = TestValues.Canary("a");
        string second = TestValues.Canary("b");

        GatewayCredentials credentials = GatewayCredentials.Parse($"{TestValues.HeaderName}:{first}{separator}{TestValues.SecondHeaderName}:   {second}\t")!;

        using var request = new HttpRequestMessage();
        credentials.ApplyTo(request.Headers);
        Assert.Equal([first], request.Headers.GetValues(TestValues.HeaderName));
        Assert.Equal([second], request.Headers.GetValues(TestValues.SecondHeaderName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n \r\n\t")]
    public void Unset_or_blank_is_missing(string? value) => Assert.Null(GatewayCredentials.Parse(value));

    /// <summary>One row per refusal rule (RA-2). {v} is replaced by a fresh canary value.</summary>
    public static TheoryData<string, string> MalformedRows { get; } = new()
    {
        { "no colon", "x-gateway-key {v}" },
        { "empty name", ": {v}" },
        { "space in name", "x gateway: {v}" },
        { "separator in name", "x(gateway): {v}" },
        { "non-ASCII name", "x-gatewäy: {v}" },
        { "empty value", "x-gateway-key:   " },
        { "NUL in value", "x-gateway-key: {v}\0" },
        { "CR inside value", "x-gateway-key: {v}\rinjected: 1" },
        { "other control in value", "x-gateway-key: {v}\u0007" },
        { "DEL in value", "x-gateway-key: {v}\u007F" },
        { "non-ASCII value", "x-gateway-key: {v}é" },
        { "duplicate name", "x-gateway-key: {v}\nx-gateway-key: {v}" },
        { "duplicate name, other case", "x-gateway-key: {v}\nX-Gateway-Key: {v}" },
        { "Proxy- prefix", "Proxy-Authorization: {v}" },
        { "Proxy- prefix, other case", "proxy-anything: {v}" },
        { "valid line then malformed line", "x-gateway-key: {v}\nmalformed {v}" },
    };

    [Theory]
    [MemberData(nameof(MalformedRows))]
    public void Malformed_values_are_refused_without_quoting(string rule, string template)
    {
        _ = rule;
        string secret = TestValues.Canary("m");

        LlmException ex = Assert.Throws<LlmException>(() => GatewayCredentials.Parse(template.Replace("{v}", secret, StringComparison.Ordinal)));

        AssertSafeRefusal(ex, secret);
    }

    /// <summary>RA-2: one row per reserved name, listed here independently of the implementation's set.</summary>
    public static TheoryData<string> ReservedNames { get; } = new(
        "Host", "Content-Length", "Content-Type", "Content-Encoding", "Transfer-Encoding", "Connection",
        "Keep-Alive", "Upgrade", "Expect", "TE", "Trailer", "anthropic-version", "HOST", "anthropic-VERSION");

    [Theory]
    [MemberData(nameof(ReservedNames))]
    public void Reserved_header_names_are_refused(string name)
    {
        string secret = TestValues.Canary("r");

        LlmException ex = Assert.Throws<LlmException>(() => GatewayCredentials.Parse($"{name}: {secret}"));

        AssertSafeRefusal(ex, secret);
        if (name.Length > 2)
        {
            // "TE" occurs inside ordinary words of the fixed message, so it cannot be checked this way.
            Assert.DoesNotContain(name, ex.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void The_reserved_set_has_exactly_the_listed_members()
    {
        // Guards the test list itself: a member added to the implementation needs a row above.
        string[] expected = ReservedNames.Select(r => (string)r.Data).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.True(GatewayCredentials.ReservedNames.SetEquals(expected));
    }

    [Fact]
    public void At_most_32_headers_are_accepted()
    {
        string Lines(int count) => string.Join("\n", Enumerable.Range(0, count).Select(i => $"x-h{i}: v{i}"));

        Assert.NotNull(GatewayCredentials.Parse(Lines(GatewayCredentials.MaxHeaders)));
        AssertSafeRefusal(Assert.Throws<LlmException>(() => GatewayCredentials.Parse(Lines(GatewayCredentials.MaxHeaders + 1))), "v32");
    }

    [Fact]
    public void At_most_16_KiB_is_accepted()
    {
        string prefix = TestValues.HeaderName + ": ";
        string atLimit = prefix + new string('a', GatewayCredentials.MaxTotalLength - prefix.Length);

        Assert.NotNull(GatewayCredentials.Parse(atLimit));
        AssertSafeRefusal(Assert.Throws<LlmException>(() => GatewayCredentials.Parse(atLimit + "a")), "aaaaaaaa");
    }

    [Fact]
    public void ToString_is_constant_and_reveals_nothing()
    {
        string secret = TestValues.Canary("s");
        GatewayCredentials credentials = GatewayCredentials.Parse($"{TestValues.HeaderName}: {secret}")!;

        Assert.Equal("GatewayCredentials", credentials.ToString());
        Assert.Equal("LlmSettings", TestValues.Settings(secret).ToString());
    }

    [Fact]
    public void The_type_exposes_no_public_member_that_could_print_the_values()
    {
        Type type = typeof(GatewayCredentials);
        Assert.False(type.IsPublic);
        Assert.Empty(type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance));
        Assert.Null(type.GetMethod("<Clone>$"));
    }

    private static void AssertSafeRefusal(LlmException ex, string secret)
    {
        Assert.Equal(LlmFailureKind.MalformedEnvironment, ex.Kind);
        Assert.Contains(LlmEnvironment.CustomHeadersVariable, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TestValues.HeaderName, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', ex.Message);
        Assert.Null(ex.InnerException);
    }
}
