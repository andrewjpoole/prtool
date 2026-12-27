using System.CommandLine;
using System.CommandLine.Invocation;
using System.Reflection;

namespace PrTooling.Cli;

/// <summary>
/// The prtool command tree: <c>--version</c>, <c>--help</c>, the <c>--otel</c> and
/// <c>--config</c> switches, <c>check</c> (WI-05), <c>fetch</c> (WI-07), <c>purge</c> (WI-06), <c>validate</c> (WI-04), <c>hunks</c>, <c>coverage</c> and <c>story path</c> (Exp 1), <c>files fetch</c>, <c>files list</c>, <c>files show</c> and <c>rabbit-hole add/remove/list</c> (rabbit holes).
/// Other commands arrive with their work items.
/// </summary>
internal static class CliApp
{
    public static Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<string, string?> getEnvironmentVariable) =>
        RunAsync(args, output, error, getEnvironmentVariable, CliHost.Default);

    public static async Task<int> RunAsync(
        string[] args,
        TextWriter output,
        TextWriter error,
        Func<string, string?> getEnvironmentVariable,
        CliHost host)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentNullException.ThrowIfNull(host);

        Option<string?> otelOption = CreateOtelOption();
        Option<string?> configOption = CreateConfigOption();
        RootCommand root = BuildRootCommand(otelOption, configOption);
        root.Subcommands.Add(CheckCommand.Create(configOption, host, getEnvironmentVariable));
        root.Subcommands.Add(Fetch.FetchCommand.Create(configOption, host, getEnvironmentVariable));
        root.Subcommands.Add(PurgeCommand.Create(host));
        root.Subcommands.Add(ValidateCommand.Create(host));
        root.Subcommands.Add(Authoring.HunksCommand.Create(host));
        root.Subcommands.Add(Authoring.ShowCommand.Create(host));
        root.Subcommands.Add(Authoring.CoverageCommand.Create(host));
        root.Subcommands.Add(Stories.StoryCommand.Create(host));
        root.Subcommands.Add(Stories.ServeCommand.Create(host));
        root.Subcommands.Add(Files.FilesCommand.Create(host, getEnvironmentVariable));
        root.Subcommands.Add(Stories.RabbitHoleCommand.Create(host));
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

        // validate, coverage and hunks keep 1 for a finding (violations, not covered, unknown id), so their
        // usage errors (parse errors included) exit 2.
        if (parseResult.Errors.Count > 0
            && (parseResult.CommandResult.Command.Name is ValidateCommand.Name or Authoring.CoverageCommand.Name or Authoring.HunksCommand.Name or Authoring.ShowCommand.Name or Stories.StoryCommand.PathName or Stories.StoryRenderCommand.Name or Stories.RabbitHoleCommand.Name
                || IsFilesCommand(parseResult.CommandResult.Command)
                || IsUnder(parseResult.CommandResult.Command, Stories.RabbitHoleCommand.Name)))
        {
            exitCode = ValidateCommand.UsageExitCode;
        }

        activity?.SetTag("prtool.exit_code", exitCode);
        return exitCode;
    }

    /// <summary><c>files</c>, <c>files fetch</c> and <c>files list</c> (the top-level <c>fetch</c> keeps its own codes).</summary>
    private static bool IsFilesCommand(Command command) =>
        command.Name == Files.FilesCommand.Name || command.Parents.OfType<Command>().Any(p => p.Name == Files.FilesCommand.Name);

    private static bool IsUnder(Command command, string name) =>
        command.Name == name || command.Parents.OfType<Command>().Any(p => p.Name == name);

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

    private static Option<string?> CreateConfigOption() => new(Configuration.CliConfiguration.OptionName)
    {
        Description = "Path to the local configuration file. Default: prtool.local.json in the prtool solution root. "
            + "The default never comes from the current directory or an environment variable; a relative --config path is resolved against the current directory.",
        Recursive = true,
    };

    internal static string Version =>
        typeof(CliApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(CliApp).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    private static RootCommand BuildRootCommand(Option<string?> otelOption, Option<string?> configOption)
    {
        var root = new RootCommand("prtool: PR story tooling (M0). Review aid only; not regulatory guidance.");
        root.Options.Add(otelOption);
        root.Options.Add(configOption);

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
