using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub;

/// <summary>
/// The read-only gh wrapper (threat model T-CR-1, T-CR-2, T-CR-3; M0-plan WI-05).
/// Every call goes through <see cref="GhArgumentPolicy"/> before a process starts. gh uses its
/// own credential store: this process never reads, holds or passes the gh token, and never
/// puts a credential on argv.
/// </summary>
public sealed class GhClient
{
    /// <summary>
    /// Changes to the environment gh inherits. Prompts, colour, pagers, update checks and debug
    /// output are off; the host is pinned to github.com; GH_REPO cannot redirect a call.
    /// Token variables are neither read nor changed: gh uses its own auth.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> ChildEnvironment { get; } = new Dictionary<string, string?>(StringComparer.Ordinal)
    {
        ["GH_PROMPT_DISABLED"] = "1",
        ["NO_COLOR"] = "1",
        ["GH_PAGER"] = string.Empty,
        ["GH_NO_UPDATE_NOTIFIER"] = "1",
        ["GH_NO_EXTENSION_UPDATE_NOTIFIER"] = "1",
        ["GH_SPINNER_DISABLED"] = "1",
        ["GH_HOST"] = GhArgumentPolicy.GitHubHost,
        ["GH_REPO"] = null,
        ["GH_DEBUG"] = null,
        ["DEBUG"] = null,
        ["GH_FORCE_TTY"] = null,
        ["CLICOLOR_FORCE"] = null,
    };

    private readonly IProcessRunner _runner;
    private readonly GhOptions _options;
    private readonly IGhStderrRedactor _redactor;

    public GhClient(IProcessRunner runner, GhOptions options, IGhStderrRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(redactor);
        _runner = runner;
        _options = options;
        _redactor = redactor;
    }

    public GhOptions Options => _options;

    /// <summary><c>gh --version</c>; returns the first line of stdout.</summary>
    public async Task<string> VersionAsync(CancellationToken cancellationToken)
    {
        ProcessResult result = await RunCheckedAsync(["--version"], _options.StartupTimeout, cancellationToken).ConfigureAwait(false);
        string firstLine = result.StandardOutput.Split('\n', 2)[0].Trim();
        return _redactor.Redact(firstLine);
    }

    /// <summary><c>gh auth status --hostname github.com</c>. Its output is discarded: it may describe the token.</summary>
    public async Task AuthStatusAsync(CancellationToken cancellationToken)
    {
        _ = await RunCheckedAsync(["auth", "status", "--hostname", GhArgumentPolicy.GitHubHost], _options.StartupTimeout, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary><c>gh pr view n --repo owner/repo --json fields</c>; returns the JSON text.</summary>
    public async Task<string> PrViewJsonAsync(PullRequestRef pullRequest, IReadOnlyList<string> fields, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(fields);
        string[] arguments =
        [
            "pr", "view", pullRequest.Number.ToString(CultureInfo.InvariantCulture),
            "--repo", pullRequest.Repository.ToString(),
            "--json", string.Join(',', fields),
        ];
        ProcessResult result = await RunCheckedAsync(arguments, _options.Timeout, cancellationToken).ConfigureAwait(false);
        return result.StandardOutput;
    }

    /// <summary>
    /// <c>gh api repos/owner/repo&lt;relativePath&gt; --method GET</c>; returns the response body.
    /// <paramref name="relativePath"/> is the part after <c>repos/owner/repo</c>, for example <c>/pulls/1</c>, or empty.
    /// </summary>
    public async Task<string> ApiGetAsync(RepositoryName repository, string relativePath, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunCheckedAsync(ApiArguments(repository, relativePath, paginate: false), _options.Timeout, cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput;
    }

    /// <summary>
    /// The contents read of one path at a pinned commit, as GitHub's object JSON (<c>type</c>, <c>size</c>,
    /// <c>encoding</c>, <c>content</c>). Any repository the signed-in gh user can read: this is one of the two
    /// <see cref="GhContextRead"/> shapes. Returns the response text.
    /// </summary>
    public async Task<string> ContentsObjectAsync(RepositoryName repository, string path, string sha, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunCheckedAsync(GhContextRead.ContentsArguments(repository, path, sha), _options.Timeout, cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput;
    }

    /// <summary>
    /// The sha of a repository's default-branch head (<c>commits/HEAD</c> with the sha media type). Any repository the
    /// signed-in gh user can read (the second <see cref="GhContextRead"/> shape). Returns the response text, untrimmed.
    /// </summary>
    public async Task<string> DefaultBranchHeadAsync(RepositoryName repository, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunCheckedAsync(GhContextRead.DefaultBranchHeadArguments(repository), _options.Timeout, cancellationToken)
            .ConfigureAwait(false);
        return result.StandardOutput;
    }

    /// <summary>
    /// One GraphQL call of the closed set (<see cref="GhWriteShapes"/>): the query is a registered constant and <paramref name="variables"/> carries
    /// all values, sent on stdin. Returns the response's <c>data</c> object. A response with GraphQL errors throws <see cref="GhException"/> (Failed) with the
    /// redacted first message; a write is never retried.
    /// </summary>
    public async Task<JsonObject> GraphQlAsync(string operation, JsonObject variables, CancellationToken cancellationToken)
    {
        string input = GhWriteShapes.GraphQlInput(operation, variables);
        ProcessResult result = await RunCheckedAsync(GhWriteShapes.GraphQlArguments, _options.Timeout, cancellationToken, input).ConfigureAwait(false);
        JsonObject? response;
        try
        {
            response = JsonNode.Parse(result.StandardOutput) as JsonObject;
        }
        catch (JsonException)
        {
            response = null;
        }

        if (response is null)
        {
            throw new GhException(GhFailureKind.InvalidOutput, "gh api graphql returned output that is not a JSON object.");
        }

        if (response["errors"] is JsonArray { Count: > 0 } errors)
        {
            string detail = _redactor.Redact(errors[0]?["message"]?.GetValue<string>() ?? string.Empty);
            throw new GhException(GhFailureKind.Failed, "gh api graphql failed" + (detail.Length > 0 ? ": " + detail : "."));
        }

        return response["data"] as JsonObject ?? throw new GhException(GhFailureKind.InvalidOutput, "gh api graphql returned no data.");
    }

    /// <summary>A line comment on a pull request, posted at once (REST, body on stdin). Returns the response text.</summary>
    public async Task<string> PostLineCommentAsync(
        PullRequestRef pullRequest, string body, string commitId, string path, int line, string side, int? startLine, string? startSide, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        string input = GhWriteShapes.LineCommentInput(body, commitId, path, line, side, startLine, startSide);
        ProcessResult result = await RunCheckedAsync(GhWriteShapes.LineCommentArguments(pullRequest.Repository, pullRequest.Number), _options.Timeout, cancellationToken, input)
            .ConfigureAwait(false);
        return result.StandardOutput;
    }

    /// <summary>A reply in a review thread (REST, body on stdin); <paramref name="commentId"/> is the numeric id of the thread's first comment.</summary>
    public async Task<string> PostReplyAsync(PullRequestRef pullRequest, long commentId, string body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        string input = new JsonObject { ["body"] = body }.ToJsonString();
        ProcessResult result = await RunCheckedAsync(GhWriteShapes.ReplyArguments(pullRequest.Repository, pullRequest.Number, commentId), _options.Timeout, cancellationToken, input)
            .ConfigureAwait(false);
        return result.StandardOutput;
    }

    /// <summary>
    /// <c>gh api ... --method GET --paginate</c> for an endpoint that returns a JSON array.
    /// gh writes one array per page; this returns the elements of all pages in order.
    /// </summary>
    public async Task<IReadOnlyList<JsonElement>> ApiGetAllPagesAsync(RepositoryName repository, string relativePath, CancellationToken cancellationToken)
    {
        ProcessResult result = await RunCheckedAsync(ApiArguments(repository, relativePath, paginate: true), _options.Timeout, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            return ConcatenatedArrays(result.StandardOutput);
        }
        catch (JsonException)
        {
            throw new GhException(GhFailureKind.InvalidOutput, "gh api --paginate returned output that is not a sequence of JSON arrays.");
        }
    }

    /// <summary>
    /// Runs one gh argument list after the policy check. Internal: callers use the typed methods.
    /// Refused lists throw <see cref="GhException"/> with <see cref="GhFailureKind.Refused"/> before any process starts.
    /// </summary>
    internal Task<ProcessResult> InvokeAsync(IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken) =>
        InvokeAsync(arguments, null, timeout, cancellationToken);

    internal async Task<ProcessResult> InvokeAsync(IReadOnlyList<string> arguments, string? standardInput, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        using Activity? activity = GitHubTelemetry.Source.StartActivity("gh.invoke", ActivityKind.Client);
        long started = Stopwatch.GetTimestamp();

        string? refusal = GhArgumentPolicy.Check(arguments, standardInput);
        string subcommand = refusal is null ? GhArgumentPolicy.Subcommand(arguments) : "refused";
        activity?.SetTag(GitHubTelemetry.SubcommandTag, subcommand);

        if (refusal is not null)
        {
            Record(activity, subcommand, "refused", null, started);
            throw new GhException(GhFailureKind.Refused, "gh call refused: " + refusal + ".");
        }

        if (_options.ExecutablePath is null)
        {
            Record(activity, subcommand, "not_found", null, started);
            throw NotInstalled();
        }

        var request = new ProcessRequest(_options.ExecutablePath, [.. arguments], ChildEnvironment, timeout, _options.MaxOutputBytes, StandardInput: standardInput);
        ProcessResult result = await _runner.RunAsync(request, cancellationToken).ConfigureAwait(false);

        switch (result.Outcome)
        {
            case ProcessOutcome.NotFound:
                Record(activity, subcommand, "not_found", null, started);
                throw NotInstalled();
            case ProcessOutcome.TimedOut:
                Record(activity, subcommand, "timeout", null, started);
                throw new GhException(
                    GhFailureKind.TimedOut,
                    string.Create(CultureInfo.InvariantCulture, $"gh {subcommand} did not finish within {timeout.TotalSeconds:0} s; check your network and retry."));
            case ProcessOutcome.OutputLimitExceeded:
                Record(activity, subcommand, "output_limit", null, started);
                throw new GhException(
                    GhFailureKind.OutputTooLarge,
                    string.Create(CultureInfo.InvariantCulture, $"gh {subcommand} wrote more than {_options.MaxOutputBytes} bytes; refused."));
            default:
                Record(activity, subcommand, result.ExitCode == 0 ? "ok" : "failed", result.ExitCode, started);
                return result;
        }
    }

    private async Task<ProcessResult> RunCheckedAsync(IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken, string? standardInput = null)
    {
        ProcessResult result = await InvokeAsync(arguments, standardInput, timeout, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            string subcommand = GhArgumentPolicy.Subcommand(arguments);
            string detail = _redactor.Redact(result.StandardError);
            string message = string.Create(CultureInfo.InvariantCulture, $"gh {subcommand} failed (exit {result.ExitCode})")
                + (detail.Length > 0 ? ": " + detail : ".");
            throw new GhException(GhFailureKind.Failed, message, result.ExitCode);
        }

        return result;
    }

    private static string[] ApiArguments(RepositoryName repository, string relativePath, bool paginate)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(relativePath);
        if (relativePath.Length > 0 && relativePath[0] != '/')
        {
            throw new ArgumentException("The relative path must be empty or start with '/'.", nameof(relativePath));
        }

        string endpoint = $"repos/{repository.Owner}/{repository.Repo}{relativePath}";
        return paginate
            ? ["api", endpoint, "--method", "GET", "--paginate"]
            : ["api", endpoint, "--method", "GET"];
    }

    private static GhException NotInstalled() =>
        new(GhFailureKind.NotInstalled, "gh was not found on PATH: install GitHub CLI (https://cli.github.com), then run 'gh auth login'.");

    private static void Record(Activity? activity, string subcommand, string outcome, int? exitCode, long started)
    {
        double durationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (activity is not null)
        {
            activity.SetTag(GitHubTelemetry.OutcomeTag, outcome);
            activity.SetTag(GitHubTelemetry.DurationTag, durationMs);
            if (exitCode is { } code)
            {
                activity.SetTag(GitHubTelemetry.ExitCodeTag, code);
            }

            if (outcome != "ok")
            {
                activity.SetStatus(ActivityStatusCode.Error);
            }
        }

        GitHubTelemetry.Calls.Add(
            1,
            new KeyValuePair<string, object?>(GitHubTelemetry.SubcommandTag, subcommand),
            new KeyValuePair<string, object?>(GitHubTelemetry.OutcomeTag, outcome));
    }

    internal static IReadOnlyList<JsonElement> ConcatenatedArrays(string output)
    {
        var elements = new List<JsonElement>();
        byte[] bytes = Encoding.UTF8.GetBytes(output);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { AllowMultipleValues = true });
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException("Expected a JSON array per page.");
            }

            using JsonDocument page = JsonDocument.ParseValue(ref reader);
            foreach (JsonElement element in page.RootElement.EnumerateArray())
            {
                elements.Add(element.Clone());
            }
        }

        return elements;
    }
}
