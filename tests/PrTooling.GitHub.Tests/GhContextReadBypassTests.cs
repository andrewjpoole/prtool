namespace PrTooling.GitHub.Tests;

/// <summary>
/// Adversarial companion to <see cref="GhContextReadTests"/>: spellings an attacker (or a confused agent) might use to
/// get something other than the two exempt shapes through, and proof that the old allowlist rules still bind next to
/// them. Every Rejected case must be refused, with no process started.
/// </summary>
public sealed class GhContextReadBypassTests
{
    private const string Sha40 = "0123456789abcdef0123456789abcdef01234567";
    private const string Other = "someone-else/private-thing";
    private const string Allowed = "example-org/example-repo";
    private const string ContentsHeader = "Accept: application/vnd.github.object+json";
    private const string ShaHeader = "Accept: application/vnd.github.sha";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string[] Contents(string path = "src/a.cs", string sha = Sha40, string repo = Other) =>
        ["api", $"repos/{repo}/contents/{path}?ref={sha}", "--method", "GET", "-H", ContentsHeader];

    private static string[] Head(string repo = Other) =>
        ["api", $"repos/{repo}/commits/HEAD", "--method", "GET", "-H", ShaHeader];

    private static string? Check(params string[] arguments) => GhArgumentPolicy.Check(arguments, TestValues.AllowedSet);

    private static string[] With(string[] arguments, int index, string value)
    {
        string[] copy = [.. arguments];
        copy[index] = value;
        return copy;
    }

    public static TheoryData<string[]> Rejected { get; } = new(
        // Mixed and upper case hex in the ref, in either length.
        Contents("a", "0123456789ABCDEF0123456789abcdef01234567"),
        Contents("a", "0123456789abcdef0123456789abcdef0123456F"),
        Contents("a", "F123456789abcdef0123456789abcdef01234567"),
        Contents("a", "0123456789abcdef0123456789abcdef0123456789ABCDEF0123456789abcdef"),
        Contents("a", "0123456789abcdef0123456789abcdef0123456g"),
        Contents("a", " " + Sha40),
        Contents("a", Sha40 + " "),
        Contents("a", Sha40 + "\n"),
        Contents("a", Sha40 + "%0a"),
        Contents("a", "%30" + Sha40[1..]),
        Contents("a", new string('\u0660', 40)),
        // The ref half-way between the two valid lengths.
        Contents("a", new string('a', 48)),
        Contents("a", new string('a', 63)),
        // Percent-encoded NUL, newline, CR, double encoding that decodes to a metacharacter.
        Contents("a%00"),
        Contents("%00"),
        Contents("a%0a"),
        Contents("a%0A%0Ab"),
        Contents("a%0d"),
        Contents("a%250Ab%0A"),
        Contents("%252e%252e/a%2F"),
        Contents("a%252F..%252Fb%2F"),
        Contents("a%2500%00"),
        // Lone and encoded-surrogate UTF-8 (CESU-8), overlong sequences, truncated sequences, a noncharacter-free invalid lead.
        Contents("a%ED%A0%80"),
        Contents("a%ED%BF%BF"),
        Contents("a%F0%80%80%80"),
        Contents("a%C1%81"),
        Contents("a%E0%80%AF"),
        Contents("a%F5%80%80%80"),
        Contents("a%F4%90%80%80"),
        Contents("a%E2%82"),
        // Encoded bidirectional and separator characters not covered elsewhere.
        Contents("a%E2%80%8Eb"),
        Contents("a%E2%80%8Fb"),
        Contents("a%D8%9Cb"),
        Contents("a%E2%80%A9b"),
        Contents("a%E2%80%AAb"),
        Contents("a%E2%81%A9b"),
        Contents("a%C2%9Fb"),
        Contents("a%C2%80b"),
        // An encoded unreserved character in every class, and lower-case hex.
        Contents("%61"),
        Contents("a%7E"),
        Contents("a%5F"),
        Contents("a%2D"),
        Contents("a%30"),
        Contents("a%2e"),
        Contents("a%c3%A9"),
        Contents("a%C3%a9"),
        Contents("a%e6%97%a5"),
        // Literal non-ASCII (it must arrive percent-encoded): fullwidth solidus and dots, Cyrillic homoglyphs, NFD accent.
        Contents("a\uFF0Fb"),
        Contents("\uFF0E\uFF0E/a"),
        Contents("a/\u2025/b"),
        Contents("\u0430bc"),
        Contents("e\u0301"),
        Contents("\u00e9"),
        Contents("a\u200Bb"),
        Contents("a\u00a0b"),
        Contents("\ud83d\ude00"),
        Contents("a\ud800b"),
        // Empty, dot and dot-dot segments, trailing slash, however they are spelled.
        Contents("a//"),
        Contents("//a"),
        Contents("a///b"),
        Contents("a/%2E"),
        Contents("%2E"),
        Contents("%2E%2E"),
        Contents("a/%2E%2E"),
        Contents("a/%2e%2E/b"),
        Contents("a/.%2e"),
        Contents("a/..%2F"),
        Contents("a/b/"),
        Contents("a/b%2F"),
        Contents("a%2F"),
        Contents(".."),
        Contents("."),
        Contents("a/."),
        // Characters with a meaning to gh or to a URL, literal or encoded.
        Contents("a%3Fref%3Dmain"),
        Contents("a?ref=main"),
        Contents("a#frag"),
        Contents("a%23frag"),
        Contents("a&b"),
        Contents("a=b"),
        Contents("a@b"),
        Contents("a+b"),
        Contents("a,b"),
        Contents("a*b"),
        Contents("a(b)"),
        Contents("a[b]"),
        Contents("a!b"),
        Contents("a<b>"),
        Contents("a\\.\\.\\b"),
        Contents("a%00b%00"),
        // Length: 401 characters, a 256 byte segment in multi-byte text, and an encoded argument over the exempt limit.
        Contents(new string('a', 400) + "a"),
        Contents(new string('\u00e9', 128)),
        Contents(string.Join('/', Enumerable.Repeat(new string('\u00e9', 127), 3)) + "/" + "\u00e9\u00e9\u00e9"),
        // Repository spelling: trailing slash, empty parts, double slash, encoded parts, spaces, unicode, a leading hyphen,
        // an over-long owner, a scheme or host, userinfo, a port, an uppercase REPOS.
        Contents("a", Sha40, "owner/repo/"),
        Contents("a", Sha40, "/owner/repo"),
        Contents("a", Sha40, "owner//repo"),
        Contents("a", Sha40, "owner/"),
        Contents("a", Sha40, "/repo"),
        Contents("a", Sha40, "owner/repo%2Fx"),
        Contents("a", Sha40, "own%65r/repo"),
        Contents("a", Sha40, "owner/rep\u00f3"),
        Contents("a", Sha40, "\u03bfwner/repo"),
        Contents("a", Sha40, "\uFF4Fwner/repo"),
        Contents("a", Sha40, "own\u212Aer/repo"),
        Contents("a", Sha40, "ow\u0661ner/repo"),
        Contents("a", Sha40, "owner/repo\u0661"),
        Contents("a", Sha40, "owner /repo"),
        Contents("a", Sha40, "owner/repo "),
        Contents("a", Sha40, "owner/repo\n"),
        Contents("a", Sha40, "owner@evil/repo"),
        Contents("a", Sha40, "owner:80/repo"),
        Contents("a", Sha40, "owner/repo?x=1"),
        Contents("a", Sha40, "owner/repo#x"),
        Contents("a", Sha40, new string('o', 40) + "/repo"),
        Contents("a", Sha40, "owner/" + new string('r', 101)),
        Contents("a", Sha40, "owner-/repo/.."),
        Contents("a", Sha40, "own-er_/repo"),
        Head("owner/repo/"),
        Head("owner/repo\n"),
        Head("owner/"),
        Head("/repo"),
        Head("owner/repo/HEAD"),
        Head(new string('o', 40) + "/repo"),
        Head("ow\u0661ner/repo"),
        ["api", "Repos/o/r/contents/a?ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "REPOS/o/r/commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/head", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/Commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/Contents/a?ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a?Ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a?ref=" + Sha40 + "\n", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/commits/HEAD\n", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/HEAD?x=1", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/HEAD#x", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/HEAD/", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits//HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "repos//o/r/commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/HEAD%0a", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/%48EAD", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/contents/a?ref=" + Sha40 + "&ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a?ref=" + Sha40 + "?ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a??ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a?&ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a?ref=" + Sha40 + "&", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a?ref=" + Sha40 + "%26x=1", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a ?ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a?ref =" + Sha40, "--method", "GET", "-H", ContentsHeader],
        // Header variants: case, spacing, a trailing newline or CR, a second header folded in, a different Accept, a token.
        With(Contents(), 5, "accept: application/vnd.github.object+json"),
        With(Contents(), 5, "ACCEPT: application/vnd.github.object+json"),
        With(Contents(), 5, "Accept:application/vnd.github.object+json"),
        With(Contents(), 5, "Accept:  application/vnd.github.object+json"),
        With(Contents(), 5, " Accept: application/vnd.github.object+json"),
        With(Contents(), 5, ContentsHeader + " "),
        With(Contents(), 5, ContentsHeader + "\n"),
        With(Contents(), 5, ContentsHeader + "\r\nX-Foo: 1"),
        With(Contents(), 5, ContentsHeader + "\nAuthorization: token x"),
        With(Contents(), 5, ContentsHeader + ";q=1"),
        With(Contents(), 5, ContentsHeader.ToUpperInvariant()),
        With(Contents(), 5, "Accept: application/vnd.github.v3.object+json"),
        With(Contents(), 5, "Accept: application/vnd.github+json"),
        With(Contents(), 5, "Accept: application/json"),
        With(Contents(), 5, "Accept: */*"),
        With(Contents(), 5, "Accept: application/vnd.github.v3.raw"),
        With(Contents(), 5, "Authorization: Bearer abc"),
        With(Contents(), 5, "Host: evil.example.net"),
        With(Contents(), 5, "X-GitHub-Api-Version: 2022-11-28"),
        With(Contents(), 5, string.Empty),
        With(Contents(), 5, "Accept"),
        With(Head(), 5, "accept: application/vnd.github.sha"),
        With(Head(), 5, ShaHeader + "\n"),
        With(Head(), 5, ShaHeader + " "),
        With(Head(), 5, "Accept: application/vnd.github.v3.sha"),
        With(Head(), 5, "Accept: application/vnd.github.sha, application/json"),
        With(Head(), 5, "Authorization: Bearer abc"),
        With(Head(), 5, string.Empty),
        // The method argument and its value.
        With(Contents(), 3, "GET "),
        With(Contents(), 3, " GET"),
        With(Contents(), 3, "GET\n"),
        With(Contents(), 3, "Get"),
        With(Contents(), 3, "HEAD"),
        With(Contents(), 3, "OPTIONS"),
        With(Contents(), 3, string.Empty),
        With(Contents(), 2, "--Method"),
        With(Contents(), 2, "-method"),
        With(Contents(), 2, "--method=GET"),
        With(Contents(), 2, "-XGET"),
        With(Contents(), 4, "-h"),
        With(Contents(), 4, "--headers"),
        With(Contents(), 4, "-H "),
        With(Contents(), 4, "--header=Accept"),
        With(Head(), 2, "-X"),
        With(Head(), 4, "--header"),
        // The subcommand word and the first positional.
        With(Contents(), 0, "API"),
        With(Contents(), 0, "Api"),
        With(Contents(), 0, "api "),
        With(Contents(), 0, "graphql"),
        With(Contents(), 0, "repo"),
        With(Contents(), 0, "pr"),
        With(Contents(), 0, "auth"),
        With(Contents(), 0, "--version"),
        With(Contents(), 0, "alias"),
        With(Contents(), 0, "extension"),
        With(Contents(), 0, "secret"),
        With(Contents(), 0, "ssh-key"),
        With(Contents(), 0, "gist"),
        With(Contents(), 0, "release"),
        With(Contents(), 0, "run"),
        With(Contents(), 0, "workflow"),
        With(Contents(), 0, string.Empty),
        // Duplicates and additions in every position (eight or more arguments, so never the exact shape).
        [.. Contents(), "-H", "X-Foo: bar"],
        [.. Contents(), "-H", ContentsHeader],
        ["api", Contents()[1], "-H", "X-Foo: bar", "--method", "GET", "-H", ContentsHeader],
        ["api", Contents()[1], "--method", "GET", "--method", "GET", "-H", ContentsHeader],
        ["api", Contents()[1], "--method", "GET", "--method", "POST", "-H", ContentsHeader],
        ["api", Contents()[1], "--method", "POST", "--method", "GET", "-H", ContentsHeader],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, Contents()[1]],
        ["api", Contents()[1], Contents()[1], "--method", "GET", "-H", ContentsHeader],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--paginate", "--paginate"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--silent"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--include"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--template", "{{.}}"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--cache", "1h"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "-p", "x"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--preview", "x"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--verbose"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "--raw-field", "a=b"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, "-q", ".x"],
        [.. Head(), "-H", "X-Foo: bar"],
        [.. Head(), "--hostname", "evil.example.net"],
        ["api", Head()[1], "--method", "GET", "-H", ShaHeader, "-H", ShaHeader],
        // Five and seven arguments: neither is an exempt shape.
        ["api", Contents()[1], "--method", "GET", "-H"],
        ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader, string.Empty],
        ["api", Contents()[1], "--method", "GET", string.Empty, "-H", ContentsHeader],
        ["api", string.Empty, "--method", "GET", "-H", ContentsHeader],
        ["api", " ", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/commits", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/git/refs", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/actions/secrets", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/collaborators", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/issues", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/git/blobs/" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/git/trees/" + Sha40 + "?recursive=1", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/zipball/" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/tarball/" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/readme", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/license", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/compare/a...b", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/commits/HEAD/check-runs", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/HEAD~1", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/HEAD^", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/commits/main", "--method", "GET", "-H", ShaHeader],
        ["api", "user/repos", "--method", "GET", "-H", ContentsHeader],
        ["api", "search/code?q=password", "--method", "GET", "-H", ContentsHeader],
        ["api", "notifications", "--method", "GET", "-H", ContentsHeader],
        ["api", "gists", "--method", "GET", "-H", ContentsHeader],
        ["api", "graphql", "--method", "GET", "-H", ContentsHeader],
        ["api", "rate_limit", "--method", "GET", "-H", ContentsHeader],
        ["api", "..", "--method", "GET", "-H", ContentsHeader],
        ["api", "../repos/o/r/commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/../../../user", "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/commits/HEAD/../../../../user", "--method", "GET", "-H", ShaHeader],
        ["api", "repos/o/r/contents/a/../../../../user?ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "repos/o/r/contents/a%2F..%2F..%2Fuser?ref=" + Sha40, "--method", "GET", "-H", ContentsHeader],
        ["api", "https://api.github.com/repos/o/r/commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "http://localhost/repos/o/r/commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "//evil.example.net/repos/o/r/commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "@repos/o/r/commits/HEAD", "--method", "GET", "-H", ShaHeader],
        ["api", "-X", "--method", "GET", "-H", ShaHeader],
        ["api", "--input", "--method", "GET", "-H", ShaHeader],
        ["api", "--hostname", "--method", "GET", "-H", ShaHeader]);

    [Theory]
    [MemberData(nameof(Rejected))]
    public void Every_bypass_attempt_is_refused_for_a_repository_that_is_not_allowlisted(string[] arguments) =>
        Assert.NotNull(Check(arguments));

    [Theory]
    [MemberData(nameof(Rejected))]
    public async Task A_bypass_attempt_starts_no_process(string[] arguments)
    {
        var runner = FakeProcessRunner.Returning();
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.InvokeAsync(arguments, TimeSpan.FromSeconds(5), Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public void The_same_header_variants_are_refused_for_the_allowlisted_repository_too()
    {
        // The exemption is not a second way in for a header, a flag or a method on the repository that IS allowed.
        string endpoint = $"repos/{Allowed}/pulls/7/files?per_page=100";
        Assert.NotNull(Check("api", endpoint, "--method", "GET", "-H", ContentsHeader));
        Assert.NotNull(Check("api", endpoint, "--method", "GET", "-H", "X-Foo: bar"));
        Assert.NotNull(Check("api", endpoint, "--method", "GET", "--paginate", "-H", ContentsHeader));
        Assert.NotNull(Check("api", $"repos/{Allowed}/contents/a.cs?ref=main", "--method", "GET", "-H", ContentsHeader));
        Assert.NotNull(Check("api", $"repos/{Allowed}/contents/a.cs?ref=main", "--method", "GET", "-H", "Authorization: x"));
        Assert.NotNull(Check("api", $"repos/{Allowed}/contents/a.cs?ref={Sha40}", "--method", "POST", "-H", ContentsHeader));
        Assert.NotNull(Check("api", $"repos/{Allowed}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", ContentsHeader, "-f", "x=y"));
        Assert.NotNull(Check("api", $"repos/{Allowed}/contents/a.cs?ref={Sha40}", "--method", "GET", "-H", ContentsHeader, "-H", "X: y"));
        Assert.NotNull(Check("api", $"repos/{Allowed}/commits/HEAD", "--method", "GET", "-H", ContentsHeader));
        Assert.NotNull(Check("api", $"repos/{Allowed}/commits/HEAD", "--method", "GET", "-H", ShaHeader, "--input", "x"));
        Assert.NotNull(Check("api", $"repos/{Allowed}/git/refs", "--method", "GET", "-H", ShaHeader));
    }

    [Fact]
    public void An_exempt_looking_list_with_a_non_exempt_endpoint_does_not_fall_back_to_the_old_allowlist_path()
    {
        // HasShape routes any 6-argument api list with '-H' at index 4 to the exempt check ONLY. Before that routing the same
        // lists went through CheckApi, which refused every -H. Both must still refuse, including for the allowlisted repo.
        Assert.NotNull(Check("api", $"repos/{Allowed}/pulls/7", "--method", "GET", "-H", "Accept: x"));
        Assert.NotNull(Check("api", $"repos/{Allowed}", "--method", "GET", "-H", "Accept: x"));
        Assert.NotNull(Check("api", $"repos/{Allowed}/pulls/7/files", "--method", "GET", "-H", "Accept: x"));
    }

    [Fact]
    public void An_argument_longer_than_the_exempt_limit_is_refused_and_the_old_limit_still_binds_everywhere_else()
    {
        // The 2048 limit applies only to the exact 6-argument outline. A 513 character argument elsewhere is still too long.
        string longPath = new('a', 600);
        Assert.NotNull(Check("api", $"repos/{Allowed}/contents/{longPath}?ref=main", "--method", "GET"));
        Assert.NotNull(Check("api", $"repos/{Allowed}/contents/a?ref=main", "--method", "GET", new string('x', 513)));
        Assert.NotNull(Check("pr", "view", "7", "--repo", new string('x', 513)));

        // And a 6-argument exempt outline with an argument over 2048 is refused (here by length, not by shape).
        Assert.NotNull(Check("api", $"repos/{Other}/contents/{new string('a', 2100)}?ref={Sha40}", "--method", "GET", "-H", ContentsHeader));
        Assert.NotNull(Check("api", $"repos/{Other}/commits/HEAD", "--method", "GET", "-H", new string('x', 2049)));
        Assert.NotNull(Check("api", $"repos/{Other}/commits/HEAD", "--method", "GET", "-H" + new string('x', 2049), ShaHeader));
    }

    [Fact]
    public void The_longest_valid_path_in_multibyte_text_exceeds_the_argument_limit_and_is_refused_without_a_process()
    {
        // 383 two-byte characters is a valid ContextPath but encodes to 2286 characters: over the 2048 argument limit.
        string path = string.Join('/', Enumerable.Repeat(new string('\u00e9', 127), 3));
        Assert.True(PrTooling.Core.Model.ContextPath.IsValid(path));
        string[] arguments = GhContextRead.ContentsArguments(TestValues.Allowed, path, Sha40);
        Assert.True(arguments[1].Length > GhContextRead.MaxArgumentLength);

        Assert.NotNull(GhArgumentPolicy.Check(arguments, TestValues.AllowedSet));
    }

    [Fact]
    public async Task The_longest_valid_path_in_multibyte_text_is_refused_by_the_typed_call_before_a_process_starts()
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);
        string path = string.Join('/', Enumerable.Repeat(new string('\u00e9', 127), 3));

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.ContentsObjectAsync(TestValues.Allowed, path, Sha40, Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    public static TheoryData<string[]> AlsoAccepted { get; } = new(
        // Literal characters that are legal file names and must survive exactly: a percent sign that is itself encoded,
        // dots inside a name, a name that merely looks like an option, and a repository whose name ends in .git.
        Contents("a%2500b"),
        Contents("a%25"),
        Contents("..a"),
        Contents("a.."),
        Contents(".a/b."),
        Contents("a/...", Sha40),
        Contents("--field"),
        Contents("-f"),
        Contents("-H"),
        Contents("a%26b"),
        Contents("a%3Ab"),
        Contents("a%5Bb%5D"),
        Contents("a%2B%2B"),
        Contents("a/%E2%80%8Bb"),
        Contents("%C3%A9"),
        Contents("e%CC%81"),
        Contents("%EF%BC%8F"),
        Contents("%EF%BC%8E%EF%BC%8E/a"),
        Contents(".git/config"),
        Contents("a", Sha40, "owner/repo.git"),
        Contents("a", Sha40, "owner/.hidden"),
        Contents("a", Sha40, "o/r"),
        Contents("a", Sha40, "0/0"),
        Contents("a", Sha40, new string('o', 39) + "/" + new string('r', 100)),
        Head("owner/repo.git"),
        Head("OWNER/REPO"));

    [Theory]
    [MemberData(nameof(AlsoAccepted))]
    public void Legal_awkward_names_are_accepted_exactly_as_encoded(string[] arguments) => Assert.Null(Check(arguments));

    [Fact]
    public void Percent_encoding_is_applied_exactly_once_so_a_literal_percent_cannot_smuggle_an_encoded_character()
    {
        // The file whose name is the 5 characters a%00b is requested as a%2500b, never as a%00b.
        string[] arguments = GhContextRead.ContentsArguments(TestValues.Allowed, "a%00b", Sha40);

        Assert.Equal($"repos/{Allowed}/contents/a%2500b?ref={Sha40}", arguments[1]);
        Assert.Null(GhArgumentPolicy.Check(arguments, TestValues.AllowedSet));
        Assert.DoesNotContain('\0', arguments[1]);
    }

    [Fact]
    public void Unicode_is_encoded_by_its_UTF8_bytes_without_normalisation_so_NFC_and_NFD_stay_two_different_paths()
    {
        string nfc = GhContextRead.ContentsArguments(TestValues.Allowed, "\u00e9", Sha40)[1];
        string nfd = GhContextRead.ContentsArguments(TestValues.Allowed, "e\u0301", Sha40)[1];
        string fullwidthSlash = GhContextRead.ContentsArguments(TestValues.Allowed, "a\uFF0Fb", Sha40)[1];

        Assert.Equal($"repos/{Allowed}/contents/%C3%A9?ref={Sha40}", nfc);
        Assert.Equal($"repos/{Allowed}/contents/e%CC%81?ref={Sha40}", nfd);
        Assert.Equal($"repos/{Allowed}/contents/a%EF%BC%8Fb?ref={Sha40}", fullwidthSlash);
        Assert.DoesNotContain("/b?", fullwidthSlash.Replace($"repos/{Allowed}/contents/a", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a/../b")]
    [InlineData("a/./b")]
    [InlineData("a//b")]
    [InlineData("a/")]
    [InlineData("/a")]
    [InlineData("a\0b")]
    [InlineData("a\nb")]
    [InlineData("a\u202eb")]
    public async Task A_hostile_path_is_refused_by_the_typed_call_for_a_repository_that_is_not_allowlisted(string path)
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);
        RepositoryName other = RepositoryName.TryParse(Other, out RepositoryName? parsed) ? parsed : throw new InvalidOperationException();

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.ContentsObjectAsync(other, path, Sha40, Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Theory]
    [InlineData("0123456789ABCDEF0123456789abcdef01234567")]
    [InlineData("0123456789abcdef0123456789abcdef0123456")]
    [InlineData("0123456789abcdef0123456789abcdef01234567\n")]
    [InlineData("HEAD")]
    [InlineData("")]
    public async Task A_bad_sha_is_refused_by_the_typed_call_before_a_process_starts(string sha)
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.ContentsObjectAsync(TestValues.Allowed, "a.cs", sha, Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public void A_null_in_the_list_or_a_null_list_is_not_an_exempt_shape()
    {
        string[] withNull = [.. Contents()];
        withNull[1] = null!;
        Assert.NotNull(Check(withNull));
        Assert.Throws<ArgumentNullException>(() => GhArgumentPolicy.Check(null!, TestValues.AllowedSet));
    }

    [Fact]
    public void The_exempt_shapes_are_exactly_two_so_no_other_six_argument_api_list_is_reachable()
    {
        // Property check over a small grid: of every 6-argument list built from plausible pieces, only the two exact
        // shapes (any repository) pass the policy for a repository that is not on the allowlist.
        string[] endpoints = [Contents()[1], Head()[1], $"repos/{Other}/pulls/1", $"repos/{Other}/contents/a", "user"];
        string[] methods = ["GET", "POST"];
        string[] headers = [ContentsHeader, ShaHeader, "X-Foo: bar", "Accept: */*"];
        var accepted = new List<string[]>();
        foreach (string endpoint in endpoints)
        {
            foreach (string method in methods)
            {
                foreach (string header in headers)
                {
                    string[] list = ["api", endpoint, "--method", method, "-H", header];
                    if (Check(list) is null)
                    {
                        accepted.Add(list);
                    }
                }
            }
        }

        Assert.Equal(
            [
                ["api", Contents()[1], "--method", "GET", "-H", ContentsHeader],
                ["api", Head()[1], "--method", "GET", "-H", ShaHeader],
            ],
            accepted.ToArray());
    }
}
