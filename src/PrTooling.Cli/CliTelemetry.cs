using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace PrTooling.Cli;

/// <summary>Which exporters a run uses. The default is none (ADR-0001 §6).</summary>
internal sealed record TelemetryOptions(bool Console, Uri? OtlpEndpoint)
{
    public static TelemetryOptions None { get; } = new(false, null);

    public bool AnyExporter => Console || OtlpEndpoint is not null;
}

/// <summary>
/// OpenTelemetry wiring for prtool. This is the only place the SDK is configured.
/// With no exporter requested, no SDK provider is created at all.
/// Telemetry never carries prompt or response bodies, file content, headers, tokens or keys (redaction-spec E5).
/// </summary>
internal static class CliTelemetry
{
    public const string Name = "PrTooling.Cli";
    public const string ConsoleMode = "console";
    public const string OtlpEndpointVariable = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>Every PrTooling library's ActivitySource and Meter is named PrTooling.*.</summary>
    public const string SourceWildcard = "PrTooling.*";

    internal static readonly ActivitySource Source = new(Name);

    internal static readonly Meter Meter = new(Name);

    /// <summary>
    /// Resolves the exporters for a run. An OTLP endpoint is used only when it is an absolute
    /// http(s) URI on a loopback host; anything else is ignored with one line on stderr that
    /// names the variable but never echoes its value.
    /// </summary>
    public static TelemetryOptions Resolve(string? otelMode, string? otlpEndpoint, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(error);

        bool console = string.Equals(otelMode, ConsoleMode, StringComparison.Ordinal);
        Uri? endpoint = null;

        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            if (TryParseLoopbackEndpoint(otlpEndpoint, out Uri? parsed))
            {
                endpoint = parsed;
            }
            else
            {
                error.WriteLine($"warning: {OtlpEndpointVariable} is ignored: it must be an http(s) URL on a loopback host.");
            }
        }

        return new TelemetryOptions(console, endpoint);
    }

    /// <summary>Starts the SDK providers, or returns null when no exporter is requested.</summary>
    public static IDisposable? Start(TelemetryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.AnyExporter)
        {
            return null;
        }

        ResourceBuilder resource = ResourceBuilder.CreateDefault()
            .AddService(serviceName: "prtool", serviceVersion: CliApp.Version);

        TracerProviderBuilder tracing = Sdk.CreateTracerProviderBuilder()
            .SetResourceBuilder(resource)
            .AddSource(SourceWildcard);
        MeterProviderBuilder metrics = Sdk.CreateMeterProviderBuilder()
            .SetResourceBuilder(resource)
            .AddMeter(SourceWildcard);

        if (options.Console)
        {
            tracing.AddConsoleExporter();
            metrics.AddConsoleExporter();
        }

        if (options.OtlpEndpoint is { } endpoint)
        {
            tracing.AddOtlpExporter(o => ConfigureOtlp(o, endpoint));
            metrics.AddOtlpExporter(o => ConfigureOtlp(o, endpoint));
        }

        return new Providers(tracing.Build(), metrics.Build());
    }

    internal static bool TryParseLoopbackEndpoint(string value, out Uri? endpoint)
    {
        endpoint = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        bool loopback = string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(uri.Host.Trim('[', ']'), out IPAddress? address) && IPAddress.IsLoopback(address));
        if (!loopback)
        {
            return false;
        }

        endpoint = uri;
        return true;
    }

    private static void ConfigureOtlp(OtlpExporterOptions options, Uri endpoint)
    {
        options.Endpoint = endpoint;
    }

    private sealed class Providers(TracerProvider? tracerProvider, MeterProvider? meterProvider) : IDisposable
    {
        public void Dispose()
        {
            tracerProvider?.Dispose();
            meterProvider?.Dispose();
        }
    }
}
