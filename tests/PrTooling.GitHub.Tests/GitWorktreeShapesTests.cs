using PrTooling.GitHub.Git;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>The two new git shapes for code-navigation worktrees (docs/design/lsp.md): exact lists, worktree sessions only.</summary>
public sealed class GitWorktreeShapesTests
{
    private const string Head = "2222222222222222222222222222222222222222";
    private const string Other = "3333333333333333333333333333333333333333";
    private static readonly string Root = Path.GetFullPath(OperatingSystem.IsWindows() ? @"C:\fake\work" : "/fake/work");

    private static GitSession Worktree() => GitSession.ForWorktree(TestValues.Allowed, Head, Root + "/repo.git", Root + "/hooks", Root + "/template", Root + "/head");

    private static GitSession ReadOnly() => new(TestValues.Allowed, "1111111111111111111111111111111111111111", Head, Root + "/repo.git", Root + "/hooks", Root + "/template");

    [Fact]
    public void The_exact_fetch_and_checkout_lists_pass_for_a_worktree_session_only()
    {
        GitSession w = Worktree();
        Assert.Null(GitArgumentPolicy.Check(GitArgumentPolicy.FetchHeadWithBlobsArguments(w), w));
        Assert.Null(GitArgumentPolicy.Check(GitArgumentPolicy.CheckoutHeadArguments(w), w));
        GitSession r = ReadOnly();
        Assert.NotNull(GitArgumentPolicy.Check([.. GitArgumentPolicy.FetchHeadWithBlobsArguments(w)], r));
        Assert.NotNull(GitArgumentPolicy.Check([.. GitArgumentPolicy.CheckoutHeadArguments(w)], r));
    }

    public static TheoryData<string, string[]> Bypasses()
    {
        GitSession w = Worktree();
        string[] fetch = GitArgumentPolicy.FetchHeadWithBlobsArguments(w);
        string[] checkout = GitArgumentPolicy.CheckoutHeadArguments(w);
        string[] With(string[] list, int index, string value)
        {
            string[] copy = [.. list];
            copy[index] = value;
            return copy;
        }

        return new TheoryData<string, string[]>
        {
            { "fetch another sha", With(fetch, fetch.Length - 1, Other) },
            { "fetch other url", With(fetch, fetch.Length - 2, "https://evil.example/x.git") },
            { "fetch with a refspec", [.. fetch, "+refs/heads/*:refs/heads/*"] },
            { "fetch with all tags", [.. fetch.Take(fetch.Length - 2), "--tags", .. fetch.Skip(fetch.Length - 2)] },
            { "fetch deepen", With(fetch, fetch.Length - 3, "--depth=50") },
            { "fetch recurse submodules", [.. fetch.Take(fetch.Length - 2), "--recurse-submodules", .. fetch.Skip(fetch.Length - 2)] },
            { "checkout a path", [.. checkout, "--", "a.txt"] },
            { "checkout another sha", With(checkout, checkout.Length - 1, Other) },
            { "checkout a branch", With(checkout, checkout.Length - 1, "main") },
            { "checkout another work tree", With(checkout, 5, "--work-tree=/etc") },
            { "checkout with symlinks on", With(checkout, 8, "core.symlinks=true") },
            { "checkout without hooks path", [.. checkout.Skip(2)] },
            { "checkout with a filter driver", [.. checkout.Take(6), "-c", "filter.x.smudge=sh", .. checkout.Skip(6)] },
            { "reset", [.. checkout.Take(checkout.Length - 5), "reset", "--hard", Head] },
            { "worktree add", [.. checkout.Take(checkout.Length - 5), "worktree", "add", "/tmp/x", Head] },
            { "clone", ["clone", "https://github.com/example-org/example-repo.git"] },
            { "submodule update", [.. checkout.Take(checkout.Length - 5), "submodule", "update", "--init"] },
            { "config", [.. checkout.Take(checkout.Length - 5), "config", "core.hooksPath", "/x"] },
        };
    }

    [Theory]
    [MemberData(nameof(Bypasses))]
    public void Anything_else_is_refused(string name, string[] arguments)
    {
        Assert.NotEmpty(name);
        Assert.NotNull(GitArgumentPolicy.Check(arguments, Worktree()));
    }

    [Fact]
    public async Task The_client_checks_out_with_no_global_or_system_configuration_and_the_plain_fetch_does_not()
    {
        var runner = FakeProcessRunner.Returning();
        var client = new GitClient(runner, new GitOptions("/opt/fake/bin/git"), new InterimStderrRedactor());
        GitSession w = Worktree();

        await client.FetchHeadWithBlobsAsync(w, TestContext.Current.CancellationToken);
        await client.CheckoutHeadAsync(w, TestContext.Current.CancellationToken);

        ProcessRequest fetch = runner.Requests[0];
        ProcessRequest checkout = runner.Requests[1];
        Assert.False(fetch.Environment.ContainsKey("GIT_CONFIG_GLOBAL") && fetch.Environment["GIT_CONFIG_GLOBAL"] is not null);
        Assert.Equal(OperatingSystem.IsWindows() ? "NUL" : "/dev/null", checkout.Environment["GIT_CONFIG_GLOBAL"]);
        Assert.Equal("1", checkout.Environment["GIT_CONFIG_NOSYSTEM"]);
        Assert.Equal("1", checkout.Environment["GIT_NO_LAZY_FETCH"]);
    }
}
