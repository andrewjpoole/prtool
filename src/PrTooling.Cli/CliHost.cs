using PrTooling.GitHub.Processes;

namespace PrTooling.Cli;

/// <summary>
/// What the process gives the CLI. Tests replace it to run commands against a temporary
/// solution root and a fake process runner, so no real gh or git process starts.
/// </summary>
/// <param name="StartDirectory">Where the configuration solution-root search starts (production: AppContext.BaseDirectory).</param>
/// <param name="CurrentDirectory">Used only to make a relative <c>--config</c> value absolute, never to find the file.</param>
/// <param name="ProcessRunner">Starts gh (and, from WI-07, git).</param>
internal sealed record CliHost(string StartDirectory, Func<string> CurrentDirectory, IProcessRunner ProcessRunner)
{
    /// <summary>Where interactive confirmations are read from (production: standard input).</summary>
    public TextReader Input { get; init; } = Console.In;

    public static CliHost Default { get; } = new(AppContext.BaseDirectory, Directory.GetCurrentDirectory, new ProcessRunner());
}
