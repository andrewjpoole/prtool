using System.CommandLine;
using System.Diagnostics;
using PrTooling.Cli.Configuration;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Fetch;

/// <summary>
/// <c>prtool fetch &lt;owner/repo#n&gt; [--force]</c> (M0-plan WI-07): runs the gh startup check, reads
/// the PR through the read-only gh wrapper (and, for a truncated diff, the read-only git fallback),
/// and writes one snapshot under <c>fixtures/raw/</c>. It sends nothing anywhere and runs no
/// secret scan (ADR-0002); scanning the benchmark repository is not prtool's job.
/// Exit codes: 0 written or already up to date, 2 usage or configuration, 3 gh missing or not
/// authenticated, 4 fetch failed closed (nothing written).
/// </summary>
internal static class FetchCommand
{
    public const string Name = "fetch";
    public const int UsageExitCode = LocalConfigException.ExitCode;
    public const int PrerequisiteExitCode = CheckCommand.PrerequisiteExitCode;
    public const int FailedExitCode = 4;

    public static Command Create(Option<string?> configOption, CliHost host, Func<string, string?> getEnvironmentVariable)
    {
        var pullRequest = new Argument<string>("pull-request") { Description = "owner/repo#n. The repository must be on allowedRepositories." };
        var force = new Option<bool>("--force") { Description = "Refetch and replace an existing snapshot." };
        var diffVia = new Option<DiffVia>("--diff-via")
        {
            Description = "auto (default): gh pr diff, then the read-only git fallback if gh refuses or truncates. gh: gh only, never git. git: always the git fallback (for comparing methods).",
            DefaultValueFactory = _ => DiffVia.Auto,
        };
        var command = new Command(Name, "Fetch a pull request and write its snapshot under fixtures/raw/ (author-visible and eval-only partitions).");
        command.Arguments.Add(pullRequest);
        command.Options.Add(force);
        command.Options.Add(diffVia);
        command.SetAction((parseResult, cancellationToken) => RunAsync(
            parseResult.GetValue(configOption),
            parseResult.GetValue(pullRequest)!,
            parseResult.GetValue(force),
            host,
            getEnvironmentVariable,
            parseResult.InvocationConfiguration.Output,
            parseResult.InvocationConfiguration.Error,
            cancellationToken,
            parseResult.GetValue(diffVia)));
        return command;
    }

    internal static async Task<int> RunAsync(
        string? configValue,
        string pullRequestValue,
        bool force,
        CliHost host,
        Func<string, string?> getEnvironmentVariable,
        TextWriter output,
        TextWriter error,
        CancellationToken cancellationToken,
        DiffVia diffVia = DiffVia.Auto)
    {
        using Activity? activity = CliTelemetry.Source.StartActivity("prtool.fetch");
        if (!PullRequestRef.TryParse(pullRequestValue, out PullRequestRef? pullRequest))
        {
            error.WriteLine($"error: '{LocalConfigException.Printable(pullRequestValue)}' is not a pull request reference; use owner/repo#n.");
            return UsageExitCode;
        }

        LocalConfig config;
        try
        {
            config = CliConfiguration.Load(host, configValue, ConfigKeys.AllowedRepositories);
        }
        catch (LocalConfigException ex)
        {
            error.WriteLine(ex.Message);
            return UsageExitCode;
        }

        error.WriteLine(config.VisibilityLine());
        IReadOnlyList<RepositoryName> allowed = config.AllowedRepositories!;
        if (!allowed.Contains(pullRequest.Repository))
        {
            error.WriteLine(LocalConfigException.Format(config.Path, LocalConfig.AllowedRepositoriesKey, $"{pullRequest.Repository} is not on the list; add it there if prtool may read it"));
            return UsageExitCode;
        }

        string? path = getEnvironmentVariable("PATH");
        var gh = new GhClient(host.ProcessRunner, new GhOptions(ExecutableResolver.Resolve("gh", path), allowed), new InterimStderrRedactor());
        GhStartupResult startup = await GhStartupCheck.RunAsync(gh, cancellationToken).ConfigureAwait(false);
        if (!startup.Ready)
        {
            error.WriteLine("error: " + startup.Message);
            return PrerequisiteExitCode;
        }

        try
        {
            var fetcher = new PrFetcher(host, gh, allowed, ExecutableResolver.Resolve("git", path), error);
            FetchOutcome outcome = await fetcher.RunAsync(pullRequest, force, cancellationToken, diffVia).ConfigureAwait(false);
            output.WriteLine(outcome.Message);
            activity?.SetTag("prtool.fetch.outcome", outcome.UpToDate ? "up-to-date" : "written");
            return 0;
        }
        catch (FetchFailure ex)
        {
            error.WriteLine(ex.Message);
            activity?.SetTag("prtool.fetch.outcome", "failed");
            return ex.ExitCode;
        }
        catch (GhException ex)
        {
            error.WriteLine("error: " + ex.Message);
            activity?.SetTag("prtool.fetch.outcome", "failed");
            return ex.Kind == GhFailureKind.Refused ? UsageExitCode : PrerequisiteExitCode;
        }
        catch (GitHub.Git.GitException ex)
        {
            error.WriteLine("error: " + ex.Message);
            activity?.SetTag("prtool.fetch.outcome", "failed");
            return FailedExitCode;
        }
        catch (Store.SnapshotException ex)
        {
            error.WriteLine("error: " + ex.Message);
            activity?.SetTag("prtool.fetch.outcome", "failed");
            return FailedExitCode;
        }
    }
}

/// <summary>Which method produces the diff (and the touched files).</summary>
internal enum DiffVia
{
    /// <summary>gh pr diff, then the read-only git fallback when gh refuses or truncates.</summary>
    Auto,

    /// <summary>gh only. A refused or truncated diff fails the fetch; git is never run.</summary>
    Gh,

    /// <summary>The read-only git fallback, whatever gh would have done. Recorded with reason "requested".</summary>
    Git,
}

/// <summary>What a fetch did.</summary>
internal sealed record FetchOutcome(bool UpToDate, string Message);
