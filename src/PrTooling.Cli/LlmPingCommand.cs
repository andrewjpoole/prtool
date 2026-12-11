using System.CommandLine;
using System.Globalization;
using PrTooling.Cli.Configuration;
using PrTooling.Llm;
using PrTooling.Redaction;

namespace PrTooling.Cli;

/// <summary>
/// <c>prtool llm ping</c> (M0-plan WI-08; PLAN §4.5): the LLM startup check, then one fixed prompt.
/// <list type="number">
/// <item><description>Load <c>llm.allowedHosts</c> through the WI-05 loader and print the configuration line.</description></item>
/// <item><description>Read the environment: base URL present, HTTPS (or loopback http) and allowlisted;
/// credential headers present (printed as "present" only); a model.</description></item>
/// <item><description>Build the redactor from an in-memory key (<see cref="RedactionKey.CreateEphemeral"/>;
/// this command is its only caller) and redact the constant prompt.</description></item>
/// <item><description>Probe reachability with no credentials and no token spend, then send the prompt.</description></item>
/// </list>
/// Exit codes: 0 success; 2 configuration or policy refusal (allowlist, scheme, redirect);
/// 3 a missing prerequisite or a gateway failure. Every failure is one line with no stack trace.
/// </summary>
internal static class LlmPingCommand
{
    public const int PrerequisiteExitCode = 3;

    /// <summary>The fixed, source-free prompt (a compile-time constant). It still goes through the redactor.</summary>
    internal const string PingPrompt = "Reply with the single word: pong";

    internal const int PingMaxOutputTokens = 16;

    public static Command Create(Option<string?> configOption, CliHost host, Func<string, string?> getEnvironmentVariable)
    {
        var ping = new Command("ping", "Check the LLM gateway configuration and send one fixed prompt. Prints the model, latency and tokens.");
        ping.SetAction((parseResult, cancellationToken) => RunAsync(
            parseResult.GetValue(configOption),
            host,
            getEnvironmentVariable,
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error,
            cancellationToken));

        var llm = new Command("llm", "LLM gateway commands.");
        llm.Subcommands.Add(ping);
        return llm;
    }

    internal static async Task<int> RunAsync(
        string? configValue,
        CliHost host,
        Func<string, string?> getEnvironmentVariable,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        LocalConfig config;
        try
        {
            config = CliConfiguration.Load(host, configValue, ConfigKeys.LlmAllowedHosts);
        }
        catch (LocalConfigException ex)
        {
            error.WriteLine(ex.Message);
            return LocalConfigException.ExitCode;
        }

        // Before any LLM request (threat model T-CR-8).
        error.WriteLine(config.VisibilityLine());

        try
        {
            LlmSettings settings = LlmEnvironment.Read(getEnvironmentVariable, config.LlmAllowedHosts!);
            error.WriteLine(
                $"prtool: {LlmEnvironment.BaseUrlVariable} present (host on {LocalConfig.LlmAllowedHostsKey}), "
                + $"{LlmEnvironment.CustomHeadersVariable} present, model {settings.Model}");

            RedactedText prompt;
            using (RedactionKey key = RedactionKey.CreateEphemeral())
            {
                IRedactor redactor = host.PingRedactors.Create(key);
                prompt = redactor.Redact(PingPrompt, new RedactionContext(RedactionInputKind.PromptText));
            }

            using var client = new LlmClient(settings, host.LlmHandler(), host.LlmOptions);
            int probeStatus = await client.ProbeAsync(cancellationToken).ConfigureAwait(false);
            error.WriteLine($"prtool: LLM gateway reachable (HTTP {probeStatus.ToString(CultureInfo.InvariantCulture)}, no credentials sent)");

            LlmCompletion completion = await client.CompleteAsync(prompt, PingMaxOutputTokens, cancellationToken).ConfigureAwait(false);
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"ok: llm ping model={completion.Model} latency={completion.Latency.TotalMilliseconds:0} ms tokens.input={completion.InputTokens} tokens.output={completion.OutputTokens}"));
            return 0;
        }
        catch (LlmException ex)
        {
            error.WriteLine(ex.Message);
            return ex.IsPolicyRefusal ? LocalConfigException.ExitCode : PrerequisiteExitCode;
        }
        catch (PingRedactorUnavailableException ex)
        {
            error.WriteLine(ex.Message);
            return PrerequisiteExitCode;
        }
        catch (RedactionException)
        {
            // Fail closed (redaction-spec §1.1): nothing was sent. The engine's message never quotes input,
            // but there is nothing useful to add from it either.
            error.WriteLine("error: the redactor failed on the ping prompt; nothing was sent.");
            return PrerequisiteExitCode;
        }
#pragma warning disable CA1031 // Last resort: an unexpected exception's message could carry request details, so it is never printed.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            error.WriteLine("error: llm ping failed unexpectedly; no details are printed because they could hold request data.");
            return PrerequisiteExitCode;
        }
    }
}
