namespace PrTooling.GitHub.Tests;

/// <summary>WI-05 (a): the read-only command policy (threat model T-CR-3).</summary>
public sealed class GhArgumentPolicyTests
{
    public static TheoryData<string[]> AllowedCommands { get; } = new(
        ["--version"],
        ["auth", "status"],
        ["auth", "status", "--hostname", "github.com"],
        ["pr", "view", "7", "--repo", "example-org/example-repo"],
        ["pr", "view", "7", "--repo", "Example-Org/Example-Repo", "--json", "number,title,headRefOid"],
        ["pr", "view", "--repo", "example-org/example-repo", "7"],
        ["pr", "view", "7", "-R", "example-org/example-repo"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "GET"],
        ["api", "repos/example-org/example-repo", "-X", "GET"],
        ["api", "repos/example-org/example-repo/pulls/7/files?per_page=100", "--method", "GET", "--paginate"],
        ["api", "repos/example-org/example-repo/compare/abc...def", "--method", "GET"]);

    /// <summary>Each forbidden verb or flag (WI-05 (a)): writes, token access, other hosts and repositories.</summary>
    public static TheoryData<string[]> ForbiddenCommands { get; } = new(
        // Write subcommands and anything not on the list.
        ["pr", "merge", "7", "--repo", "example-org/example-repo"],
        ["pr", "comment", "7", "--repo", "example-org/example-repo", "--body", "x"],
        ["pr", "review", "7", "--repo", "example-org/example-repo", "--approve"],
        ["pr", "edit", "7", "--repo", "example-org/example-repo"],
        ["pr", "close", "7", "--repo", "example-org/example-repo"],
        ["pr", "create"],
        ["pr", "checkout", "7"],
        ["issue", "create"],
        ["repo", "delete", "example-org/example-repo"],
        ["repo", "clone", "example-org/example-repo"],
        ["release", "create"],
        ["secret", "list"],
        ["extension", "install", "x"],
        ["alias", "set", "x", "y"],
        ["config", "set", "pager", "less"],
        // Token access.
        ["auth", "token"],
        ["auth", "login"],
        ["auth", "logout"],
        ["auth", "refresh"],
        ["auth", "status", "--show-token"],
        ["auth", "status", "-t"],
        ["auth", "status", "--hostname", "ghe.example.net"],
        // api: methods other than GET, body fields, input, headers, hosts, graphql.
        ["api", "repos/example-org/example-repo/pulls/7", "-X", "POST"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "POST"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "PATCH"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "PUT"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "DELETE"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "get"],
        ["api", "repos/example-org/example-repo/pulls/7", "-XPOST"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method=POST"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "GET", "--method", "GET"],
        ["api", "repos/example-org/example-repo/issues/7/comments", "--method", "GET", "-f", "body=x"],
        ["api", "repos/example-org/example-repo/issues/7/comments", "--method", "GET", "-F", "body=x"],
        ["api", "repos/example-org/example-repo/issues/7/comments", "--method", "GET", "--field", "body=x"],
        ["api", "repos/example-org/example-repo/issues/7/comments", "--method", "GET", "--raw-field", "body=x"],
        ["api", "repos/example-org/example-repo/issues/7/comments", "--method", "GET", "--input", "body.json"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "GET", "-H", "X-HTTP-Method-Override: DELETE"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "GET", "--header", "Accept: x"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "GET", "--hostname", "evil.example.net"],
        ["api", "repos/example-org/example-repo/pulls/7", "--method", "GET", "--jq", ".x"],
        ["api", "graphql", "--method", "GET"],
        ["api", "graphql", "-f", "query=mutation { x }"],
        ["api", "repos/example-org/example-repo/graphql", "--method", "GET"],
        ["api", "repos/example-org/example-repo/pulls/7"],
        ["api", "--method", "GET"],
        ["api", "https://evil.example.net/repos/example-org/example-repo", "--method", "GET"],
        ["api", "/repos/example-org/example-repo", "--method", "GET"],
        ["api", "repos/{owner}/{repo}/pulls", "--method", "GET"],
        ["api", "repos/example-org/example-repo/../../user", "--method", "GET"],
        ["api", "user", "--method", "GET"],
        ["api", "orgs/example-org/members", "--method", "GET"],
        // pr view: other repositories, URLs, branch names, extra flags.
        ["pr", "view", "7"],
        ["pr", "view", "https://github.com/example-org/other-repo/pull/7", "--repo", "example-org/example-repo"],
        ["pr", "view", "feature-branch", "--repo", "example-org/example-repo"],
        ["pr", "view", "07", "--repo", "example-org/example-repo"],
        ["pr", "view", "7", "8", "--repo", "example-org/example-repo"],
        ["pr", "view", "7", "--repo", "example-org/example-repo", "--web"],
        ["pr", "view", "7", "--repo", "example-org/example-repo", "--comments"],
        ["pr", "view", "7", "--repo", "example-org/example-repo", "--json", "number", "--jq", ".x"],
        ["pr", "view", "7", "--repo=example-org/example-repo"],
        ["pr", "view", "7", "--repo", "ghe.example.net/example-org/example-repo"],
        ["pr", "view", "7", "--repo", "example-org/example-repo", "--repo", "example-org/other-repo"],
        // pr diff is not allowed at all: the diff comes from the read-only git method, not gh.
        ["pr", "diff", "7", "--repo", "example-org/example-repo"],
        ["pr", "diff", "7", "--repo", "example-org/example-repo", "--name-only"],
        // Other shapes.
        ["--version", "extra"],
        ["pr", "view", "7", "--repo", "example-org/example-repo\nauth"],
        []);

    [Theory]
    [MemberData(nameof(AllowedCommands))]
    public void Read_only_commands_on_any_valid_repository_pass(string[] arguments)
    {
        Assert.Null(GhArgumentPolicy.Check(arguments));
    }

    [Theory]
    [MemberData(nameof(ForbiddenCommands))]
    public async Task Forbidden_verbs_flags_hosts_and_repositories_are_refused_by_the_policy_and_by_the_client_before_any_process_starts(string[] arguments)
    {
        // Policy layer: a reason, on one line.
        string? reason = GhArgumentPolicy.Check(arguments);

        Assert.NotNull(reason);
        Assert.DoesNotContain('\n', reason);

        // Client layer: the same command never reaches the process runner.
        var runner = FakeProcessRunner.Returning();
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.InvokeAsync(arguments, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Theory]
    [InlineData("example-org/other-repo")]
    [InlineData("some-other-org/any.repo_name-1")]
    [InlineData("A/B")]
    public void There_is_no_repository_allowlist_any_valid_repository_passes(string repository)
    {
        Assert.Null(GhArgumentPolicy.Check(["pr", "view", "7", "--repo", repository, "--json", "number"]));
        Assert.Null(GhArgumentPolicy.Check(["api", $"repos/{repository}/pulls/7", "--method", "GET"]));
    }

    [Theory]
    [InlineData("example-org")]
    [InlineData("example-org/example-repo/extra")]
    [InlineData("https://github.com/example-org/example-repo")]
    [InlineData("example-org/..")]
    [InlineData("-example-org/repo")]
    [InlineData("example-org/repo;x")]
    [InlineData("example-org/repo\n")]
    [InlineData("")]
    public void A_malformed_repository_is_still_refused(string repository)
    {
        Assert.NotNull(GhArgumentPolicy.Check(["pr", "view", "7", "--repo", repository]));
        if (repository.Count(c => c == '/') == 1)
        {
            // (A path that has one slash less or more parses as a different owner/repo, which is a valid one.)
            Assert.NotNull(GhArgumentPolicy.Check(["api", $"repos/{repository}/pulls/7", "--method", "GET"]));
        }

        Assert.NotNull(GhArgumentPolicy.Check(["pr", "view", "7"]));
    }

    [Theory]
    [InlineData(new[] { "--version" }, "version")]
    [InlineData(new[] { "auth", "status" }, "auth status")]
    [InlineData(new[] { "pr", "view", "7" }, "pr view")]
    [InlineData(new[] { "pr", "diff", "7" }, "refused")]
    [InlineData(new[] { "api", "repos/example-org/example-repo" }, "api")]
    public void Subcommand_label_carries_no_arguments(string[] arguments, string expected)
    {
        Assert.Equal(expected, GhArgumentPolicy.Subcommand(arguments));
    }
}
