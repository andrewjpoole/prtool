using PrTooling.GitHub.Processes;
using PrTooling.Llm;

namespace PrTooling.Cli;

/// <summary>
/// What the process gives the CLI. Tests replace it to run commands against a temporary
/// solution root, a fake process runner and a fake HTTP handler, so no real gh or git process
/// starts and no LLM request leaves the machine.
/// </summary>
/// <param name="StartDirectory">Where the configuration solution-root search starts (production: AppContext.BaseDirectory).</param>
/// <param name="CurrentDirectory">Used only to make a relative <c>--config</c> value absolute, never to find the file.</param>
/// <param name="ProcessRunner">Starts gh (and, from WI-07, git).</param>
internal sealed record CliHost(string StartDirectory, Func<string> CurrentDirectory, IProcessRunner ProcessRunner)
{
    public static CliHost Default { get; } = new(AppContext.BaseDirectory, Directory.GetCurrentDirectory, new ProcessRunner());

    /// <summary>The LLM transport (production: <see cref="LlmHttp.CreatePrimaryHandler"/>, no redirects, default TLS validation).</summary>
    public Func<HttpMessageHandler> LlmHandler { get; init; } = LlmHttp.CreatePrimaryHandler;

    /// <summary>LLM timeouts and retry budget.</summary>
    public LlmClientOptions LlmOptions { get; init; } = LlmClientOptions.Default;

    /// <summary>Where <c>llm ping</c> gets its redactor. Pending until WI-07s-a (fails closed).</summary>
    public IPingRedactorSource PingRedactors { get; init; } = PendingPingRedactorSource.Instance;
}
