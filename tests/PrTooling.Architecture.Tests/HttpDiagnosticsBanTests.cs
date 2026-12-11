using System.Diagnostics;

namespace PrTooling.Architecture.Tests;

/// <summary>
/// Faramir WI-08 A1: the in-process <c>HttpHandlerDiagnosticListener</c> hands every
/// <see cref="HttpRequestMessage"/> (credential headers included) to any <see cref="DiagnosticListener"/>
/// subscriber, and the <c>System.Net.Http</c> activity carries <c>url.full</c>. No src assembly may subscribe:
/// no <c>AddHttpClientInstrumentation</c> (any type, matched by name) and no <c>DiagnosticListener.AllListeners</c>.
/// Same compiled-IL scan as <see cref="EphemeralKeyCallerTests"/>; invocation by reflection is not covered.
/// </summary>
public sealed class HttpDiagnosticsBanTests
{
    internal static readonly IlTarget[] Banned =
    [
        new(null, null, "AddHttpClientInstrumentation"),
        new("System.Diagnostics", nameof(DiagnosticListener), "get_" + nameof(DiagnosticListener.AllListeners)),
    ];

    [Fact]
    public void No_src_assembly_subscribes_to_http_diagnostics()
    {
        string[] violations = RepoLayout.SrcProjects.Keys
            .Order(StringComparer.Ordinal)
            .SelectMany(p => Banned.SelectMany(t => EphemeralKeyCallerTests.Callers(LoadedAssemblies.BuildOutputPath(p), t).Select(c => $"{p}: {c} uses {t.Member}")))
            .ToArray();

        Assert.True(violations.Length == 0, $"src must not subscribe to HTTP diagnostics (WI-08 A1): {string.Join("; ", violations)}");
    }

    [Fact]
    public void The_scan_finds_each_banned_member()
    {
        string self = typeof(HttpDiagnosticsBanTests).Assembly.Location;

        Assert.Contains(EphemeralKeyCallerTests.Callers(self, Banned[0]), c => c.EndsWith($"{nameof(HttpDiagnosticsProbe)}::{nameof(HttpDiagnosticsProbe.Instrumentation)}", StringComparison.Ordinal));
        Assert.Contains(EphemeralKeyCallerTests.Callers(self, Banned[1]), c => c.EndsWith($"{nameof(HttpDiagnosticsProbe)}::{nameof(HttpDiagnosticsProbe.Listeners)}", StringComparison.Ordinal));
        Assert.DoesNotContain(EphemeralKeyCallerTests.Callers(self, Banned[1]), c => c.EndsWith($"{nameof(HttpDiagnosticsProbe)}::{nameof(HttpDiagnosticsProbe.Unrelated)}", StringComparison.Ordinal));

        // A name-only target also matches a reference into another assembly (the real OpenTelemetry case).
        Assert.Contains(EphemeralKeyCallerTests.Callers(self, new IlTarget(null, null, Banned[1].Member)), c => c.EndsWith($"{nameof(HttpDiagnosticsProbe)}::{nameof(HttpDiagnosticsProbe.Listeners)}", StringComparison.Ordinal));
    }
}

#pragma warning disable CA1812, CA1822 // Probe shapes exist only to be scanned.
/// <summary>Self-test shapes for <see cref="HttpDiagnosticsBanTests"/>. Never run.</summary>
internal sealed class HttpDiagnosticsProbe
{
    public IObservable<DiagnosticListener> Listeners() => DiagnosticListener.AllListeners;

    public object Instrumentation() => FakeInstrumentation.AddHttpClientInstrumentation(new object());

    public string Unrelated() => new DiagnosticListener("probe").Name;
}

/// <summary>Stands in for the OpenTelemetry extension, which src does not reference.</summary>
internal static class FakeInstrumentation
{
    public static object AddHttpClientInstrumentation(object builder) => builder;
}

#pragma warning restore CA1812, CA1822
