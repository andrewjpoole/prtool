namespace PrTooling.Cli.Tests;

public sealed class CliTelemetryTests
{
    [Fact]
    public void Default_run_configures_no_exporter_and_no_sdk_provider()
    {
        using var error = new StringWriter();

        TelemetryOptions options = CliTelemetry.Resolve(otelMode: null, otlpEndpoint: null, error);

        Assert.False(options.AnyExporter);
        Assert.Null(CliTelemetry.Start(options));
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public void Console_mode_enables_the_console_exporter_only()
    {
        using var error = new StringWriter();

        TelemetryOptions options = CliTelemetry.Resolve(CliTelemetry.ConsoleMode, otlpEndpoint: null, error);

        Assert.True(options.Console);
        Assert.Null(options.OtlpEndpoint);
        using IDisposable? providers = CliTelemetry.Start(options);
        Assert.NotNull(providers);
    }

    [Theory]
    [InlineData("http://localhost:4317")]
    [InlineData("http://127.0.0.1:4317")]
    [InlineData("https://[::1]:4318")]
    public void Loopback_otlp_endpoint_is_accepted(string endpoint)
    {
        using var error = new StringWriter();

        TelemetryOptions options = CliTelemetry.Resolve(otelMode: null, endpoint, error);

        Assert.Equal(new Uri(endpoint), options.OtlpEndpoint);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Theory]
    [InlineData("https://collector.example.invalid:4317")]
    [InlineData("http://10.0.0.5:4317")]
    [InlineData("ftp://localhost/x")]
    [InlineData("not a url")]
    public void Non_loopback_or_malformed_otlp_endpoint_is_ignored_without_echoing_it(string endpoint)
    {
        using var error = new StringWriter();

        TelemetryOptions options = CliTelemetry.Resolve(otelMode: null, endpoint, error);

        Assert.Null(options.OtlpEndpoint);
        Assert.Contains(CliTelemetry.OtlpEndpointVariable, error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(endpoint, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Otlp_endpoint_with_user_info_is_ignored()
    {
        // Built at runtime so no credential-shaped URL literal sits in source (redaction-spec §8).
        string userInfo = string.Concat("u", ":", Guid.NewGuid().ToString("N"));
        string endpoint = $"http://{userInfo}@localhost:4317";
        using var error = new StringWriter();

        TelemetryOptions options = CliTelemetry.Resolve(otelMode: null, endpoint, error);

        Assert.Null(options.OtlpEndpoint);
        Assert.DoesNotContain(userInfo, error.ToString(), StringComparison.Ordinal);
    }
}
