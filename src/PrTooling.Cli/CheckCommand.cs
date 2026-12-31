using System.CommandLine;
using PrTooling.Cli.Configuration;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli;

/// <summary>
/// <c>prtool check [owner/repo#n]</c>: the startup check (M0-plan WI-05; PLAN §4.3).
/// Runs <c>gh --version</c> and <c>gh auth status</c>. With a pull request it also checks that gh can read it
/// (any pull request the signed-in gh user can read; there is no repository allowlist).
/// </summary>
internal static class CheckCommand
{
    /// <summary>Exit code when gh is missing, not authenticated, times out or fails.</summary>
    public const int PrerequisiteExitCode = 3;

    public static Command Create(CliHost host, Func<string, string?> getEnvironmentVariable)
    {
        var pullRequest = new Argument<string?>("pull-request")
        {
            Description = "Optional owner/repo#n to check access to.",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var command = new Command("check", "Check the local configuration and that gh is installed and authenticated.");
        command.Arguments.Add(pullRequest);
        command.SetAction((parseResult, cancellationToken) => RunAsync(
            parseResult.GetValue(pullRequest),
            host,
            getEnvironmentVariable,
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error,
            cancellationToken));
        return command;
    }

    internal static async Task<int> RunAsync(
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

        string? ghPath = ExecutableResolver.Resolve("gh", getEnvironmentVariable("PATH"));
        var gh = new GhClient(host.ProcessRunner, new GhOptions(ghPath), new InterimStderrRedactor());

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
