using System.Diagnostics;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>
/// The real <see cref="ProcessRunner"/> against standard Unix utilities (never gh). Skipped on
/// Windows, where these binaries do not exist.
/// </summary>
public sealed class ProcessRunnerTests
{
    private static readonly IReadOnlyDictionary<string, string?> NoChanges = new Dictionary<string, string?>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Arguments_are_passed_as_a_list_and_never_interpreted_by_a_shell()
    {
        string echo = Tool("echo");
        string[] arguments = ["a; echo injected", "$(id)", "`id`", "|", "&&", "*"];

        ProcessResult result = await new ProcessRunner().RunAsync(Request(echo, arguments), Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(string.Join(' ', arguments), result.StandardOutput.TrimEnd('\n'));
    }

    [Fact]
    public async Task Environment_changes_set_and_remove_variables()
    {
        string env = Tool("env");
        var changes = new Dictionary<string, string?> { ["PRTOOL_TEST_SET"] = "1", ["GH_PAGER"] = string.Empty, ["HOME"] = null };

        ProcessResult result = await new ProcessRunner().RunAsync(Request(env, [], changes), Ct);

        string[] lines = result.StandardOutput.Split('\n');
        Assert.Contains("PRTOOL_TEST_SET=1", lines);
        Assert.Contains("GH_PAGER=", lines);
        Assert.DoesNotContain(lines, l => l.StartsWith("HOME=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_process_past_its_timeout_is_killed()
    {
        string sleep = Tool("sleep");
        var watch = Stopwatch.StartNew();

        ProcessResult result = await new ProcessRunner().RunAsync(Request(sleep, ["30"], timeout: TimeSpan.FromMilliseconds(300)), Ct);

        Assert.Equal(ProcessOutcome.TimedOut, result.Outcome);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task Output_beyond_the_bound_kills_the_process()
    {
        string yes = Tool("yes");

        ProcessResult result = await new ProcessRunner().RunAsync(Request(yes, [], maxOutputBytes: 4096), Ct);

        Assert.Equal(ProcessOutcome.OutputLimitExceeded, result.Outcome);
        Assert.True(result.StandardOutput.Length <= 4096);
    }

    [Fact]
    public async Task Non_zero_exit_code_is_returned()
    {
        ProcessResult result = await new ProcessRunner().RunAsync(Request(Tool("false"), []), Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.NotEqual(0, result.ExitCode);
    }

    [Fact]
    public async Task A_missing_executable_is_not_found()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix paths.");
        string missing = Path.Combine(Path.GetTempPath(), "prtool-missing-" + Guid.NewGuid().ToString("N"), "gh");

        ProcessResult result = await new ProcessRunner().RunAsync(Request(missing, []), Ct);

        Assert.Equal(ProcessOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task A_bare_executable_name_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => new ProcessRunner().RunAsync(Request("gh", []), Ct));
    }

    [Fact]
    public async Task Caller_cancellation_kills_the_process_and_throws()
    {
        string sleep = Tool("sleep");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(Request(sleep, ["30"]), cts.Token));
    }

    private static ProcessRequest Request(
        string fileName,
        string[] arguments,
        IReadOnlyDictionary<string, string?>? environment = null,
        TimeSpan? timeout = null,
        int maxOutputBytes = 1024 * 1024) =>
        new(fileName, arguments, environment ?? NoChanges, timeout ?? TimeSpan.FromSeconds(30), maxOutputBytes);

    private static string Tool(string name)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses standard Unix utilities.");
        foreach (string directory in new[] { "/bin", "/usr/bin" })
        {
            string path = Path.Combine(directory, name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        Assert.Skip($"{name} not found in /bin or /usr/bin.");
        return string.Empty;
    }
}
