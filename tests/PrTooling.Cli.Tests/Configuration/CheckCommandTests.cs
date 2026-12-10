using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests.Configuration;

/// <summary>
/// M0-plan WI-05 (e) at command level through <c>prtool check</c>: every configuration failure
/// exits 2 with one actionable line and starts no gh or git process; the configuration line is
/// printed before the first gh call; startup-check failures exit 3 without a stack trace.
/// </summary>
public sealed class CheckCommandTests
{
    public static TheoryData<string> FailingFetchFiles { get; } = new(
        "{",
        """{ "allowedRepositories": ["example-org/example-repo"], "unexpected": 1 }""",
        """{ }""",
        """{ "allowedRepositories": [] }""",
        """{ "allowedRepositories": ["not a repo"] }""",
        """{ "allowedRepositories": ["your-org/your-repo"] }""",
        """{ "llm": { "allowedHosts": ["gateway.example.net"] } }""");

    [Theory]
    [MemberData(nameof(FailingFetchFiles))]
    public async Task Configuration_failures_exit_2_with_one_line_and_start_no_process(string json)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(json);
        var runner = new FakeProcessRunner();

        (int exitCode, string stdout, string stderr) = await RunAsync(tree, runner, "check");

        Assert.Equal(2, exitCode);
        AssertOneErrorLine(stderr);
        Assert.Equal(string.Empty, stdout);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_missing_file_exits_2_and_starts_no_process()
    {
        using var tree = new ConfigTestTree();
        var runner = new FakeProcessRunner();

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check");

        Assert.Equal(2, exitCode);
        AssertOneErrorLine(stderr);
        Assert.Contains("prtool.example.json", stderr, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task No_solution_root_and_no_config_exits_2_naming_config()
    {
        using var tree = new ConfigTestTree(withSolution: false);
        var runner = new FakeProcessRunner();

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check");

        Assert.Equal(2, exitCode);
        AssertOneErrorLine(stderr);
        Assert.Contains("--config", stderr, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_repository_not_on_the_list_exits_2_after_the_config_line_and_starts_no_process()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check", "example-org/other-repo#7");

        string[] lines = Lines(stderr);
        Assert.Equal(2, exitCode);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("prtool: config ", lines[0], StringComparison.Ordinal);
        Assert.Contains("allowedRepositories: example-org/other-repo is not on the list", lines[1], StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Theory]
    [InlineData("example-org/example-repo")]
    [InlineData("example-org/example-repo#0")]
    [InlineData("https://github.com/example-org/example-repo/pull/7")]
    public async Task An_invalid_pull_request_reference_exits_2_and_starts_no_process(string value)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);
        var runner = FakeProcessRunner.HealthyGh();

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check", value);

        Assert.Equal(2, exitCode);
        AssertOneErrorLine(stderr);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_valid_file_prints_the_config_line_before_the_first_gh_call()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.ValidBoth);
        using var stderr = new StringWriter();
        var runner = new FakeProcessRunner(r =>
        {
            // At the first gh call, the configuration line is already on stderr.
            Assert.StartsWith("prtool: config ", stderr.ToString(), StringComparison.Ordinal);
            return r.Arguments[0] == "--version"
                ? new ProcessResult(ProcessOutcome.Exited, 0, "gh version 2.99.0 (2026-01-01)\n", string.Empty)
                : new ProcessResult(ProcessOutcome.Exited, 0, "{}", string.Empty);
        });
        using var stdout = new StringWriter();

        int exitCode = await CliApp.RunAsync(["check", "example-org/example-repo#7"], stdout, stderr, Env(tree), tree.Host(runner));

        string line = Assert.Single(Lines(stderr.ToString()));
        Assert.Equal(0, exitCode);
        Assert.Matches("^prtool: config .+prtool\\.local\\.json sha256=[0-9a-f]{64} allowedRepositories=\\[example-org/example-repo\\]$", line);
        Assert.DoesNotContain("allowedHosts", line, StringComparison.Ordinal);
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
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);
        var runner = new FakeProcessRunner(r => r.Arguments[0] == "--version"
            ? new ProcessResult(ProcessOutcome.Exited, 0, "gh version 2.99.0\n", string.Empty)
            : new ProcessResult(ProcessOutcome.Exited, 1, string.Empty, "You are not logged into any GitHub hosts."));

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check");

        string[] lines = Lines(stderr);
        Assert.Equal(3, exitCode);
        Assert.Equal(2, lines.Length);
        Assert.Equal("error: gh is not authenticated to github.com: run 'gh auth login'. prtool never reads your gh token.", lines[1]);
        Assert.DoesNotContain("   at ", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Gh_missing_from_path_exits_3_and_starts_no_process()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);
        var runner = new FakeProcessRunner();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exitCode = await CliApp.RunAsync(["check"], stdout, stderr, _ => null, tree.Host(runner));

        Assert.Equal(3, exitCode);
        Assert.Contains("gh was not found on PATH", stderr.ToString(), StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_relative_config_is_made_absolute_against_the_current_directory()
    {
        using var tree = new ConfigTestTree();
        tree.WriteFile(Path.Combine("work", "my.json"), """{ "allowedRepositories": ["example-org/second-repo"] }""");
        var runner = FakeProcessRunner.HealthyGh();
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exitCode = await CliApp.RunAsync(
            ["check", "--config", "my.json"], stdout, stderr, Env(tree), tree.Host(runner, currentDirectory: Path.Combine(tree.Root, "work")));

        Assert.Equal(0, exitCode);
        Assert.Contains("allowedRepositories=[example-org/second-repo]", stderr.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task An_empty_config_value_exits_2(string value)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyRepositories);
        var runner = new FakeProcessRunner();

        (int exitCode, _, string stderr) = await RunAsync(tree, runner, "check", "--config", value);

        Assert.Equal(2, exitCode);
        Assert.Contains("--config needs a file path", stderr, StringComparison.Ordinal);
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
