namespace PrTooling.GitHub.Tests;

/// <summary>WI-05 (a): the read-only allowlist (threat model T-CR-3).</summary>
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
        ["pr", "diff", "7", "--repo", "example-org/example-repo"],
        ["pr", "diff", "7", "--repo", "example-org/example-repo", "--name-only"],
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
        ["api", "repos/example-org/other-repo/pulls/7", "--method", "GET"],
        ["api", "repos/example-org/example-repo/../../user", "--method", "GET"],
        ["api", "user", "--method", "GET"],
        ["api", "orgs/example-org/members", "--method", "GET"],
        // pr view / pr diff: other repositories, URLs, branch names, extra flags.
        ["pr", "view", "7", "--repo", "example-org/other-repo"],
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
        ["pr", "diff", "7", "--repo", "example-org/example-repo", "--color", "always"],
        ["pr", "diff", "7", "--repo", "example-org/example-repo", "--patch"],
        ["pr", "diff", "7", "--repo", "example-org/example-repo", "--web"],
        ["pr", "diff", "7", "--repo", "example-org/example-repo", "--json", "files"],
        // Other shapes.
        ["--version", "extra"],
        ["pr", "view", "7", "--repo", "example-org/example-repo\nauth"],
        []);

    [Theory]
    [MemberData(nameof(AllowedCommands))]
    public void Read_only_commands_on_an_allowlisted_repository_pass(string[] arguments)
    {
        Assert.Null(GhArgumentPolicy.Check(arguments, TestValues.AllowedSet));
    }

    [Theory]
    [MemberData(nameof(ForbiddenCommands))]
    public void Forbidden_verbs_flags_hosts_and_repositories_are_refused(string[] arguments)
    {
        string? reason = GhArgumentPolicy.Check(arguments, TestValues.AllowedSet);

        Assert.NotNull(reason);
        Assert.DoesNotContain('\n', reason);
    }

    [Fact]
    public void An_empty_allowlist_refuses_every_repository_command()
    {
        Assert.NotNull(GhArgumentPolicy.Check(["pr", "view", "7", "--repo", "example-org/example-repo"], new HashSet<RepositoryName>()));
        Assert.NotNull(GhArgumentPolicy.Check(["api", "repos/example-org/example-repo", "--method", "GET"], new HashSet<RepositoryName>()));
    }

    [Fact]
    public void Refusal_names_the_repository_and_the_allowlist_key()
    {
        string? reason = GhArgumentPolicy.Check(["pr", "diff", "7", "--repo", "example-org/other-repo"], TestValues.AllowedSet);

        Assert.Equal("example-org/other-repo is not on allowedRepositories in prtool.local.json", reason);
    }

    [Theory]
    [InlineData(new[] { "--version" }, "version")]
    [InlineData(new[] { "auth", "status" }, "auth status")]
    [InlineData(new[] { "pr", "view", "7" }, "pr view")]
    [InlineData(new[] { "pr", "diff", "7" }, "pr diff")]
    [InlineData(new[] { "api", "repos/example-org/example-repo" }, "api")]
    public void Subcommand_label_carries_no_arguments(string[] arguments, string expected)
    {
        Assert.Equal(expected, GhArgumentPolicy.Subcommand(arguments));
    }
}
