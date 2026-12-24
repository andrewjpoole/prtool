using System.Security.Cryptography;
using PrTooling.GitHub.Git;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>WI-07 acceptance (d): the read-only git wrapper, against a fake process boundary only.</summary>
public sealed class GitClientTests
{
    private const string BaseSha = "1111111111111111111111111111111111111111";
    private const string HeadSha = "2222222222222222222222222222222222222222";
    private const string ThirdSha = "3333333333333333333333333333333333333333";
    private static readonly string Root = Path.GetFullPath(OperatingSystem.IsWindows() ? @"C:\fake\git" : "/fake/git");

    private static GitSession Session(RepositoryName? repository = null) => new(
        repository ?? TestValues.Allowed, BaseSha, HeadSha, Root + "/example-org/example-repo", Root + "/.hooks", Root + "/.template");

    private static GitClient Client(FakeProcessRunner runner, string? path = "/opt/fake/bin/git") =>
        new(runner, new GitOptions(path, [TestValues.Allowed]), new InterimStderrRedactor());

    private static FakeProcessRunner Ok(string stdout = "") => FakeProcessRunner.Returning(stdout);

    [Fact]
    public async Task Fallback_runs_init_bare_then_exactly_one_fetch_and_never_clone()
    {
        FakeProcessRunner runner = Ok();
        GitClient client = Client(runner);
        await client.InitBareAsync(Session(), TestContext.Current.CancellationToken);
        await client.FetchAsync(Session(), TestContext.Current.CancellationToken);

        Assert.Equal(2, runner.Requests.Count);
        Assert.Contains("init", runner.Requests[0].Arguments);
        Assert.Contains("--bare", runner.Requests[0].Arguments);
        Assert.Contains("fetch", runner.Requests[1].Arguments);
        Assert.DoesNotContain(runner.Requests, r => r.Arguments.Contains("clone"));
    }

    [Fact]
    public async Task Fetch_argument_list_has_depth_filter_url_and_exactly_the_two_shas_in_order()
    {
        FakeProcessRunner runner = Ok();
        await Client(runner).FetchAsync(Session(), TestContext.Current.CancellationToken);
        IReadOnlyList<string> a = runner.Requests.Single().Arguments;

        int fetch = a.ToList().IndexOf("fetch");
        Assert.Equal(
            ["fetch", "--depth=1", "--filter=blob:none", "https://github.com/example-org/example-repo.git", BaseSha, HeadSha],
            a.Skip(fetch).ToArray());
    }

    [Fact]
    public async Task Every_invocation_carries_hooksPath_and_terminal_prompt_off()
    {
        FakeProcessRunner runner = Ok("diff\n");
        GitClient client = Client(runner);
        await client.InitBareAsync(Session(), TestContext.Current.CancellationToken);
        await client.FetchAsync(Session(), TestContext.Current.CancellationToken);
        _ = await client.DiffAsync(Session(), TestContext.Current.CancellationToken);
        _ = await client.TryReadBlobAsync(Session(), HeadSha, "src/a.cs", TestContext.Current.CancellationToken);

        Assert.Equal(4, runner.Requests.Count);
        foreach (ProcessRequest r in runner.Requests)
        {
            Assert.Equal("-c", r.Arguments[0]);
            Assert.Equal("core.hooksPath=" + Root + "/.hooks", r.Arguments[1]);
            Assert.Equal("0", r.Environment["GIT_TERMINAL_PROMPT"]);
        }
    }

    [Fact]
    public async Task No_lazy_fetch_is_set_on_every_invocation_except_the_fixed_recipe_diff()
    {
        FakeProcessRunner runner = Ok();
        GitClient client = Client(runner);
        await client.InitBareAsync(Session(), TestContext.Current.CancellationToken);
        await client.FetchAsync(Session(), TestContext.Current.CancellationToken);
        _ = await client.TryReadBlobAsync(Session(), BaseSha, "a.txt", TestContext.Current.CancellationToken);
        _ = await client.DiffAsync(Session(), TestContext.Current.CancellationToken);

        foreach (ProcessRequest r in runner.Requests.Take(3))
        {
            Assert.Equal("1", r.Environment["GIT_NO_LAZY_FETCH"]);
        }

        Assert.False(runner.Requests[3].Environment.ContainsKey("GIT_NO_LAZY_FETCH"));
        Assert.Contains("--no-ext-diff", runner.Requests[3].Arguments);
        Assert.Contains("--no-textconv", runner.Requests[3].Arguments);
    }

    [Fact]
    public async Task The_child_inherits_only_the_allowlisted_variables_and_prtool_sets_prompt_protocol_and_locale()
    {
        FakeProcessRunner runner = Ok();
        await Client(runner).FetchAsync(Session(), TestContext.Current.CancellationToken);
        ProcessRequest request = runner.Requests.Single();

        // The inherited environment is an allowlist: nothing outside it reaches git.
        Assert.NotNull(request.InheritedAllowlist);
        Assert.Same(GitClient.InheritedEnvironment, request.InheritedAllowlist);
        Assert.Contains("PATH", request.InheritedAllowlist);
        Assert.Contains("GIT_CONFIG_GLOBAL", request.InheritedAllowlist);
        Assert.DoesNotContain(request.InheritedAllowlist, e => e.StartsWith("GIT_TRACE", StringComparison.Ordinal));
        foreach (string name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_CONFIG_PARAMETERS", "GIT_CONFIG_COUNT", "GIT_EXTERNAL_DIFF", "GIT_EXEC_PATH", "GIT_SSL_NO_VERIFY", "GIT_SSL_CAINFO", "GIT_CURL_VERBOSE", "GIT_NAMESPACE" })
        {
            Assert.DoesNotContain(name, request.InheritedAllowlist);
        }

        // Every GIT_ entry in the allowlist is a user-configuration or credential variable, listed on purpose.
        Assert.Equal(
            ["GIT_ASKPASS", "GIT_CONFIG_GLOBAL", "GIT_CONFIG_NOSYSTEM", "GIT_CONFIG_SYSTEM"],
            request.InheritedAllowlist.Where(e => e.StartsWith("GIT_", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray());

        // What prtool sets (applied over the allowlisted environment).
        Assert.Equal("0", request.Environment["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("https", request.Environment["GIT_ALLOW_PROTOCOL"]);
        Assert.Equal("C", request.Environment["LC_ALL"]);
        Assert.DoesNotContain(request.Environment, kv => kv.Value is null);
    }

    [Theory]
    [InlineData("git version 2.43.9", false)]
    [InlineData("git version 2.44.0", true)]
    [InlineData("git version 2.9.5", false)]
    [InlineData("git version 3.0.0", true)]
    public async Task A_git_older_than_2_44_fails_closed_with_a_clear_message(string output, bool supported)
    {
        Task<string> version = Client(Ok(output + "\n")).VersionAsync(TestContext.Current.CancellationToken);
        if (supported)
        {
            Assert.NotEmpty(await version);
            return;
        }

        GitException ex = await Assert.ThrowsAsync<GitException>(() => version);
        Assert.Equal(GitFailureKind.UnsupportedVersion, ex.Kind);
        Assert.Contains("2.44", ex.Message, StringComparison.Ordinal);
        Assert.Contains("upgrade git", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Init_uses_the_empty_template_directory()
    {
        FakeProcessRunner runner = Ok();
        await Client(runner).InitBareAsync(Session(), TestContext.Current.CancellationToken);
        Assert.Contains("--template=" + Root + "/.template", runner.Requests.Single().Arguments);
    }

    public static TheoryData<string> RefusedLists() =>
    [
        "clone https://github.com/example-org/example-repo.git",
        "push",
        "remote add origin https://github.com/example-org/example-repo.git",
        "remote set-url origin https://github.com/example-org/other-repo.git",
        "config user.name x",
        "submodule update",
        "--version --build-options",
        "show " + "2222222222222222222222222222222222222222:a.txt",
        "rev-parse --verify 2222222222222222222222222222222222222222",
    ];

    [Theory]
    [MemberData(nameof(RefusedLists))]
    public void Forbidden_commands_are_refused_bare_and_behind_the_fixed_prefix(string command)
    {
        string[] arguments = command.Split(' ');
        GitSession s = Session();
        Assert.NotNull(GitArgumentPolicy.Check(arguments, s));
        string[] prefixed = ["-c", "core.hooksPath=" + s.HooksDirectory, "--git-dir=" + s.RepositoryDirectory, .. arguments];
        Assert.NotNull(GitArgumentPolicy.Check(prefixed, s));
    }

    private static string[] Fetch(params string[] tail)
    {
        GitSession s = Session();
        return ["-c", "core.hooksPath=" + s.HooksDirectory, "--git-dir=" + s.RepositoryDirectory, "fetch", .. tail];
    }

    public static TheoryData<string[]> BadFetches() => new()
    {
        Fetch("--filter=blob:none", "https://github.com/example-org/example-repo.git", BaseSha, HeadSha),
        Fetch("--depth=2", "--filter=blob:none", "https://github.com/example-org/example-repo.git", BaseSha, HeadSha),
        Fetch("--depth=1", "https://github.com/example-org/example-repo.git", BaseSha, HeadSha),
        Fetch("--depth=1", "--filter=blob:none", "https://github.com/example-org/example-repo.git", BaseSha, HeadSha, ThirdSha),
        Fetch("--depth=1", "--filter=blob:none", "https://github.com/example-org/example-repo.git", BaseSha, "refs/heads/main"),
        Fetch("--depth=1", "--filter=blob:none", "https://github.com/example-org/example-repo.git", BaseSha),
        Fetch("--depth=1", "--filter=blob:none", "https://github.com/example-org/other-repo.git", BaseSha, HeadSha),
        Fetch("--depth=1", "--filter=blob:none", "https://token@github.com/example-org/example-repo.git", BaseSha, HeadSha),
        Fetch("--depth=1", "--filter=blob:none", "https://example.invalid/example-org/example-repo.git", BaseSha, HeadSha),
        Fetch("--depth=1", "--filter=blob:none", "origin", BaseSha, HeadSha),
    };

    [Theory]
    [MemberData(nameof(BadFetches))]
    public void A_fetch_that_is_not_exactly_the_recipe_is_refused(string[] arguments) =>
        Assert.NotNull(GitArgumentPolicy.Check(arguments, Session()));

    [Fact]
    public async Task A_non_allowlisted_repository_is_refused_before_a_process_starts()
    {
        FakeProcessRunner runner = Ok();
        GitSession other = Session(RepositoryName.TryParse("example-org/other-repo", out RepositoryName? r) ? r : null);
        GitException ex = await Assert.ThrowsAsync<GitException>(() => Client(runner).FetchAsync(other, TestContext.Current.CancellationToken));
        Assert.Equal(GitFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Theory]
    [InlineData("blob", ThirdSha + ":a.txt")]
    [InlineData("blob", "a.txt")]
    [InlineData("-p", HeadSha + ":a.txt")]
    [InlineData("-s", HeadSha + ":a.txt")]
    [InlineData("-t", HeadSha + ":a.txt")]
    public void A_read_that_names_a_third_sha_or_an_unlisted_form_is_refused(string mode, string target)
    {
        GitSession s = Session();
        string[] args = ["-c", "core.hooksPath=" + s.HooksDirectory, "--git-dir=" + s.RepositoryDirectory, "cat-file", mode, target];
        Assert.NotNull(GitArgumentPolicy.Check(args, s));
    }

    [Theory]
    [InlineData(BaseSha, ThirdSha)]
    [InlineData(ThirdSha, HeadSha)]
    [InlineData(HeadSha, BaseSha)]
    public void A_diff_that_is_not_between_the_two_fetched_shas_in_order_is_refused(string from, string to)
    {
        GitSession s = Session();
        string[] args = ["-c", "core.hooksPath=" + s.HooksDirectory, "--git-dir=" + s.RepositoryDirectory, .. GitArgumentPolicy.DiffRecipe, from, to];
        Assert.NotNull(GitArgumentPolicy.Check(args, s));
    }

    [Fact]
    public void The_allowed_read_forms_pass_the_policy()
    {
        GitSession s = Session();
        Assert.Null(GitArgumentPolicy.Check(GitArgumentPolicy.CatBlobArguments(s, BaseSha, "src/a.cs"), s));
        Assert.Null(GitArgumentPolicy.Check(GitArgumentPolicy.DiffArguments(s), s));
        Assert.Null(GitArgumentPolicy.Check(GitArgumentPolicy.VersionArguments, null));
    }

    [Fact]
    public void A_session_without_the_fixed_hooks_prefix_is_refused()
    {
        GitSession s = Session();
        Assert.NotNull(GitArgumentPolicy.Check(["--git-dir=" + s.RepositoryDirectory, "diff", BaseSha, HeadSha], s));
        Assert.NotNull(GitArgumentPolicy.Check(["-c", "core.hooksPath=/elsewhere", "--git-dir=" + s.RepositoryDirectory, "cat-file", "blob", HeadSha + ":a.txt"], s));
    }

    [Fact]
    public async Task No_argv_built_by_prtool_contains_a_token_shaped_value()
    {
        FakeProcessRunner runner = Ok("diff\n");
        GitClient client = Client(runner);
        await client.InitBareAsync(Session(), TestContext.Current.CancellationToken);
        await client.FetchAsync(Session(), TestContext.Current.CancellationToken);
        _ = await client.DiffAsync(Session(), TestContext.Current.CancellationToken);
        foreach (string argument in runner.Requests.SelectMany(r => r.Arguments))
        {
            Assert.DoesNotContain("@", argument, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"gh[pousr]_|github_pat_|(?i:bearer|authorization)", argument);
        }
    }

    [Fact]
    public async Task Stderr_is_redacted_in_the_failure_message()
    {
        // Assembled at run time: no token-shaped literal is committed.
        const string Alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        string value = "ghp_" + new string([.. Enumerable.Range(0, 36).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)])]);
        FakeProcessRunner runner = FakeProcessRunner.Returning(exitCode: 128, stderr: "fatal: could not read from " + value);
        GitException ex = await Assert.ThrowsAsync<GitException>(() => Client(runner).FetchAsync(Session(), TestContext.Current.CancellationToken));
        Assert.Equal(GitFailureKind.Failed, ex.Kind);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(value[4..], ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Version_is_the_numeric_part_and_git_missing_is_one_actionable_line()
    {
        Assert.Equal("2.54.0", await Client(Ok("git version 2.54.0 (Apple Git-157)\n")).VersionAsync(TestContext.Current.CancellationToken));
        GitException ex = await Assert.ThrowsAsync<GitException>(() => Client(Ok(), path: null).VersionAsync(TestContext.Current.CancellationToken));
        Assert.Equal(GitFailureKind.NotInstalled, ex.Kind);
    }

    [Fact]
    public async Task A_blob_that_is_not_present_is_null_not_an_error()
    {
        FakeProcessRunner runner = FakeProcessRunner.Returning(exitCode: 128, stderr: "fatal: Not a valid object name");
        Assert.Null(await Client(runner).TryReadBlobAsync(Session(), HeadSha, "gone.txt", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_timeout_is_reported_with_no_arguments_in_the_message()
    {
        var runner = new FakeProcessRunner(_ => new ProcessResult(ProcessOutcome.TimedOut, -1, string.Empty, string.Empty));
        GitException ex = await Assert.ThrowsAsync<GitException>(() => Client(runner).FetchAsync(Session(), TestContext.Current.CancellationToken));
        Assert.Equal(GitFailureKind.TimedOut, ex.Kind);
        Assert.DoesNotContain(HeadSha, ex.Message, StringComparison.Ordinal);
    }
}
