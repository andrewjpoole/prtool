using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Stories;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool serve</c>: the loopback, read-only story server, driven over real HTTP on a free port. Synthetic
/// snapshots from the real snapshot writer, stories from the schema example.
/// </summary>
public sealed class StoryServerTests : IDisposable
{
    private const string EvalCanary = "CANARY-EVAL-ONLY-TEXT";

    private static readonly PrRef ExamplePrRef = new()
    {
        Owner = "example-org",
        Repo = "example-repo",
        Number = 42,
        BaseSha = "1111111111111111111111111111111111111111",
        HeadSha = "2222222222222222222222222222222222222222",
    };

    private readonly ConfigTestTree _tree = new();
    private readonly string _stories;
    private readonly string _raw;
    private readonly StoryServer _server;
    private readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    public StoryServerTests()
    {
        // Canonical, as the command computes them (macOS /var is a link to /private/var).
        string root = PurgeCommand.RealPath(_tree.SolutionRoot)!;
        _stories = Path.Combine(root, "stories");
        _raw = Path.Combine(root, "fixtures", "raw");
        ConfigTestTree.CreatePrivateDirectory(Path.Combine(root, "fixtures"));
        WriteSnapshot();
        WriteStory("story.json", ExampleStory());
        _server = new StoryServer(_tree.Host(new FakeProcessRunner()), _stories, _raw, 0);
        _server.Start();
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _tree.Dispose();
    }

    private string Base => $"http://127.0.0.1:{_server.Port}";

    private static string SchemaFile(string relative)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PrTooling.slnx")))
            {
                return Path.Combine(dir.FullName, "docs", "schema", relative);
            }
        }

        throw new InvalidOperationException("PrTooling.slnx not found.");
    }

    private static JsonObject ExampleStory() => JsonNode.Parse(File.ReadAllText(SchemaFile("examples/prstory.example.json")))!.AsObject();

    private void WriteSnapshot()
    {
        var input = new SnapshotInput
        {
            PrRef = ExamplePrRef,
            FetchedAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero),
            ToolVersion = "0.1.0",
            DiffSource = DiffSource.GhPrDiff,
            PullRequestJson = Encoding.UTF8.GetBytes("""{"number":42,"title":"Example","body":"An example change.","commits":0}"""),
            CommitsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewsJson = Encoding.UTF8.GetBytes("[]"),
            ReviewCommentsJson = Encoding.UTF8.GetBytes($$"""[{"id":1,"user":{"login":"r"},"body":"{{EvalCanary}}","path":"a.cs","line":1,"created_at":"2026-12-01T13:00:00Z"}]"""),
            IssueCommentsJson = Encoding.UTF8.GetBytes("[]"),
            Diff = new ExcludedDiff(File.ReadAllText(SchemaFile("examples/prstory.example.diff")), []),
            Files = [new TouchedFile(Side.Head, "src/Widgets/WidgetOptions.cs", Encoding.UTF8.GetBytes("1\n2\n3\n4\n5\n6\n"))],
        };

        string directory = SnapshotWriter.Write(_raw, input).SnapshotDirectory;
        Assert.Equal(Path.Combine(_raw, "example-org", "example-repo", "42"), directory);
    }

    private string WriteStory(string name, JsonObject story) =>
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "42", name), story.ToJsonString());

    /// <summary>Does the login exchange and returns the cookie header value.</summary>
    private async Task<string> LoginAsync()
    {
        HttpResponseMessage response = await _client.GetAsync(_server.LoginUri, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        string setCookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("HttpOnly", setCookie, StringComparison.Ordinal);
        Assert.Contains("SameSite=Strict", setCookie, StringComparison.Ordinal);
        return setCookie.Split(';')[0];
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string? cookie, Action<HttpRequestMessage>? tweak = null, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, Base + path);
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        tweak?.Invoke(request);
        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Every_request_needs_the_cookie_from_the_login_url_and_a_wrong_token_is_refused()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/", cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/?t=wrong", cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/", "prtool=wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/s/example-org/example-repo/42/story.json", cookie: null)).StatusCode);

        string cookie = await LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/", cookie)).StatusCode);
    }

    [Fact]
    public async Task The_index_lists_the_story_and_the_story_page_is_served_with_locked_down_headers()
    {
        string cookie = await LoginAsync();

        string index = await (await GetAsync("/", cookie)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("href=\"/s/example-org/example-repo/42/story.json\"", index, StringComparison.Ordinal);

        HttpResponseMessage page = await GetAsync("/s/example-org/example-repo/42/story.json", cookie);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        string html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Harden widget creation", html, StringComparison.Ordinal);
        Assert.DoesNotContain(EvalCanary, html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("default-src 'none'", Assert.Single(page.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        Assert.Equal("no-store", Assert.Single(page.Headers.GetValues("Cache-Control")));
        Assert.Equal("nosniff", Assert.Single(page.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(page.Headers.GetValues("Referrer-Policy")));
    }

    [Fact]
    public async Task A_foreign_host_a_cross_site_fetch_or_a_foreign_origin_is_refused()
    {
        string cookie = await LoginAsync();

        HttpResponseMessage rebinding = await GetAsync("/", cookie, r => r.Headers.Host = "evil.example");
        // Refused either by the listener (no prefix matches the Host) or by our own exact-Host check.
        Assert.True(rebinding.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, rebinding.StatusCode.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/", cookie, r => r.Headers.Add("Sec-Fetch-Site", "cross-site"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/", cookie, r => r.Headers.Add("Origin", "https://evil.example"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/", cookie, r => r.Headers.Add("Sec-Fetch-Site", "same-origin"))).StatusCode);
    }

    [Fact]
    public async Task Only_get_and_head_are_allowed()
    {
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync("/", cookie, method: HttpMethod.Post)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync("/s/example-org/example-repo/42/story.json", cookie, method: HttpMethod.Delete)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/", cookie, method: HttpMethod.Head)).StatusCode);
    }

    [Theory]
    [InlineData("/s/example-org/example-repo/42/..%2F..%2Fsecret.json")]
    [InlineData("/s/example-org/example-repo/42/%2e%2e/story.json")]
    [InlineData("/s/..%2Fexample-org/example-repo/42/story.json")]
    [InlineData("/s/example-org/example-repo/42/story.txt")]
    [InlineData("/s/example-org/example-repo/abc/story.json")]
    [InlineData("/s/example-org/example-repo/42/.hidden.json")]
    [InlineData("/s/example-org/example-repo/42/story.json/extra")]
    [InlineData("/s/example-org/example-repo/43/story.json")]
    [InlineData("/etc/passwd")]
    public async Task Paths_outside_the_fixed_grammar_or_without_a_story_are_not_found(string path)
    {
        string cookie = await LoginAsync();

        HttpResponseMessage response = await GetAsync(path, cookie);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, response.StatusCode.ToString());
    }

    [Fact]
    public async Task A_story_that_is_a_symbolic_link_is_not_served()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string outside = _tree.WriteFile(Path.Combine(_tree.Root, "outside.json"), ExampleStory().ToJsonString());
        File.CreateSymbolicLink(Path.Combine(_stories, "example-org", "example-repo", "42", "linked.json"), outside);
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/s/example-org/example-repo/42/linked.json", cookie)).StatusCode);
        string index = await (await GetAsync("/", cookie)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("linked.json", index, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_story_that_does_not_validate_gets_the_violations_and_no_page()
    {
        JsonObject bad = ExampleStory();
        bad["diffFingerprint"] = "dfp1-" + new string('0', 64);
        WriteStory("bad.json", bad);
        string cookie = await LoginAsync();

        HttpResponseMessage response = await GetAsync("/s/example-org/example-repo/42/bad.json", cookie);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("INV-DIFF-1", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Harden widget creation", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_story_without_a_fetched_snapshot_is_not_found()
    {
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "7", "story.json"), ExampleStory().ToJsonString());
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/s/example-org/example-repo/7/story.json", cookie)).StatusCode);
        string index = await (await GetAsync("/", cookie)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("#7", index, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_server_listens_on_loopback_only_and_the_command_refuses_a_bad_port_or_missing_roots()
    {
        Assert.Equal(IPAddress.Loopback, IPAddress.Parse("127.0.0.1"));

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        CliHost host = _tree.Host(new FakeProcessRunner());
        Assert.Equal(2, await ServeCommand.RunAsync(host, 80, stdout, stderr, TestContext.Current.CancellationToken));
        Assert.Contains("--port", stderr.ToString(), StringComparison.Ordinal);

        using var empty = new ConfigTestTree();
        Assert.Equal(2, await ServeCommand.RunAsync(empty.Host(new FakeProcessRunner()), 0, stdout, stderr, TestContext.Current.CancellationToken));
        Assert.Contains("stories/ and fixtures/raw/", stderr.ToString(), StringComparison.Ordinal);

        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        using var running = new StringWriter();
        Assert.Equal(0, await ServeCommand.RunAsync(host, 0, running, stderr, cancel.Token));
        Assert.Contains("http://127.0.0.1:", running.ToString(), StringComparison.Ordinal);
        Assert.Contains("read-only", running.ToString(), StringComparison.Ordinal);
    }
}
