using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests.Configuration;

/// <summary>
/// <c>prtool check</c> at command level: a bad reference exits 2 and starts no process; startup-check failures exit 3 without a stack trace.
/// </summary>
public sealed class CheckCommandTests
{
    [Fact]
    public async Task Any_repository_is_checked_there_is_no_repository_list()
    {
        using var tree = new ConfigTestTree();
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, string stdout, _) = await RunAsync(tree, runner, "check", "some-other-org/other-repo#7");

        Assert.Equal(0, exitCode);
        Assert.Contains("ok: some-other-org/other-repo#7 is readable with gh.", stdout, StringComparison.Ordinal);
        Assert.Contains(runner.Requests, r => r.Arguments.Contains("some-other-org/other-repo"));
    }

    [Theory]
    [InlineData("example-org/example-repo")]
    [InlineData("example-org/example-repo#0")]
    [InlineData("https://github.com/example-org/example-repo/pull/7")]
    public async Task An_invalid_pull_request_reference_exits_2_and_starts_no_process(string value)
    {
        using var tree = new ConfigTestTree();
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check", value);

        Assert.Equal(2, exitCode);
        AssertOneErrorLine(stderr);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_check_runs_the_startup_and_the_read_only_pr_calls()
    {
        using var tree = new ConfigTestTree();
        var runner = FakeProcessRunner.HealthyGh();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exitCode = await CliApp.RunAsync(["check", "example-org/example-repo#7"], stdout, stderr, Env(tree), tree.Host(runner));

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr.ToString());
        Assert.Equal(
            [["--version"], ["auth", "status", "--hostname", "github.com"], ["pr", "view", "7", "--repo", "example-org/example-repo", "--json", "number"]],
            runner.Requests.Select(r => r.Arguments.ToArray()).ToArray());
        Assert.All(runner.Requests, r => Assert.Equal(GhPath(tree), r.FileName));
        Assert.Contains("ok: example-org/example-repo#7 is readable with gh.", stdout.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gh_not_authenticated_exits_3_with_one_actionable_line()
    {
        using var tree = new ConfigTestTree();
        var runner = new FakeProcessRunner(r => r.Arguments[0] == "--version"
            ? new ProcessResult(ProcessOutcome.Exited, 0, "gh version 2.99.0\n", string.Empty)
            : new ProcessResult(ProcessOutcome.Exited, 1, string.Empty, "You are not logged into any GitHub hosts."));

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check");

        string[] lines = Lines(stderr);
        Assert.Equal(3, exitCode);
        Assert.Single(lines);
        Assert.Equal("error: gh is not authenticated to github.com: run 'gh auth login'. prtool never reads your gh token.", lines[0]);
        Assert.DoesNotContain("   at ", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gh_missing_from_path_exits_3_and_starts_no_process()
    {
        using var tree = new ConfigTestTree();
        var runner = new FakeProcessRunner();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exitCode = await CliApp.RunAsync(["check"], stdout, stderr, _ => null, tree.Host(runner));

        Assert.Equal(3, exitCode);
        Assert.Contains("gh was not found on PATH", stderr.ToString(), StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    internal static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(ConfigTestTree tree, FakeProcessRunner runner, params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = await CliApp.RunAsync(args, stdout, stderr, Env(tree), tree.Host(runner));
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>PATH holds one absolute directory with an (empty) gh file; the fake runner never executes it.</summary>
    internal static Func<string, string?> Env(ConfigTestTree tree)
    {
        string bin = Path.GetDirectoryName(GhPath(tree))!;
        if (!File.Exists(GhPath(tree)))
        {
            tree.WriteFile(GhPath(tree), string.Empty);
        }

        return name => name == "PATH" ? bin : null;
    }

    internal static string GhPath(ConfigTestTree tree) =>
        Path.Combine(tree.Root, "fake-bin", OperatingSystem.IsWindows() ? "gh.exe" : "gh");

    internal static string[] Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void AssertOneErrorLine(string stderr)
    {
        string line = Assert.Single(Lines(stderr));
        Assert.StartsWith("error: ", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", line, StringComparison.Ordinal);
    }
}
