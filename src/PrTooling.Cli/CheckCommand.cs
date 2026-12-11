using System.CommandLine;
using PrTooling.Cli.Configuration;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli;

/// <summary>
/// <c>prtool check [owner/repo#n]</c>: the startup check (M0-plan WI-05; PLAN §4.3).
/// Loads <c>allowedRepositories</c>, prints the configuration line, then runs
/// <c>gh --version</c> and <c>gh auth status</c>. With a pull request it also checks that the
/// repository is allowlisted and that gh can read the pull request.
/// </summary>
internal static class CheckCommand
{
    /// <summary>Exit code when gh is missing, not authenticated, times out or fails.</summary>
    public const int PrerequisiteExitCode = 3;

    public static Command Create(Option<string?> configOption, CliHost host, Func<string, string?> getEnvironmentVariable)
    {
        var pullRequest = new Argument<string?>("pull-request")
        {
            Description = "Optional owner/repo#n to check access to. The repository must be on allowedRepositories.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var command = new Command("check", "Check the local configuration and that gh is installed and authenticated.");
        command.Arguments.Add(pullRequest);
        command.SetAction((parseResult, cancellationToken) => RunAsync(
            parseResult.GetValue(configOption),
            parseResult.GetValue(pullRequest),
            host,
            getEnvironmentVariable,
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error,
            cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(
        string? configValue,
        string? pullRequestValue,
        CliHost host,
        Func<string, string?> getEnvironmentVariable,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        PullRequestRef? pullRequest = null;
        if (pullRequestValue is not null && !PullRequestRef.TryParse(pullRequestValue, out pullRequest))
        {
            error.WriteLine($"error: '{LocalConfigException.Printable(pullRequestValue)}' is not a pull request reference; use owner/repo#n.");
            return LocalConfigException.ExitCode;
        }

        LocalConfig config;
        try
        {
            config = CliConfiguration.Load(host, configValue, ConfigKeys.AllowedRepositories);
        }
        catch (LocalConfigException ex)
        {
            error.WriteLine(ex.Message);
            return LocalConfigException.ExitCode;
        }

        // Before the first gh call (threat model T-CR-8).
        error.WriteLine(config.VisibilityLine());

        IReadOnlyList<RepositoryName> allowed = config.AllowedRepositories!;
        if (pullRequest is not null && !allowed.Contains(pullRequest.Repository))
        {
            error.WriteLine(LocalConfigException.Format(
                config.Path,
                LocalConfig.AllowedRepositoriesKey,
                $"{pullRequest.Repository} is not on the list; add it there if prtool may read it"));
            return LocalConfigException.ExitCode;
        }

        string? ghPath = ExecutableResolver.Resolve("gh", getEnvironmentVariable("PATH"));
        var gh = new GhClient(host.ProcessRunner, new GhOptions(ghPath, allowed), new InterimStderrRedactor());

        GhStartupResult startup = await GhStartupCheck.RunAsync(gh, cancellationToken).ConfigureAwait(false);
        if (!startup.Ready)
        {
            error.WriteLine("error: " + startup.Message);
            return PrerequisiteExitCode;
        }

        output.WriteLine("ok: " + startup.Message);
        if (pullRequest is null)
        {
            return 0;
        }

        try
        {
            _ = await gh.PrViewJsonAsync(pullRequest, ["number"], cancellationToken).ConfigureAwait(false);
        }
        catch (GhException ex)
        {
            error.WriteLine("error: " + ex.Message);
            return ex.Kind == GhFailureKind.Refused ? LocalConfigException.ExitCode : PrerequisiteExitCode;
        }

        output.WriteLine($"ok: {pullRequest} is readable with gh.");
        return 0;
    }
}
