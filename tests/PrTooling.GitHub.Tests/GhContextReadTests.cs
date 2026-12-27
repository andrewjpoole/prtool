namespace PrTooling.GitHub.Tests;

/// <summary>
/// The user-approved exception to the repository allowlist (T-CR-3): exactly two gh shapes may name ANY repository, and
/// nothing else may. Every other variant of those shapes, and every other call on a repository that is not on the
/// allowlist, stays refused.
/// </summary>
public sealed class GhContextReadTests
{
    private const string Sha40 = "0123456789abcdef0123456789abcdef01234567";
    private const string Sha64 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Other = "someone-else/private-thing";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string[] Contents(string path = "src/a.cs", string sha = Sha40, string repo = Other) =>
        ["api", $"repos/{repo}/contents/{path}?ref={sha}", "--method", "GET", "-H", GhContextRead.ContentsAccept];

    private static string[] Head(string repo = Other) =>
        ["api", $"repos/{repo}/commits/HEAD", "--method", "GET", "-H", GhContextRead.ShaAccept];

    private static string? Check(params string[] arguments) => GhArgumentPolicy.Check(arguments, TestValues.AllowedSet);

    public static TheoryData<string[]> Accepted { get; } = new(
        Contents(),
        Contents("a"),
        Contents("src/Widgets/IWidgetStore.cs", Sha64),
        Contents("docs/a%20b.md"),
        Contents("src/%C3%A9%C3%A8/%E6%97%A5%E6%9C%AC.cs"),
        Contents("100%25/x%40y%2Bz.txt"),
        Contents("a/.../b"),
        Contents("-flag"),
        Contents("a%3Aowner"),
        Contents("a%7Bowner%7D"),
        Contents(".github/workflows/ci.yml"),
        Contents("src/a.cs", Sha40, "example-org/example-repo"),
        Contents("src/a.cs", Sha40, "Some-Org/Repo.Name_1"),
        Head(),
        Head("example-org/example-repo"));

    [Theory]
    [MemberData(nameof(Accepted))]
    public void The_two_exempt_shapes_are_accepted_for_any_repository(string[] arguments) => Assert.Null(Check(arguments));

    public static TheoryData<string[]> Rejected { get; } = new(
        // A different endpoint under the same header.
        ["api", $"repos/{Other}/pulls/1", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/git/trees/{Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/commits/main", "--method", "GET", "-H", GhContextRead.ShaAccept],
        ["api", $"repos/{Other}/commits/{Sha40}", "--method", "GET", "-H", GhContextRead.ShaAccept],
        ["api", $"repos/{Other}/commits/HEAD/status", "--method", "GET", "-H", GhContextRead.ShaAccept],
        ["api", $"repos/{Other}/contents/a.cs", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", "user", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", "graphql", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", "orgs/someone-else/members", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"/repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"https://evil.example.net/repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", "repos/{owner}/{repo}/contents/a.cs?ref=" + Sha40, "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", "repos/:owner/:repo/contents/a.cs?ref=" + Sha40, "--method", "GET", "-H", GhContextRead.ContentsAccept],
        // Methods.
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "POST", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "PUT", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "DELETE", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "get", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "-X", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/commits/HEAD", "--method", "PATCH", "-H", GhContextRead.ShaAccept],
        // Headers: wrong media type, another header, long form, joined form.
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", "Accept: application/vnd.github.raw+json"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ShaAccept],
        ["api", $"repos/{Other}/commits/HEAD", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", "X-HTTP-Method-Override: DELETE"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept + ", text/plain"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "--header", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H" + GhContextRead.ContentsAccept, "x"],
        // Extra or reordered arguments and flags.
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept, "--paginate"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "--paginate", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept, "-f", "x=y"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept, "-F", "x=y"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept, "--field", "x=y"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept, "--input", "x"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept, "--hostname", "evil.example.net"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept, "--jq", ".x"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "-H", GhContextRead.ContentsAccept, "--method", "GET"],
        ["api", "--method", "GET", $"repos/{Other}/contents/a.cs?ref={Sha40}", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET"],
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/commits/HEAD", "--method", "GET", "-H", GhContextRead.ShaAccept, "--paginate"],
        ["api", $"repos/{Other}/commits/HEAD", "-X", "GET", "-H", GhContextRead.ShaAccept],
        // The ref: 41 hex, 39 hex, upper case, a branch, a tag, HEAD, empty, extra query, a second parameter.
        Contents("src/a.cs", Sha40 + "0"),
        Contents("src/a.cs", Sha40[..39]),
        Contents("src/a.cs", Sha40.ToUpperInvariant()),
        Contents("src/a.cs", "main"),
        Contents("src/a.cs", "refs/heads/main"),
        Contents("src/a.cs", "HEAD"),
        Contents("src/a.cs", string.Empty),
        Contents("src/a.cs", Sha40 + "&ref=main"),
        Contents("src/a.cs", Sha40 + "#x"),
        Contents("src/a.cs", Sha64 + "0"),
        ["api", $"repos/{Other}/contents/a.cs?ref={Sha40}&per_page=1", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        ["api", $"repos/{Other}/contents/a.cs?path=x&ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept],
        // Paths: traversal in every spelling, leading slash, backslash, control characters, query characters, placeholders.
        Contents("../a"),
        Contents("a/../b"),
        Contents("a/.."),
        Contents("./a"),
        Contents("a/./b"),
        Contents("%2e%2e/a"),
        Contents("%2E%2E/a"),
        Contents("a/%2E%2E/b"),
        Contents("a/%2e/b"),
        Contents("a/.%2E/b"),
        Contents("a%2F..%2Fb"),
        Contents("a%2fb"),
        Contents("a%2Fb"),
        Contents("%2Fetc/passwd"),
        Contents("/etc/passwd"),
        Contents("a//b"),
        Contents("a/"),
        Contents("a%5Cb"),
        Contents("a\\b"),
        Contents("a%00b"),
        Contents("a%0Ab"),
        Contents("a%0D%0Ab"),
        Contents("a%1Bb"),
        Contents("a%7Fb"),
        Contents("a%C2%85b"),
        Contents("a%E2%80%AEb"),
        Contents("a%E2%81%A6b"),
        Contents("a%E2%80%A8b"),
        Contents("a%3Fb"),
        Contents("a%23b"),
        Contents("a%2"),
        Contents("a%"),
        Contents("a%ZZ"),
        Contents("a%c3%a9"),
        Contents("a%FF"),
        Contents("a%C3"),
        Contents("a%C0%AF"),
        Contents("%41"),
        Contents("a%2Db"),
        Contents("a b"),
        Contents("a\"b"),
        Contents("a'b"),
        Contents("a;b"),
        Contents("a|b"),
        Contents("a`b"),
        Contents("a$b"),
        Contents("a:b"),
        Contents("a{b}"),
        Contents("a b/c"),
        Contents(string.Empty),
        Contents(new string('a', 401)),
        Contents("a/" + new string('b', 256)),
        // The repository.
        Contents("src/a.cs", Sha40, "only-owner"),
        Contents("src/a.cs", Sha40, "a/b/c"),
        Contents("src/a.cs", Sha40, "-x/repo"),
        Contents("src/a.cs", Sha40, "owner/.."),
        Contents("src/a.cs", Sha40, "owner/."),
        Contents("src/a.cs", Sha40, "owner/re%70o"),
        Contents("src/a.cs", Sha40, "ow_ner/repo"),
        Head("only-owner"),
        Head("owner/.."),
        Head("owner/repo/extra"));

    [Theory]
    [MemberData(nameof(Rejected))]
    public void Every_other_variant_is_refused(string[] arguments) => Assert.NotNull(Check(arguments));

    [Theory]
    [MemberData(nameof(Rejected))]
    public async Task A_refused_variant_starts_no_process(string[] arguments)
    {
        var runner = FakeProcessRunner.Returning();
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.InvokeAsync(arguments, TimeSpan.FromSeconds(5), Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public void The_exemption_covers_nothing_else_on_a_repository_that_is_not_allowlisted()
    {
        // The same repository that the two shapes may read stays closed to every other call.
        Assert.NotNull(Check("api", $"repos/{Other}/pulls/1", "--method", "GET"));
        Assert.NotNull(Check("api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET"));
        Assert.NotNull(Check("api", $"repos/{Other}/commits/HEAD", "--method", "GET"));
        Assert.NotNull(Check("api", $"repos/{Other}/pulls/1/files", "--method", "GET", "--paginate"));
        Assert.NotNull(Check("pr", "view", "1", "--repo", Other));
        Assert.NotNull(Check("api", $"repos/{Other}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", "Accept: application/vnd.github.raw+json"));
    }

    [Fact]
    public void The_old_shapes_for_an_allowlisted_repository_are_unchanged()
    {
        Assert.Null(Check("api", "repos/example-org/example-repo/contents/a.cs?ref=main", "--method", "GET"));
        Assert.Null(Check("api", "repos/example-org/example-repo/pulls/7/files?per_page=100", "--method", "GET", "--paginate"));
    }

    [Fact]
    public async Task Typed_calls_build_the_exact_argument_lists_and_may_read_a_repository_that_is_not_allowlisted()
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);
        RepositoryName other = RepositoryName.TryParse(Other, out RepositoryName? parsed) ? parsed : throw new InvalidOperationException();

        await client.ContentsObjectAsync(other, "docs/a b.md", Sha40, Ct);
        await client.DefaultBranchHeadAsync(other, Ct);

        Assert.Equal(
            [
                ["api", $"repos/{Other}/contents/docs/a%20b.md?ref={Sha40}", "--method", "GET", "-H", GhContextRead.ContentsAccept],
                ["api", $"repos/{Other}/commits/HEAD", "--method", "GET", "-H", GhContextRead.ShaAccept],
            ],
            runner.Requests.Select(r => r.Arguments.ToArray()).ToArray());
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../b")]
    [InlineData("/abs")]
    [InlineData("a\nb")]
    [InlineData("a?b")]
    public async Task A_hostile_path_through_the_typed_call_is_refused_before_a_process_starts(string path)
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.ContentsObjectAsync(TestValues.Allowed, path, Sha40, Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_lone_surrogate_in_the_path_is_refused_before_a_process_starts()
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.ContentsObjectAsync(TestValues.Allowed, "a\ud800b", Sha40, Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task A_branch_name_as_the_ref_through_the_typed_call_is_refused()
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.ContentsObjectAsync(TestValues.Allowed, "a.cs", "main", Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public void A_400_character_ascii_path_fits_the_argument_limit()
    {
        string path = string.Join('/', Enumerable.Repeat(new string('a', 99), 3)) + "/" + new string('b', 100);
        Assert.Null(Check(Contents(path, Sha64, "owner-owner-owner-owner-owner-owner-ow/" + new string('r', 100))));
    }
}
