using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Git;

/// <summary>
/// The read-only git wrapper for the truncated-diff fallback (M0-plan WI-07; threat model T-CR-7).
/// Built on <see cref="IProcessRunner"/> (argument list, no shell). Every call is checked by
/// <see cref="GitArgumentPolicy"/> before a process starts. This process never reads or passes a
/// credential: git uses the user's own credential setup.
/// </summary>
public sealed partial class GitClient
{
    /// <summary>
    /// Environment changes. No prompt, https only, no tracing (trace output can carry request headers),
    /// and no variable that could add configuration, an external diff or another repository.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> ChildEnvironment { get; } = new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["GIT_TERMINAL_PROMPT"] = "0",
        ["GIT_ALLOW_PROTOCOL"] = "https",
        ["LC_ALL"] = "C",
        ["GIT_DIR"] = null,
        ["GIT_WORK_TREE"] = null,
        ["GIT_INDEX_FILE"] = null,
        ["GIT_OBJECT_DIRECTORY"] = null,
        ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = null,
        ["GIT_CONFIG_PARAMETERS"] = null,
        ["GIT_CONFIG_COUNT"] = null,
        ["GIT_EXTERNAL_DIFF"] = null,
        ["GIT_DIFF_OPTS"] = null,
        ["GIT_TRACE"] = null,
        ["GIT_TRACE2"] = null,
        ["GIT_TRACE_PACKET"] = null,
        ["GIT_TRACE_CURL"] = null,
        ["GIT_TRACE_CURL_NO_DATA"] = null,
        ["GIT_CURL_VERBOSE"] = null,
    };

    private readonly IProcessRunner _runner;
    private readonly GitOptions _options;
    private readonly IGhStderrRedactor _redactor;

    public GitClient(IProcessRunner runner, GitOptions options, IGhStderrRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(redactor);
        _runner = runner;
        _options = options;
        _redactor = redactor;
    }

    /// <summary>The numeric part of <c>git --version</c>, for example <c>2.47.1</c>.</summary>
    public async Task<string> VersionAsync(CancellationToken cancellationToken)
    {
        string text = (await RunAsync(GitArgumentPolicy.VersionArguments, null, noLazyFetch: true, cancellationToken).ConfigureAwait(false)).Trim();
        Match match = VersionPattern().Match(text);
        return match.Success ? match.Groups["v"].Value : throw new GitException(GitFailureKind.InvalidOutput, "git --version returned output prtool cannot read.");
    }

    public Task InitBareAsync(GitSession session, CancellationToken cancellationToken) =>
        RunAsync(GitArgumentPolicy.InitArguments(session), session, noLazyFetch: true, cancellationToken);

    /// <summary>Fetches exactly the merge base and the head commit, depth 1, no blobs.</summary>
    public Task FetchAsync(GitSession session, CancellationToken cancellationToken) =>
        RunAsync(GitArgumentPolicy.FetchArguments(session), session, noLazyFetch: true, cancellationToken);

    /// <summary>
    /// The fixed-recipe diff between the two SHAs. It is the one call that may fetch the blobs the
    /// diff needs from the same allowlisted URL, so it does not set GIT_NO_LAZY_FETCH.
    /// </summary>
    public Task<string> DiffAsync(GitSession session, CancellationToken cancellationToken) =>
        RunAsync(GitArgumentPolicy.DiffArguments(session), session, noLazyFetch: false, cancellationToken);

    /// <summary>A blob of one of the two fetched commits, read locally (no lazy fetch). Null when it is not present.</summary>
    public async Task<string?> TryReadBlobAsync(GitSession session, string commitSha, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        string[] arguments = GitArgumentPolicy.CatBlobArguments(session, commitSha, path);
        ProcessResult result = await InvokeAsync(arguments, session, noLazyFetch: true, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.StandardOutput : null;
    }

    private async Task<string> RunAsync(IReadOnlyList<string> arguments, GitSession? session, bool noLazyFetch, CancellationToken cancellationToken)
    {
        ProcessResult result = await InvokeAsync(arguments, session, noLazyFetch, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            string detail = _redactor.Redact(result.StandardError);
            throw new GitException(
                GitFailureKind.Failed,
                string.Create(CultureInfo.InvariantCulture, $"git {Verb(arguments)} failed (exit {result.ExitCode})") + (detail.Length > 0 ? ": " + detail : "."),
                result.ExitCode);
        }

        return result.StandardOutput;
    }

    private async Task<ProcessResult> InvokeAsync(IReadOnlyList<string> arguments, GitSession? session, bool noLazyFetch, CancellationToken cancellationToken)
    {
        using Activity? activity = GitHubTelemetry.Source.StartActivity("git.invoke", ActivityKind.Client);
        long started = Stopwatch.GetTimestamp();

        string? refusal = GitArgumentPolicy.Check(arguments, session);
        if (refusal is null && session is not null && !_options.AllowedRepositories.Contains(session.Repository))
        {
            refusal = $"{session.Repository} is not on allowedRepositories in prtool.local.json";
        }

        string verb = refusal is null ? Verb(arguments) : "refused";
        activity?.SetTag("git.subcommand", verb);
        if (refusal is not null)
        {
            Finish(activity, "refused", started);
            throw new GitException(GitFailureKind.Refused, "git call refused: " + refusal + ".");
        }

        if (_options.ExecutablePath is null)
        {
            Finish(activity, "not_found", started);
            throw NotInstalled();
        }

        var environment = new Dictionary<string, string?>(ChildEnvironment, StringComparer.Ordinal);
        if (noLazyFetch)
        {
            environment["GIT_NO_LAZY_FETCH"] = "1";
        }

        var request = new ProcessRequest(_options.ExecutablePath, [.. arguments], environment, _options.Timeout, _options.MaxOutputBytes);
        ProcessResult result = await _runner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        switch (result.Outcome)
        {
            case ProcessOutcome.NotFound:
                Finish(activity, "not_found", started);
                throw NotInstalled();
            case ProcessOutcome.TimedOut:
                Finish(activity, "timeout", started);
                throw new GitException(GitFailureKind.TimedOut, $"git {verb} did not finish in time; check your network and retry.");
            case ProcessOutcome.OutputLimitExceeded:
                Finish(activity, "output_limit", started);
                throw new GitException(GitFailureKind.OutputTooLarge, $"git {verb} wrote more than the output bound; refused.");
            default:
                Finish(activity, result.ExitCode == 0 ? "ok" : "failed", started);
                return result;
        }
    }

    /// <summary>The git verb for telemetry and messages: never arguments, paths or content.</summary>
    private static string Verb(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 1 && arguments[0] == "--version")
        {
            return "version";
        }

        foreach (string a in arguments)
        {
            if (a is "init" or "fetch" or "diff" or "cat-file" or "show" or "rev-parse")
            {
                return a;
            }
        }

        return "refused";
    }

    private static GitException NotInstalled() =>
        new(GitFailureKind.NotInstalled, "git was not found on PATH: install git to use the truncated-diff fallback.");

    private static void Finish(Activity? activity, string outcome, long started)
    {
        activity?.SetTag("git.outcome", outcome);
        activity?.SetTag("git.duration_ms", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        if (outcome != "ok")
        {
            activity?.SetStatus(ActivityStatusCode.Error);
        }
    }

    [GeneratedRegex(@"git version (?<v>[0-9]+(?:\.[0-9]+)+)", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}

/// <summary>Why a git call did not produce data.</summary>
public enum GitFailureKind
{
    Refused,
    NotInstalled,
    TimedOut,
    OutputTooLarge,
    Failed,
    InvalidOutput,
}

/// <summary>A git call failed. The message is one line; any stderr in it went through the stderr redactor.</summary>
public sealed class GitException : Exception
{
    public GitException()
    {
    }

    public GitException(string message)
        : base(message)
    {
    }

    public GitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public GitException(GitFailureKind kind, string message, int? exitCode = null)
        : base(message)
    {
        Kind = kind;
        ExitCode = exitCode;
    }

    public GitFailureKind Kind { get; } = GitFailureKind.Failed;

    public int? ExitCode { get; }
}
