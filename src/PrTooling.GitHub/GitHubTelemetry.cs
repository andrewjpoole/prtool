using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace PrTooling.GitHub;

/// <summary>
/// The assembly's one ActivitySource and one Meter, named after the assembly (ADR-0001 §6).
/// Libraries never configure exporters; only PrTooling.Cli does.
/// </summary>
public static class GitHubTelemetry
{
    public const string Name = "PrTooling.GitHub";

    /// <summary>
    /// The <c>gh.invoke</c> span carries only these tags: no arguments, repository, output,
    /// environment or content (M0-plan WI-05 (c); redaction-spec E5).
    /// </summary>
    public const string SubcommandTag = "gh.subcommand";
    public const string ExitCodeTag = "gh.exit_code";
    public const string DurationTag = "gh.duration_ms";
    public const string OutcomeTag = "gh.outcome";

    internal static readonly ActivitySource Source = new(Name);

    internal static readonly Meter Meter = new(Name);

    internal static readonly Counter<long> Calls = Meter.CreateCounter<long>("gh.calls", description: "gh invocations by subcommand and outcome.");
}
