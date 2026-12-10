using System.Text.Json;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>WI-05 (a): fake-runner tests of the gh wrapper and the startup check.</summary>
public sealed class GhClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(GhArgumentPolicyTests.ForbiddenCommands), MemberType = typeof(GhArgumentPolicyTests))]
    public async Task Forbidden_commands_are_refused_before_any_process_starts(string[] arguments)
    {
        var runner = FakeProcessRunner.Returning();
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.InvokeAsync(arguments, TimeSpan.FromSeconds(5), Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_repository_not_on_the_allowlist_is_refused_by_every_typed_call()
    {
        var runner = FakeProcessRunner.Returning();
        GhClient client = TestValues.Client(runner);
        var other = new PullRequestRef(TestValues.NotAllowed, 7);

        Assert.Equal(GhFailureKind.Refused, (await Assert.ThrowsAsync<GhException>(() => client.PrViewJsonAsync(other, ["number"], Ct))).Kind);
        Assert.Equal(GhFailureKind.Refused, (await Assert.ThrowsAsync<GhException>(() => client.PrDiffAsync(other, Ct))).Kind);
        Assert.Equal(GhFailureKind.Refused, (await Assert.ThrowsAsync<GhException>(() => client.ApiGetAsync(TestValues.NotAllowed, "/pulls/7", Ct))).Kind);
        Assert.Equal(GhFailureKind.Refused, (await Assert.ThrowsAsync<GhException>(() => client.ApiGetAllPagesAsync(TestValues.NotAllowed, "/pulls/7/files", Ct))).Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task Typed_calls_build_exact_argument_lists_with_an_absolute_gh_path()
    {
        var runner = FakeProcessRunner.Returning("[]");
        GhClient client = TestValues.Client(runner);

        await client.PrViewJsonAsync(TestValues.Pr(), ["number", "headRefOid"], Ct);
        await client.PrDiffAsync(TestValues.Pr(), Ct);
        await client.ApiGetAsync(TestValues.Allowed, "/pulls/7", Ct);
        await client.ApiGetAllPagesAsync(TestValues.Allowed, "/pulls/7/files", Ct);

        Assert.Equal(
            [
                ["pr", "view", "7", "--repo", "example-org/example-repo", "--json", "number,headRefOid"],
                ["pr", "diff", "7", "--repo", "example-org/example-repo"],
                ["api", "repos/example-org/example-repo/pulls/7", "--method", "GET"],
                ["api", "repos/example-org/example-repo/pulls/7/files", "--method", "GET", "--paginate"],
            ],
            runner.Requests.Select(r => r.Arguments.ToArray()).ToArray());
        Assert.All(runner.Requests, r => Assert.Equal(TestValues.GhPath, r.FileName));
    }

    [Fact]
    public async Task Child_environment_disables_prompts_colour_and_pager_and_does_not_touch_tokens()
    {
        var runner = FakeProcessRunner.Returning();
        await TestValues.Client(runner).PrDiffAsync(TestValues.Pr(), Ct);

        IReadOnlyDictionary<string, string?> env = Assert.Single(runner.Requests).Environment;
        Assert.Equal("1", env["GH_PROMPT_DISABLED"]);
        Assert.Equal("1", env["NO_COLOR"]);
        Assert.Equal(string.Empty, env["GH_PAGER"]);
        Assert.Equal("github.com", env["GH_HOST"]);
        Assert.True(env.ContainsKey("GH_REPO") && env["GH_REPO"] is null, "GH_REPO must be removed so it cannot redirect a call.");
        Assert.True(env.ContainsKey("GH_DEBUG") && env["GH_DEBUG"] is null, "GH_DEBUG must be removed (it logs HTTP traffic).");

        // T-CR-1: our process neither reads nor sets token variables; gh uses its own auth.
        Assert.DoesNotContain(env.Keys, k => k.Contains("TOKEN", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Gh_not_installed_fails_without_starting_a_process()
    {
        var runner = FakeProcessRunner.Returning();
        var client = new GhClient(runner, new GhOptions(null, [TestValues.Allowed]), new InterimStderrRedactor());

        GhStartupResult result = await GhStartupCheck.RunAsync(client, Ct);

        Assert.False(result.Ready);
        Assert.Contains("gh was not found on PATH", result.Message, StringComparison.Ordinal);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task Gh_that_cannot_be_started_is_reported_as_not_installed()
    {
        var runner = new FakeProcessRunner(_ => ProcessResult.NotFound);

        GhStartupResult result = await GhStartupCheck.RunAsync(TestValues.Client(runner), Ct);

        Assert.False(result.Ready);
        Assert.Contains("install GitHub CLI", result.Message, StringComparison.Ordinal);
        Assert.Single(runner.Requests);
    }

    [Fact]
    public async Task Not_authenticated_gives_one_actionable_line_and_never_echoes_auth_output()
    {
        string tokenLike = "gho_" + new string('A', 36);
        var runner = new FakeProcessRunner(r => r.Arguments[0] == "--version"
            ? new ProcessResult(ProcessOutcome.Exited, 0, "gh version 2.99.0 (2026-01-01)\nhttps://example.net/release\n", string.Empty)
            : new ProcessResult(ProcessOutcome.Exited, 1, "Token: " + tokenLike, "You are not logged into any GitHub hosts. " + tokenLike));

        GhStartupResult result = await GhStartupCheck.RunAsync(TestValues.Client(runner), Ct);

        Assert.False(result.Ready);
        Assert.Equal("gh is not authenticated to github.com: run 'gh auth login'. prtool never reads your gh token.", result.Message);
        Assert.Equal([["--version"], ["auth", "status", "--hostname", "github.com"]], runner.Requests.Select(r => r.Arguments.ToArray()).ToArray());
    }

    [Fact]
    public async Task Authenticated_gh_passes_the_startup_check()
    {
        var runner = new FakeProcessRunner(r => r.Arguments[0] == "--version"
            ? new ProcessResult(ProcessOutcome.Exited, 0, "gh version 2.99.0 (2026-01-01)\n", string.Empty)
            : new ProcessResult(ProcessOutcome.Exited, 0, "Logged in to github.com", string.Empty));

        GhStartupResult result = await GhStartupCheck.RunAsync(TestValues.Client(runner), Ct);

        Assert.True(result.Ready);
        Assert.Equal("gh version 2.99.0 (2026-01-01): authenticated to github.com.", result.Message);
    }

    [Fact]
    public async Task Timeout_is_reported_as_timed_out()
    {
        var runner = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.TimedOut, -1, string.Empty, string.Empty));
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.PrDiffAsync(TestValues.Pr(), Ct));
        GhStartupResult startup = await GhStartupCheck.RunAsync(client, Ct);

        Assert.Equal(GhFailureKind.TimedOut, ex.Kind);
        Assert.Contains("did not finish within", ex.Message, StringComparison.Ordinal);
        Assert.False(startup.Ready);
        Assert.Contains("did not finish in time", startup.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Timeouts_come_from_the_options()
    {
        var runner = FakeProcessRunner.Returning("gh version 2.99.0");
        var options = new GhOptions(TestValues.GhPath, [TestValues.Allowed]) { Timeout = TimeSpan.FromSeconds(42), StartupTimeout = TimeSpan.FromSeconds(3) };
        var client = new GhClient(runner, options, new InterimStderrRedactor());

        await client.VersionAsync(Ct);
        await client.PrDiffAsync(TestValues.Pr(), Ct);

        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(42)], runner.Requests.Select(r => r.Timeout).ToArray());
    }

    [Fact]
    public async Task Non_zero_exit_is_a_failure_with_the_exit_code()
    {
        var runner = FakeProcessRunner.Returning(stdout: "ignored", exitCode: 4, stderr: "GraphQL: Could not resolve to a PullRequest with the number of 7.");

        GhException ex = await Assert.ThrowsAsync<GhException>(() => TestValues.Client(runner).PrViewJsonAsync(TestValues.Pr(), ["number"], Ct));

        Assert.Equal(GhFailureKind.Failed, ex.Kind);
        Assert.Equal(4, ex.ExitCode);
        Assert.Equal("gh pr view failed (exit 4): GraphQL: Could not resolve to a PullRequest with the number of 7.", ex.Message);
    }

    [Fact]
    public async Task Output_over_the_bound_is_refused()
    {
        var runner = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.OutputLimitExceeded, -1, string.Empty, string.Empty));

        GhException ex = await Assert.ThrowsAsync<GhException>(() => TestValues.Client(runner).PrDiffAsync(TestValues.Pr(), Ct));

        Assert.Equal(GhFailureKind.OutputTooLarge, ex.Kind);
    }

    [Fact]
    public async Task Pagination_concatenates_every_page_in_order()
    {
        var runner = FakeProcessRunner.Returning("[{\"n\":1},{\"n\":2}]\n[{\"n\":3}]\n[]");

        IReadOnlyList<JsonElement> items = await TestValues.Client(runner).ApiGetAllPagesAsync(TestValues.Allowed, "/pulls/7/files", Ct);

        Assert.Equal([1, 2, 3], items.Select(e => e.GetProperty("n").GetInt32()).ToArray());
        Assert.Contains("--paginate", Assert.Single(runner.Requests).Arguments);
    }

    [Theory]
    [InlineData("{\"message\":\"x\"}")]
    [InlineData("[1]garbage")]
    [InlineData("[1")]
    public async Task Pagination_output_that_is_not_a_sequence_of_arrays_is_invalid(string stdout)
    {
        var runner = FakeProcessRunner.Returning(stdout);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => TestValues.Client(runner).ApiGetAllPagesAsync(TestValues.Allowed, "/pulls/7/files", Ct));

        Assert.Equal(GhFailureKind.InvalidOutput, ex.Kind);
    }

    [Fact]
    public void Options_refuse_an_empty_allowlist_and_a_relative_gh_path()
    {
        Assert.Throws<ArgumentException>(() => new GhOptions(TestValues.GhPath, []));
        Assert.Throws<ArgumentException>(() => new GhOptions("gh", [TestValues.Allowed]));
    }

    [Fact]
    public async Task Relative_api_paths_must_start_with_a_slash()
    {
        var runner = FakeProcessRunner.Returning();

        await Assert.ThrowsAsync<ArgumentException>(() => TestValues.Client(runner).ApiGetAsync(TestValues.Allowed, "../../user", Ct));
        Assert.Empty(runner.Requests);
    }
}
