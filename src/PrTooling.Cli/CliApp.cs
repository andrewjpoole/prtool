using System.CommandLine;
using System.CommandLine.Invocation;
using System.Reflection;

namespace PrTooling.Cli;

/// <summary>
/// The prtool command tree. M0 WI-01 ships only <c>--version</c>, <c>--help</c> and the
/// <c>--otel</c> switch; commands arrive with their work items.
/// </summary>
internal static class CliApp
{
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<string, string?> getEnvironmentVariable)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);

        Option<string?> otelOption = CreateOtelOption();
        RootCommand root = BuildRootCommand(otelOption);
        ParseResult parseResult = root.Parse(args);

        // On a parse error, invocation prints the error and usage; never read an invalid value (it throws).
        TelemetryOptions telemetryOptions = CliTelemetry.Resolve(
            parseResult.Errors.Count == 0 ? parseResult.GetValue(otelOption) : null,
            getEnvironmentVariable(CliTelemetry.OtlpEndpointVariable),
            error);

        using IDisposable? telemetry = CliTelemetry.Start(telemetryOptions);
        using System.Diagnostics.Activity? activity = CliTelemetry.Source.StartActivity("prtool.command");
        activity?.SetTag("prtool.command", parseResult.CommandResult.Command.Name);

        var configuration = new InvocationConfiguration { Output = output, Error = error };
        int exitCode = await parseResult.InvokeAsync(configuration).ConfigureAwait(false);
        activity?.SetTag("prtool.exit_code", exitCode);
        return exitCode;
    }

    private static Option<string?> CreateOtelOption()
    {
        var option = new Option<string?>("--otel")
        {
            Description = "Export telemetry for this run. 'console' writes spans and metrics to stdout. "
                + "Set OTEL_EXPORTER_OTLP_ENDPOINT (loopback only) to send to a local collector.",
            Recursive = true,
        };
        option.AcceptOnlyFromAmong(CliTelemetry.ConsoleMode);
        return option;
    }

    internal static string Version =>
        typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(CliApp).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    private static RootCommand BuildRootCommand(Option<string?> otelOption)
    {
        var root = new RootCommand("prtool: PR story tooling (M0). Review aid only; not regulatory guidance.");
        root.Options.Add(otelOption);

        // Report this assembly's version, not the entry assembly's (which is the test host under test).
        foreach (Option option in root.Options)
        {
            if (option is VersionOption versionOption)
            {
                versionOption.Action = new PrintVersionAction();
            }
        }

        return root;
    }

    private sealed class PrintVersionAction : SynchronousCommandLineAction
    {
        public override int Invoke(ParseResult parseResult)
        {
            parseResult.InvocationConfiguration.Output.WriteLine(Version);
            return 0;
        }
    }
}
