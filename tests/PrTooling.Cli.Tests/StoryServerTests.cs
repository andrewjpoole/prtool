using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Stories;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Model;
using PrTooling.GitHub;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool serve</c>: the loopback JSON API and static file server, driven over real HTTP on a free port.
/// Synthetic snapshots from the real snapshot writer, stories from the schema example (4 units: one
/// significant hunk, two supporting hunks, one trivial whole-file unit).
/// </summary>
public sealed partial class StoryServerTests : IDisposable
{
    private const string EvalCanary = "CANARY-EVAL-ONLY-TEXT";
    private const string StoryApiUrl = "/api/story/example-org/example-repo/42/story.json";
    private const string ReviewApiUrl = "/api/review/example-org/example-repo/42/story.json";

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
    private readonly string _reviews;
    private readonly string _web;
    private readonly StoryServer _server;
    private readonly FakeProcessRunner _gh;
    private TimeSpan _clockSkew = TimeSpan.Zero;
    private readonly HttpClient _client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    public StoryServerTests()
    {
        // Canonical, as the command computes them (macOS /var is a link to /private/var).
        string root = PurgeCommand.RealPath(_tree.SolutionRoot)!;
        _stories = Path.Combine(root, "stories");
        _raw = Path.Combine(root, "fixtures", "raw");
        _reviews = Path.Combine(root, "reviews");
        _web = Path.Combine(root, "web", "dist");
        ConfigTestTree.CreatePrivateDirectory(Path.Combine(root, "fixtures"));
        WriteSnapshot();
        WriteStory("story.json", ExampleStory());
        _tree.WriteFile(Path.Combine(_web, "index.html"), "<!doctype html><title>app</title><script type=\"module\" src=\"/assets/app.js\"></script>");
        _tree.WriteFile(Path.Combine(_web, "assets", "app.js"), "console.log('app');");
        _tree.WriteFile(Path.Combine(_web, "assets", "app.css"), "body{}");
        _tree.WriteFile(Path.Combine(_web, "assets", "evil.exe"), "MZ");
        _gh = new FakeProcessRunner(r => GhReply(r));
        _server = new StoryServer(
            _tree.Host(new FakeProcessRunner()) with { Clock = new ManualClock(() => DateTimeOffset.UtcNow + _clockSkew) },
            _stories,
            _raw,
            _reviews,
            _web,
            0,
            () => new GhClient(_gh, new GhOptions("/opt/fake/bin/gh"), new InterimStderrRedactor()));
        _server.Start();
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
        _tree.Dispose();
    }

    private string Base => $"http://127.0.0.1:{_server.Port}";

    private string ProgressFile => Path.Combine(_reviews, "example-org", "example-repo", "42", "progress.json");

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

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;

    private async Task<JsonNode> StoryAsync(string cookie)
    {
        HttpResponseMessage response = await GetAsync(StoryApiUrl, cookie);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await JsonAsync(response);
    }

    private async Task<HttpResponseMessage> PostAsync(string cookie, string body, string path = ReviewApiUrl, string? origin = "same", string? site = "same-origin", string contentType = "application/json")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Base + path) { Content = new StringContent(body, Encoding.UTF8, contentType) };
        request.Headers.Add("Cookie", cookie);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin == "same" ? Base : origin);
        }

        if (site is not null)
        {
            request.Headers.Add("Sec-Fetch-Site", site);
        }

        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Mark(string scope, string key, bool to = true) =>
        new JsonObject { ["scope"] = scope, ["key"] = key, ["to"] = to }.ToJsonString();

    private static int Reviewed(JsonNode node) => node["reviewed"]!.AsArray().Count;

    // ---- login, headers, request screening ----

    [Fact]
    public async Task Every_request_needs_the_cookie_from_the_login_url_and_a_wrong_token_is_refused()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/", cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/?t=wrong", cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/", "prtool=wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(StoryApiUrl, cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/api/stories", cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/assets/app.js", cookie: null)).StatusCode);

        string cookie = await LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/", cookie)).StatusCode);
    }

    [Fact]
    public async Task A_foreign_host_a_cross_site_fetch_or_a_foreign_origin_is_refused()
    {
        string cookie = await LoginAsync();

        HttpResponseMessage rebinding = await GetAsync("/api/stories", cookie, r => r.Headers.Host = "evil.example");
        // Refused either by the listener (no prefix matches the Host) or by our own exact-Host check.
        Assert.True(rebinding.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, rebinding.StatusCode.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/api/stories", cookie, r => r.Headers.Add("Sec-Fetch-Site", "cross-site"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/api/stories", cookie, r => r.Headers.Add("Origin", "https://evil.example"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/api/stories", cookie, r => r.Headers.Add("Sec-Fetch-Site", "same-origin"))).StatusCode);
    }

    [Fact]
    public async Task Only_get_and_head_are_allowed_except_the_one_review_post()
    {
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync("/", cookie, method: HttpMethod.Post)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync(StoryApiUrl, cookie, method: HttpMethod.Delete)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync(StoryApiUrl, cookie, method: HttpMethod.Put)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync("/api/stories", cookie, method: HttpMethod.Head)).StatusCode);
    }

    // ---- the API ----

    [Fact]
    public async Task The_story_list_names_each_story_that_has_a_snapshot()
    {
        string cookie = await LoginAsync();
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "7", "nosnapshot.json"), ExampleStory().ToJsonString());

        JsonNode list = await JsonAsync(await GetAsync("/api/stories", cookie));

        JsonNode only = Assert.Single(list["stories"]!.AsArray())!;
        Assert.Equal("example-org", only["owner"]!.GetValue<string>());
        Assert.Equal(42, only["number"]!.GetValue<int>());
        Assert.Equal("story.json", only["file"]!.GetValue<string>());
    }

    [Fact]
    public async Task The_story_endpoint_returns_units_groups_changes_and_progress_with_locked_down_headers()
    {
        string cookie = await LoginAsync();

        HttpResponseMessage response = await GetAsync(StoryApiUrl, cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("application/json", response.Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);
        Assert.Contains("default-src 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        Assert.Equal("no-store", Assert.Single(response.Headers.GetValues("Cache-Control")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        // Not no-referrer: browsers then send "Origin: null" on posts and every mark would be refused.
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));

        string raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(EvalCanary, raw, StringComparison.Ordinal);
        JsonNode story = JsonNode.Parse(raw)!;
        Assert.Equal("Example", story["pr"]!["title"]!.GetValue<string>());
        Assert.Equal(4, story["units"]!.AsArray().Count);
        Assert.Equal(3, story["groups"]!.AsArray().Count);
        Assert.Equal(6, story["changes"]!.AsArray().Count);
        Assert.Empty(story["reviewed"]!.AsArray());
        Assert.False(story["stale"]!.GetValue<bool>());
        Assert.StartsWith("dfp1-", story["fingerprint"]!.GetValue<string>(), StringComparison.Ordinal);
        JsonNode hunk = story["units"]!.AsArray().First(u => u!["unit"]!.GetValue<string>() == "hunk")!;
        Assert.Contains("@@", hunk["text"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Control_and_bidirectional_override_characters_in_the_story_are_replaced_before_they_leave_the_server()
    {
        JsonObject story = ExampleStory();
        story["groups"]![0]!["title"] = "Harden \u202Egnirts\u202C widget \u001B[31mred";
        WriteStory("story.json", story);
        string cookie = await LoginAsync();

        JsonNode served = await StoryAsync(cookie);

        string title = served["groups"]![0]!["title"]!.GetValue<string>();
        Assert.DoesNotContain('\u202E', title);
        Assert.DoesNotContain('\u001B', title);
        Assert.Contains('\uFFFD', title);
    }

    [Theory]
    [InlineData("/api/story/example-org/example-repo/42/..%2F..%2Fsecret.json")]
    [InlineData("/api/story/example-org/example-repo/42/%2e%2e/story.json")]
    [InlineData("/api/story/..%2Fexample-org/example-repo/42/story.json")]
    [InlineData("/api/story/example-org/example-repo/42/story.txt")]
    [InlineData("/api/story/example-org/example-repo/abc/story.json")]
    [InlineData("/api/story/example-org/example-repo/42/.hidden.json")]
    [InlineData("/api/story/example-org/example-repo/42/story.json/extra")]
    [InlineData("/api/story/example-org/example-repo/43/story.json")]
    [InlineData("/api/nothing")]
    [InlineData("/etc/passwd")]
    public async Task Paths_outside_the_fixed_grammar_or_without_a_story_are_not_found(string path)
    {
        string cookie = await LoginAsync();

        HttpResponseMessage response = await GetAsync(path, cookie);

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, response.StatusCode.ToString());
    }

    [Fact]
    public async Task A_story_that_is_a_symbolic_link_is_not_served_or_listed()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string outside = _tree.WriteFile(Path.Combine(_tree.Root, "outside.json"), ExampleStory().ToJsonString());
        File.CreateSymbolicLink(Path.Combine(_stories, "example-org", "example-repo", "42", "linked.json"), outside);
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/api/story/example-org/example-repo/42/linked.json", cookie)).StatusCode);
        string list = await (await GetAsync("/api/stories", cookie)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("linked.json", list, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_story_that_does_not_validate_gets_the_violations_and_no_story()
    {
        JsonObject bad = ExampleStory();
        bad["diffFingerprint"] = "dfp1-" + new string('0', 64);
        WriteStory("bad.json", bad);
        string cookie = await LoginAsync();

        HttpResponseMessage response = await GetAsync("/api/story/example-org/example-repo/42/bad.json", cookie);

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("INV-DIFF-1", body, StringComparison.Ordinal);
        Assert.DoesNotContain("units", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_story_without_a_fetched_snapshot_is_not_found()
    {
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "7", "story.json"), ExampleStory().ToJsonString());
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/api/story/example-org/example-repo/7/story.json", cookie)).StatusCode);
    }

    // ---- rabbit holes: schema 1.2 stories, the file route and deep links ----

    private const string OtherSha = "5555555555555555555555555555555555555555";
    private const string FileApi = "/api/file/example-org/example-repo/42";
    private const string Touched = "src/Widgets/WidgetOptions.cs";

    private string SnapshotDirectory => Path.Combine(_raw, "example-org", "example-repo", "42");

    private void CacheContext(string owner, string repo, string sha, string path, string text) =>
        Assert.Equal(ContextAddOutcome.Added, ContextFiles.Open(SnapshotDirectory).Add(owner, repo, sha, path, Encoding.UTF8.GetBytes(text), DateTimeOffset.UnixEpoch).Outcome);

    private async Task<(HttpStatusCode Status, JsonNode Body, string Raw)> FileAsync(string query, string? cookie = null)
    {
        HttpResponseMessage response = await GetAsync($"{FileApi}?{query}", cookie ?? await LoginAsync());
        string raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        return (response.StatusCode, JsonNode.Parse(raw)!, raw);
    }

    [Fact]
    public async Task A_schema_1_2_story_comes_back_with_every_tour_field_untouched()
    {
        JsonObject story = ExampleStory();
        Assert.Equal("1.2", story["schemaVersion"]!.GetValue<string>());
        CacheContext("other-org", "other-repo", OtherSha, "lib/Deep.cs", "a\nb\nc\n");
        story["tours"]!.AsArray().Add(JsonNode.Parse($$$"""
            {"id":"rh","title":"A rabbit hole","summary":"Dives into another repo.","groupId":"g0",
             "origin":{"path":"src/Widgets/WidgetService.cs","side":"head","startLine":12,"endLine":12},
             "steps":[
               {"anchor":{"path":"src/Widgets/WidgetOptions.cs","side":"head","startLine":1,"endLine":2},"depth":0,"note":"Start here."},
               {"anchor":{"path":"lib/Deep.cs","side":"head","startLine":1,"endLine":2,"source":{"owner":"other-org","repo":"other-repo","sha":"{{{OtherSha}}}"}},"depth":1,"note":"Deeper, in another repository."}]}
            """));
        WriteStory("story.json", story);
        string cookie = await LoginAsync();

        JsonNode served = await StoryAsync(cookie);

        Assert.True(JsonNode.DeepEquals(story["tours"], served["tours"]), served["tours"]!.ToJsonString());
        JsonNode second = served["tours"]![1]!;
        Assert.Equal("g0", second["groupId"]!.GetValue<string>());
        Assert.Equal(1, second["steps"]![1]!["depth"]!.GetValue<int>());
        Assert.Equal(OtherSha, second["steps"]![1]!["anchor"]!["source"]!["sha"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_1_2_story_whose_context_stop_is_not_cached_does_not_validate()
    {
        JsonObject story = ExampleStory();
        story["tours"]!.AsArray().Add(JsonNode.Parse($$$"""
            {"id":"rh","title":"x","steps":[{"anchor":{"path":"lib/Deep.cs","side":"head","startLine":1,"endLine":1,"source":{"owner":"other-org","repo":"other-repo","sha":"{{{OtherSha}}}"}},"depth":0}]}
            """));
        WriteStory("story.json", story);

        HttpResponseMessage response = await GetAsync(StoryApiUrl, await LoginAsync());

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
    }

    [Fact]
    public async Task The_picker_lists_only_files_that_parse_as_a_story()
    {
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "42", "spec.json"), """{"id":"t","title":"a tour spec","steps":[]}""");
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "42", "ops.json"), """{"ops":[{"op":"removeTour","id":"t1"}]}""");
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "42", "array.json"), "[1,2]");
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "42", "null.json"), "null");
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "42", "broken.json"), "{not json");
        _tree.WriteFile(Path.Combine(_stories, "example-org", "example-repo", "42", "empty.json"), string.Empty);
        WriteStory("story.edit-1.json", ExampleStory());
        string cookie = await LoginAsync();

        HttpResponseMessage response = await GetAsync("/api/stories", cookie);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string[] files = [.. (await JsonAsync(response))["stories"]!.AsArray().Select(s => s!["file"]!.GetValue<string>())];
        Assert.Equal(["story.edit-1.json", "story.json"], files);
    }

    [Fact]
    public async Task The_file_route_has_the_same_guards_as_the_other_routes()
    {
        string url = $"{FileApi}?path={Touched}";
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(url, cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(url, "prtool=wrong")).StatusCode);
        HttpResponseMessage rebinding = await GetAsync(url, cookie, r => r.Headers.Host = "evil.example");
        Assert.True(rebinding.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound, rebinding.StatusCode.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(url, cookie, r => r.Headers.Add("Origin", "https://evil.example"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(url, cookie, r => r.Headers.Add("Sec-Fetch-Site", "cross-site"))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync(url, cookie, method: HttpMethod.Post)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(url, cookie, r => r.Headers.Add("Sec-Fetch-Site", "same-origin"))).StatusCode);
    }

    [Theory]
    [InlineData("/api/file/example-org/example-repo/42/")]
    [InlineData("/api/file/example-org/example-repo/42/extra")]
    [InlineData("/api/file/example-org/example-repo/4x")]
    [InlineData("/api/file/example-org/../42")]
    [InlineData("/api/file/example-org/%2e%2e/42")]
    [InlineData("/api/file/example-org%2Fexample-repo/42")]
    public async Task File_urls_outside_the_fixed_grammar_are_not_found(string url)
    {
        HttpResponseMessage response = await GetAsync(url + $"?path={Touched}", await LoginAsync());

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, response.StatusCode.ToString());
    }

    [Fact]
    public async Task A_touched_file_is_served_as_numbered_lines_with_the_documented_shape()
    {
        (HttpStatusCode status, JsonNode body, _) = await FileAsync($"path={Touched}&side=head");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(Touched, body["path"]!.GetValue<string>());
        Assert.Equal("head", body["side"]!.GetValue<string>());
        Assert.Null(body["repo"]);
        Assert.Null(body["sha"]);
        Assert.Equal(6, body["totalLines"]!.GetValue<int>());
        Assert.Equal(1, body["from"]!.GetValue<int>());
        Assert.Equal(6, body["to"]!.GetValue<int>());
        Assert.False(body["truncated"]!.GetValue<bool>());
        Assert.Equal(["1", "2", "3", "4", "5", "6"], body["lines"]!.AsArray().Select(l => l!["text"]!.GetValue<string>()));
        Assert.Equal([1, 2, 3, 4, 5, 6], body["lines"]!.AsArray().Select(l => l!["n"]!.GetValue<int>()));
    }

    [Fact]
    public async Task A_window_selects_lines_and_the_side_defaults_to_head()
    {
        (_, JsonNode body, _) = await FileAsync($"path={Touched}&from=2&to=4");
        (_, JsonNode single, _) = await FileAsync($"path={Touched}&from=5&to=500");

        Assert.Equal([2, 3, 4], body["lines"]!.AsArray().Select(l => l!["n"]!.GetValue<int>()));
        Assert.Equal(2, body["from"]!.GetValue<int>());
        Assert.Equal(4, body["to"]!.GetValue<int>());
        Assert.Equal(6, single["to"]!.GetValue<int>());
        Assert.False(single["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public async Task The_base_side_of_a_file_without_one_is_not_fetched_and_names_the_command()
    {
        (HttpStatusCode status, JsonNode body, _) = await FileAsync($"path={Touched}&side=base");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("not-fetched", body["status"]!.GetValue<string>());
        Assert.Equal($"prtool files fetch --snapshot {SnapshotDirectory} {Touched}", body["command"]!.GetValue<string>());
        Assert.Null(body["lines"]);
    }

    [Fact]
    public async Task An_uncached_file_is_not_fetched_and_names_the_command()
    {
        (HttpStatusCode own, JsonNode ownBody, _) = await FileAsync("path=lib/none.cs");
        (HttpStatusCode other, JsonNode otherBody, _) = await FileAsync($"path=lib/none.cs&repo=other-org/other-repo&sha={OtherSha}");

        Assert.Equal(HttpStatusCode.NotFound, own);
        Assert.Equal($"prtool files fetch --snapshot {SnapshotDirectory} lib/none.cs", ownBody["command"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, other);
        Assert.Equal($"prtool files fetch --snapshot {SnapshotDirectory} --repo other-org/other-repo --ref {OtherSha} lib/none.cs", otherBody["command"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("eval-only/review-comments.json")]
    [InlineData("review-comments.json")]
    [InlineData("reviews.json")]
    [InlineData("manifest.json")]
    [InlineData("author-visible/files/head/src/Widgets/WidgetOptions.cs")]
    public async Task Eval_only_and_snapshot_internals_are_never_served(string path)
    {
        (HttpStatusCode status, _, string raw) = await FileAsync($"path={path}");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.DoesNotContain(EvalCanary, raw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("path=../manifest.json")]
    [InlineData("path=src/../../x")]
    [InlineData("path=%2e%2e%2fmanifest.json")]
    [InlineData("path=src%2f..%2fx")]
    [InlineData("path=/etc/passwd")]
    [InlineData("path=src\\x.cs")]
    [InlineData("path=a%00b")]
    [InlineData("path=a%0ab")]
    [InlineData("path=")]
    [InlineData("side=head")]
    [InlineData("path=src/a.cs&side=both")]
    [InlineData("path=src/a.cs&side=HEAD")]
    [InlineData("path=src/a.cs&repo=nope")]
    [InlineData("path=src/a.cs&repo=a/b/c&sha=5555555555555555555555555555555555555555")]
    [InlineData("path=src/a.cs&sha=5555555555555555555555555555555555555555")]
    [InlineData("path=src/a.cs&repo=other-org/other-repo&sha=abc")]
    [InlineData("path=src/a.cs&repo=other-org/other-repo&sha=5555555555555555555555555555555555555555&side=base")]
    [InlineData("path=src/a.cs&repo=other-org/other-repo")]
    [InlineData("path=src/a.cs&from=0")]
    [InlineData("path=src/a.cs&from=x")]
    [InlineData("path=src/a.cs&from=1.5")]
    [InlineData("path=src/a.cs&from=-1")]
    [InlineData("path=src/a.cs&to=0")]
    [InlineData("path=src/a.cs&from=5&to=2")]
    [InlineData("path=src/a.cs&from=99999999999")]
    [InlineData("path=src/a.cs&path=src/b.cs")]
    [InlineData("path=src/a.cs&extra=1")]
    public async Task Invalid_parameters_are_a_bad_request_with_no_detail(string query)
    {
        (HttpStatusCode status, JsonNode body, string raw) = await FileAsync(query);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("bad-request", body["status"]!.GetValue<string>());
        Assert.DoesNotContain("command", raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_hostile_but_well_formed_path_is_not_fetched_and_is_sanitised_in_the_command()
    {
        (HttpStatusCode status, JsonNode body, string raw) = await FileAsync("path=a%E2%80%AEb.cs");

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.DoesNotContain("202E", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain('\u202E', body["command"]!.GetValue<string>());
        Assert.EndsWith("a\uFFFDb.cs", body["command"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_window_that_starts_after_the_last_line_is_a_bad_request()
    {
        (HttpStatusCode status, _, _) = await FileAsync($"path={Touched}&from=7");

        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    [Fact]
    public async Task A_cached_file_of_the_PRs_repository_is_served_at_the_head_sha_without_repo_or_sha()
    {
        CacheContext("Example-Org", "example-repo", ExamplePrRef.HeadSha, "docs/Notes.md", "one\ntwo\n");

        (HttpStatusCode status, JsonNode body, _) = await FileAsync("path=docs/Notes.md");
        (HttpStatusCode explicitStatus, JsonNode explicitBody, _) = await FileAsync($"path=docs/Notes.md&repo=Example-Org/Example-Repo&sha={ExamplePrRef.HeadSha}");
        (HttpStatusCode baseStatus, _, _) = await FileAsync("path=docs/Notes.md&side=base");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("example-org/example-repo", body["repo"]!.GetValue<string>());
        Assert.Equal(ExamplePrRef.HeadSha, body["sha"]!.GetValue<string>());
        Assert.Equal("head", body["side"]!.GetValue<string>());
        Assert.Equal(2, body["totalLines"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.OK, explicitStatus);
        Assert.True(JsonNode.DeepEquals(body, explicitBody));
        Assert.Equal(HttpStatusCode.NotFound, baseStatus);
    }

    [Fact]
    public async Task A_cached_file_of_another_repository_or_commit_needs_repo_and_sha()
    {
        CacheContext("other-org", "other-repo", OtherSha, "lib/Deep.cs", "x\ny\nz");
        CacheContext("example-org", "example-repo", OtherSha, "lib/Older.cs", "old");

        (HttpStatusCode other, JsonNode otherBody, _) = await FileAsync($"path=lib/Deep.cs&repo=other-org/other-repo&sha={OtherSha}");
        (HttpStatusCode sameRepo, JsonNode sameBody, _) = await FileAsync($"path=lib/Older.cs&repo=example-org/example-repo&sha={OtherSha}");
        (HttpStatusCode wrongSha, _, _) = await FileAsync($"path=lib/Deep.cs&repo=other-org/other-repo&sha={ExamplePrRef.HeadSha}");
        (HttpStatusCode noSha, _, _) = await FileAsync("path=lib/Deep.cs&repo=other-org/other-repo");
        (HttpStatusCode defaultMode, _, _) = await FileAsync("path=lib/Deep.cs");

        Assert.Equal(HttpStatusCode.OK, other);
        Assert.Equal("other-org/other-repo", otherBody["repo"]!.GetValue<string>());
        Assert.Equal(OtherSha, otherBody["sha"]!.GetValue<string>());
        Assert.Equal(3, otherBody["totalLines"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.OK, sameRepo);
        Assert.Equal(OtherSha, sameBody["sha"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, wrongSha);
        Assert.Equal(HttpStatusCode.BadRequest, noSha);
        Assert.Equal(HttpStatusCode.NotFound, defaultMode);
    }

    [Fact]
    public async Task A_long_file_is_cut_at_5000_lines_and_the_rest_is_reachable_by_window()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "big.txt", string.Join('\n', Enumerable.Range(1, 6000).Select(i => $"l{i}")) + "\n");

        (_, JsonNode first, _) = await FileAsync("path=big.txt");
        (_, JsonNode rest, _) = await FileAsync("path=big.txt&from=5001");
        (_, JsonNode narrow, _) = await FileAsync("path=big.txt&from=10&to=20");
        (_, JsonNode capped, _) = await FileAsync("path=big.txt&from=2&to=6000");

        Assert.Equal(5000, first["lines"]!.AsArray().Count);
        Assert.True(first["truncated"]!.GetValue<bool>());
        Assert.Equal(6000, first["totalLines"]!.GetValue<int>());
        Assert.Equal(5000, first["to"]!.GetValue<int>());
        Assert.Equal(1000, rest["lines"]!.AsArray().Count);
        Assert.False(rest["truncated"]!.GetValue<bool>());
        Assert.Equal(6000, rest["to"]!.GetValue<int>());
        Assert.Equal(11, narrow["lines"]!.AsArray().Count);
        Assert.False(narrow["truncated"]!.GetValue<bool>());
        Assert.Equal(5000, capped["lines"]!.AsArray().Count);
        Assert.True(capped["truncated"]!.GetValue<bool>());
        Assert.Equal(5001, capped["to"]!.GetValue<int>());
    }

    [Fact]
    public async Task Hostile_file_text_is_sanitised_and_keeps_the_validators_line_count()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "evil.txt", "a\u202Eb\u0007c\n\u2028d\u2029e\u0085f\n\u001b[31mred\r\nlast");

        (HttpStatusCode status, JsonNode body, string raw) = await FileAsync("path=evil.txt");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(4, body["totalLines"]!.GetValue<int>());
        Assert.Equal(["a\uFFFDb\uFFFDc", "\uFFFDd\uFFFDe\uFFFDf", "\uFFFD[31mred", "last"], body["lines"]!.AsArray().Select(l => l!["text"]!.GetValue<string>()));
        Assert.DoesNotContain("\\u202E", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\\u001B", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_empty_file_has_no_lines()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "empty.txt", string.Empty);

        (HttpStatusCode status, JsonNode body, _) = await FileAsync("path=empty.txt");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(0, body["totalLines"]!.GetValue<int>());
        Assert.Empty(body["lines"]!.AsArray());
    }

    [Fact]
    public async Task A_tampered_cache_is_a_cache_error_with_no_content()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/Secret.md", "TAMPER-CANARY\n");
        string stored = Path.Combine(SnapshotDirectory, "context", "example-org", "example-repo", ExamplePrRef.HeadSha, "docs", "Secret.md");
        File.WriteAllText(stored, "FORGED-CANARY\n");

        (HttpStatusCode status, JsonNode body, string raw) = await FileAsync("path=docs/Secret.md");

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        Assert.Equal("cache-error", body["status"]!.GetValue<string>());
        Assert.DoesNotContain("CANARY", raw, StringComparison.Ordinal);
        Assert.Null(body["lines"]);
    }

    [Fact]
    public async Task A_malformed_cache_index_is_a_cache_error_for_a_context_read_but_not_for_a_touched_file()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/A.md", "a\n");
        File.WriteAllText(Path.Combine(SnapshotDirectory, "context", "index.json"), "{broken");

        (HttpStatusCode context, JsonNode body, _) = await FileAsync("path=docs/A.md");
        (HttpStatusCode touched, _, _) = await FileAsync($"path={Touched}");

        Assert.Equal(HttpStatusCode.InternalServerError, context);
        Assert.Equal("cache-error", body["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, touched);
    }

    [Fact]
    public async Task A_snapshot_that_was_not_fetched_has_no_files()
    {
        HttpResponseMessage response = await GetAsync($"/api/file/example-org/example-repo/7?path={Touched}", await LoginAsync());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("/s/example-org/example-repo/42/story.json/h/t1/0")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/t1/12")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/my.tour-2/3")]
    [InlineData("/f/example-org/example-repo/42/story.json")]
    [InlineData("/f/example-org/example-repo/42/story.json?path=a/b.cs&side=head&lines=1-2&repo=o/r&sha=5555555555555555555555555555555555555555")]
    public async Task Deep_links_answer_the_app_shell_with_the_app_policy(string path)
    {
        HttpResponseMessage response = await GetAsync(path, await LoginAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("/assets/app.js", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        string policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("script-src 'self'", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", policy, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/s/example-org/example-repo/42/story.json/h")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/t1")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/t1/")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/t1/x")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/t1/0/extra")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/t1/123456")]
    [InlineData("/s/example-org/example-repo/42/story.json/x/t1/0")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/../0")]
    [InlineData("/s/example-org/example-repo/42/story.json/h/%2e%2e/0")]
    [InlineData("/s/example-org/example-repo/42/story.txt/h/t1/0")]
    [InlineData("/f/example-org/example-repo/42")]
    [InlineData("/f/example-org/example-repo/42/story.txt")]
    [InlineData("/f/example-org/example-repo/42/story.json/extra")]
    [InlineData("/f/example-org/../42/story.json")]
    [InlineData("/f/%2e%2e/example-repo/42/story.json")]
    [InlineData("/x/example-org/example-repo/42/story.json")]
    public async Task Other_deep_paths_are_not_found(string path)
    {
        HttpResponseMessage response = await GetAsync(path, await LoginAsync());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Deep_links_need_the_cookie()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/f/example-org/example-repo/42/story.json", cookie: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/s/example-org/example-repo/42/story.json/h/t1/0", cookie: null)).StatusCode);
    }

    // ---- the app's static files ----

    [Fact]
    public async Task The_app_is_served_at_the_root_and_at_story_routes_with_a_script_src_self_policy()
    {
        string cookie = await LoginAsync();

        foreach (string path in new[] { "/", "/s/example-org/example-repo/42/story.json" })
        {
            HttpResponseMessage response = await GetAsync(path, cookie);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            string policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("script-src 'self'", policy, StringComparison.Ordinal);
            Assert.DoesNotContain("unsafe-inline", policy, StringComparison.Ordinal);
            Assert.DoesNotContain("unsafe-eval", policy, StringComparison.Ordinal);
            Assert.Contains("connect-src 'self'", policy, StringComparison.Ordinal);
            Assert.Contains("frame-ancestors 'none'", policy, StringComparison.Ordinal);
            Assert.Contains("/assets/app.js", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/s/..%2Fx/y/1/z.json", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/s/example-org/example-repo/42/story.txt", cookie)).StatusCode);
    }

    [Fact]
    public async Task Assets_are_served_with_their_type_and_only_from_the_assets_folder_by_a_known_extension()
    {
        string cookie = await LoginAsync();

        HttpResponseMessage js = await GetAsync("/assets/app.js", cookie);
        Assert.Equal(HttpStatusCode.OK, js.StatusCode);
        Assert.StartsWith("text/javascript", js.Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(js.Headers.GetValues("X-Content-Type-Options")));
        Assert.StartsWith("text/css", (await GetAsync("/assets/app.css", cookie)).Content.Headers.ContentType!.ToString(), StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/assets/evil.exe", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/assets/missing.js", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/assets/..%2Findex.html", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/assets/%2e%2e/index.html", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/assets/sub/app.js", cookie)).StatusCode);
    }

    [Fact]
    public async Task A_linked_asset_is_not_served_and_a_missing_build_says_how_to_build_it()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string cookie = await LoginAsync();
        string secret = _tree.WriteFile(Path.Combine(_tree.Root, "secret.js"), "secret");
        File.CreateSymbolicLink(Path.Combine(_web, "assets", "linked.js"), secret);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/assets/linked.js", cookie)).StatusCode);

        File.Delete(Path.Combine(_web, "index.html"));
        HttpResponseMessage missing = await GetAsync("/", cookie);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, missing.StatusCode);
        Assert.Contains("npm ci", await missing.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    // ---- review marking ----

    [Fact]
    public async Task Marking_a_hunk_is_saved_locally_and_unmarking_restores_it()
    {
        string cookie = await LoginAsync();
        const string Hunk = "h1-4f018df856fca1c3";

        HttpResponseMessage marked = await PostAsync(cookie, Mark("hunk", Hunk));

        Assert.Equal(HttpStatusCode.OK, marked.StatusCode);
        JsonNode result = await JsonAsync(marked);
        Assert.Equal(Hunk, Assert.Single(result["reviewed"]!.AsArray())!.GetValue<string>());
        Assert.Equal(4, result["total"]!.GetValue<int>());
        Assert.Equal(1, Reviewed(await StoryAsync(cookie)));

        string saved = File.ReadAllText(ProgressFile);
        Assert.Contains(Hunk, saved, StringComparison.Ordinal);
        Assert.DoesNotContain("Harden widget creation", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("WidgetService", saved, StringComparison.Ordinal);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ProgressFile));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(ProgressFile)!));
        }

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Mark("hunk", Hunk, to: false))).StatusCode);
        Assert.Equal(0, Reviewed(await StoryAsync(cookie)));
    }

    [Fact]
    public async Task Marking_a_category_a_group_a_file_or_everything_marks_exactly_those_units()
    {
        string cookie = await LoginAsync();

        // Trivial: the one whole-file unit. Supporting: two hunks. Significant: the hunk that also has a supporting change.
        Assert.Equal(1, Reviewed(await JsonAsync(await PostAsync(cookie, Mark("class", "trivial")))));
        Assert.Equal(3, Reviewed(await JsonAsync(await PostAsync(cookie, Mark("class", "supporting")))));
        Assert.Equal(1, Reviewed(await JsonAsync(await PostAsync(cookie, Mark("class", "supporting", to: false)))));

        // Group g1 holds c1, c3 and c5: two units. The parent g0 holds three (a unit shared by two children counts once).
        Assert.Equal(3, Reviewed(await JsonAsync(await PostAsync(cookie, Mark("group", "g1")))));
        Assert.Equal(0, Reviewed(await JsonAsync(await PostAsync(cookie, Mark("all", "all", to: false)))));
        Assert.Equal(3, Reviewed(await JsonAsync(await PostAsync(cookie, Mark("group", "g0")))));

        // A file key comes from the story's own units.
        JsonNode story = await StoryAsync(cookie);
        string fileId = story["units"]!.AsArray().First(u => u!["unit"]!.GetValue<string>() == "hunk")!["fileId"]!.GetValue<string>();
        await PostAsync(cookie, Mark("all", "all", to: false));
        Assert.True(Reviewed(await JsonAsync(await PostAsync(cookie, Mark("file", fileId)))) >= 1);

        Assert.Equal(4, Reviewed(await JsonAsync(await PostAsync(cookie, Mark("all", "all")))));
    }

    [Fact]
    public async Task A_post_needs_the_cookie_our_origin_a_same_origin_fetch_json_and_a_small_body()
    {
        string cookie = await LoginAsync();
        string good = Mark("all", "all");

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("prtool=wrong", good)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, origin: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, origin: "https://evil.example")).StatusCode);
        // What a browser sends from a page with Referrer-Policy: no-referrer. It must stay refused.
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, origin: "null")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, site: "cross-site")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, site: "none")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, "scope=all&key=all&to=true", contentType: "application/x-www-form-urlencoded")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, good, contentType: "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, good + new string(' ', 9000))).StatusCode);
        Assert.False(File.Exists(ProgressFile));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await PostAsync(cookie, good, path: "/api/stories")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await PostAsync(cookie, good, path: StoryApiUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, good)).StatusCode);
    }

    [Theory]
    [InlineData("""{"scope":"bogus","key":"all","to":true}""")]
    [InlineData("""{"scope":"hunk","key":"h1-doesnotexist","to":true}""")]
    [InlineData("""{"scope":"group","key":"g99","to":true}""")]
    [InlineData("""{"scope":"hunk","key":"../../x","to":true}""")]
    [InlineData("""{"scope":"all","key":"all","to":"yes"}""")]
    [InlineData("""{"scope":"all","key":"all"}""")]
    [InlineData("""{"scope":["all"],"key":"all","to":true}""")]
    [InlineData("""{"scope":"all","key":7,"to":true}""")]
    [InlineData("""["all"]""")]
    [InlineData("not json")]
    [InlineData("")]
    public async Task A_post_with_an_unknown_scope_key_or_malformed_body_is_refused_and_saves_nothing(string body)
    {
        string cookie = await LoginAsync();

        HttpResponseMessage response = await PostAsync(cookie, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(File.Exists(ProgressFile));
    }

    [Fact]
    public async Task Progress_saved_for_a_different_diff_is_not_applied_and_is_moved_aside_on_the_next_save()
    {
        string cookie = await LoginAsync();
        string directory = Path.GetDirectoryName(ProgressFile)!;
        ConfigTestTree.CreatePrivateDirectory(directory);
        File.WriteAllText(ProgressFile, """{"schemaVersion":"1.0","kind":"prtool-review-progress","diffFingerprint":"dfp1-other","reviewedUnits":["h1-4f018df856fca1c3","h1-a703b888bf673f14"]}""");

        JsonNode before = await StoryAsync(cookie);
        Assert.Equal(0, Reviewed(before));
        Assert.True(before["stale"]!.GetValue<bool>());

        await PostAsync(cookie, Mark("hunk", "h1-4f018df856fca1c3"));

        Assert.Single(Directory.GetFiles(directory, "progress.stale-*.json"));
        JsonNode after = await StoryAsync(cookie);
        Assert.Equal(1, Reviewed(after));
        Assert.False(after["stale"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_corrupt_progress_file_is_treated_as_stale_not_as_a_crash()
    {
        string cookie = await LoginAsync();
        ConfigTestTree.CreatePrivateDirectory(Path.GetDirectoryName(ProgressFile)!);
        File.WriteAllText(ProgressFile, "{ not json");

        JsonNode story = await StoryAsync(cookie);

        Assert.Equal(0, Reviewed(story));
        Assert.True(story["stale"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Progress_is_never_written_through_a_link()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string cookie = await LoginAsync();
        string outside = Path.Combine(_tree.Root, "outside-reviews");
        ConfigTestTree.CreatePrivateDirectory(outside);
        ConfigTestTree.CreatePrivateDirectory(Path.Combine(outside, "example-org"));
        Directory.CreateSymbolicLink(_reviews, outside);

        HttpResponseMessage response = await PostAsync(cookie, Mark("all", "all"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(Directory.GetFiles(outside, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_story_that_does_not_validate_cannot_be_marked()
    {
        JsonObject bad = ExampleStory();
        bad["diffFingerprint"] = "dfp1-" + new string('0', 64);
        WriteStory("bad.json", bad);
        string cookie = await LoginAsync();

        HttpResponseMessage response = await PostAsync(cookie, Mark("all", "all"), path: "/api/review/example-org/example-repo/42/bad.json");

        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.False(File.Exists(ProgressFile));
    }

    // ---- range review marks ----

    private const string RangesUrl = "/api/review/example-org/example-repo/42/ranges";

    private static string RangeBody(string op, string path, int from, int to, string side = "head", string? repo = null, string? sha = null)
    {
        var o = new JsonObject { ["op"] = op, ["path"] = path, ["side"] = side, ["from"] = from, ["to"] = to };
        if (repo is not null)
        {
            o["repo"] = repo;
        }

        if (sha is not null)
        {
            o["sha"] = sha;
        }

        return o.ToJsonString();
    }

    private async Task<(HttpStatusCode Status, JsonNode Body)> RangeAsync(string cookie, string body)
    {
        HttpResponseMessage response = await PostAsync(cookie, body, RangesUrl);
        return (response.StatusCode, await JsonAsync(response));
    }

    private static string Spans(JsonNode body) => string.Join(",", body["ranges"]!.AsArray().Select(r => $"{r![0]}-{r[1]}"));

    [Fact]
    public async Task Marking_a_range_merges_remarking_changes_nothing_and_unmarking_subtracts_and_splits()
    {
        string cookie = await LoginAsync();

        (HttpStatusCode status, JsonNode first) = await RangeAsync(cookie, RangeBody("mark", Touched, 2, 3));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("2-3", Spans(first));
        Assert.Equal(Touched, first["path"]!.GetValue<string>());
        Assert.Equal("head", first["side"]!.GetValue<string>());
        Assert.Null(first["repo"]);
        Assert.Null(first["sha"]);
        Assert.Equal(6, first["totalLines"]!.GetValue<int>());
        Assert.Equal(2, first["reviewedLines"]!.GetValue<int>());
        Assert.Equal(1, first["totals"]!["files"]!.GetValue<int>());

        Assert.Equal("2-3", Spans((await RangeAsync(cookie, RangeBody("mark", Touched, 2, 3))).Body));
        Assert.Equal("2-3,5-5", Spans((await RangeAsync(cookie, RangeBody("mark", Touched, 5, 5))).Body));
        Assert.Equal("2-5", Spans((await RangeAsync(cookie, RangeBody("mark", Touched, 4, 4))).Body));
        Assert.Equal("1-5", Spans((await RangeAsync(cookie, RangeBody("mark", Touched, 1, 1))).Body));
        Assert.Equal("1-1,5-5", Spans((await RangeAsync(cookie, RangeBody("unmark", Touched, 2, 4))).Body));
        Assert.Equal("1-1,5-5", Spans((await RangeAsync(cookie, RangeBody("unmark", Touched, 2, 4))).Body));

        (_, JsonNode emptied) = await RangeAsync(cookie, RangeBody("unmark", Touched, 1, 6));
        Assert.Equal(string.Empty, Spans(emptied));
        Assert.Equal(0, emptied["totals"]!["files"]!.GetValue<int>());
        Assert.Empty((await StoryAsync(cookie))["reviewedRanges"]!.AsArray());
        Assert.Empty(JsonNode.Parse(File.ReadAllText(ProgressFile))!["reviewedRanges"]!.AsArray());
    }

    [Fact]
    public async Task A_range_is_clamped_to_the_files_last_line_and_a_start_past_it_is_refused()
    {
        string cookie = await LoginAsync();

        Assert.Equal("3-6", Spans((await RangeAsync(cookie, RangeBody("mark", Touched, 3, 9_999_999))).Body));
        Assert.Equal(HttpStatusCode.BadRequest, (await RangeAsync(cookie, RangeBody("mark", Touched, 7, 8))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RangeAsync(cookie, RangeBody("unmark", Touched, 7, 8))).Status);
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "empty.txt", string.Empty);
        Assert.Equal(HttpStatusCode.BadRequest, (await RangeAsync(cookie, RangeBody("mark", "empty.txt", 1, 1))).Status);
    }

    public static TheoryData<string> BadRangeBodies() => new()
    {
        "not json",
        "[]",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":1}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"extra":1}""",
        """{"op":"toggle","path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"both","from":1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","from":1,"to":2}""",
        """{"op":"mark","path":"../x.cs","side":"head","from":1,"to":2}""",
        """{"op":"mark","path":"/etc/passwd","side":"head","from":1,"to":2}""",
        """{"op":"mark","path":"","side":"head","from":1,"to":2}""",
        """{"op":"mark","path":5,"side":"head","from":1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":0,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":-1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":3,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":10000001}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":99999999999999}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":"1","to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","from":1.5,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","repo":"example-org/example-repo","from":1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","sha":"2222222222222222222222222222222222222222","from":1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","repo":"not a repo","sha":"2222222222222222222222222222222222222222","from":1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","repo":"example-org/example-repo","sha":"2222","from":1,"to":2}""",
        """{"op":"mark","path":"src/Widgets/WidgetOptions.cs","side":"head","repo":"example-org/example-repo","sha":"2222222222222222222222222222222222222222","from":1,"to":2,"to":3}""",
        """{"op":"mark","path":"x.cs","side":"base","repo":"other-org/other-repo","sha":"5555555555555555555555555555555555555555","from":1,"to":2}""",
    };

    [Theory]
    [MemberData(nameof(BadRangeBodies))]
    public async Task A_bad_range_request_is_a_400_and_saves_nothing(string body)
    {
        string cookie = await LoginAsync();

        HttpResponseMessage response = await PostAsync(cookie, body, RangesUrl);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(File.Exists(ProgressFile));
    }

    [Fact]
    public async Task The_range_post_has_the_same_guards_as_the_unit_post()
    {
        string cookie = await LoginAsync();
        string good = RangeBody("mark", Touched, 1, 2);

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("prtool=wrong", good, RangesUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, RangesUrl, origin: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, RangesUrl, origin: "https://evil.example")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, RangesUrl, origin: "null")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, RangesUrl, site: "cross-site")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, RangesUrl, site: "none")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, good, RangesUrl, contentType: "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, good + new string(' ', 9000), RangesUrl)).StatusCode);
        Assert.False(File.Exists(ProgressFile));

        foreach (string path in new[] { RangesUrl + "/", RangesUrl + "x", "/api/review/example-org/example-repo/4x/ranges", "/api/review/example-org/../42/ranges", "/api/review/example-org/example-repo/42/Ranges" })
        {
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await PostAsync(cookie, good, path)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync(RangesUrl, cookie, method: HttpMethod.Put)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(RangesUrl, cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, good, RangesUrl)).StatusCode);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(ProgressFile));
        }
    }

    [Fact]
    public async Task A_file_that_cannot_be_shown_cannot_be_marked()
    {
        string cookie = await LoginAsync();

        // A touched file on the base side was not stored; an uncached context file; another repository not cached; a snapshot that was never fetched.
        (HttpStatusCode baseSide, JsonNode baseBody) = await RangeAsync(cookie, RangeBody("mark", Touched, 1, 2, side: "base"));
        (HttpStatusCode uncached, JsonNode uncachedBody) = await RangeAsync(cookie, RangeBody("mark", "docs/Nope.md", 1, 1));
        (HttpStatusCode other, JsonNode otherBody) = await RangeAsync(cookie, RangeBody("mark", "lib/Deep.cs", 1, 1, repo: "other-org/other-repo", sha: OtherSha));
        HttpResponseMessage none = await PostAsync(cookie, RangeBody("mark", Touched, 1, 2), "/api/review/example-org/example-repo/7/ranges");

        Assert.Equal(HttpStatusCode.NotFound, baseSide);
        Assert.Equal("not-fetched", baseBody["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, uncached);
        Assert.Equal("not-fetched", uncachedBody["status"]!.GetValue<string>());
        Assert.Contains("files fetch", uncachedBody["command"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, other);
        Assert.Equal("not-fetched", otherBody["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        Assert.Equal("not-found", (await JsonAsync(none))["status"]!.GetValue<string>());
        Assert.False(File.Exists(ProgressFile));
    }

    [Fact]
    public async Task A_context_file_is_keyed_like_the_file_route_whatever_the_case_or_spelling_of_the_request()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/Notes.md", "a\nb\nc\nd\n");
        CacheContext("other-org", "other-repo", OtherSha, "lib/Deep.cs", "x\ny\nz\n");
        string cookie = await LoginAsync();

        (_, JsonNode implicitKey) = await RangeAsync(cookie, RangeBody("mark", "docs/Notes.md", 1, 2));
        (_, JsonNode explicitKey) = await RangeAsync(cookie, RangeBody("mark", "docs/Notes.md", 4, 4, repo: "Example-Org/Example-Repo", sha: ExamplePrRef.HeadSha));
        (HttpStatusCode otherStatus, JsonNode otherKey) = await RangeAsync(cookie, RangeBody("mark", "lib/Deep.cs", 2, 9, repo: "Other-Org/Other-Repo", sha: OtherSha));

        Assert.Equal("example-org/example-repo", implicitKey["repo"]!.GetValue<string>());
        Assert.Equal(ExamplePrRef.HeadSha, implicitKey["sha"]!.GetValue<string>());
        Assert.Equal("head", implicitKey["side"]!.GetValue<string>());
        Assert.Equal("1-2,4-4", Spans(explicitKey));
        Assert.Equal(HttpStatusCode.OK, otherStatus);
        Assert.Equal("other-org/other-repo", otherKey["repo"]!.GetValue<string>());
        Assert.Equal("2-3", Spans(otherKey));
        Assert.Equal(2, otherKey["totals"]!["files"]!.GetValue<int>());

        JsonNode story = await StoryAsync(cookie);
        JsonArray all = story["reviewedRanges"]!.AsArray();
        Assert.Equal(2, all.Count);
        Assert.Contains(all, e => e!["repo"]!.GetValue<string>() == "other-org/other-repo" && e["sha"]!.GetValue<string>() == OtherSha && e["path"]!.GetValue<string>() == "lib/Deep.cs");
        Assert.Equal("[[1,2],[4,4]]", all.First(e => e!["repo"]!.GetValue<string>() == "example-org/example-repo")!["ranges"]!.ToJsonString());

        // The same path as a touched file of the PR is a different key.
        (_, JsonNode touched) = await RangeAsync(cookie, RangeBody("mark", Touched, 1, 1));
        Assert.Null(touched["repo"]);
        Assert.Equal(3, (await StoryAsync(cookie))["reviewedRanges"]!.AsArray().Count);
    }

    [Fact]
    public async Task Range_marks_and_hunk_marks_do_not_affect_each_other()
    {
        string cookie = await LoginAsync();
        const string Hunk = "h1-4f018df856fca1c3";

        await PostAsync(cookie, Mark("hunk", Hunk));
        await RangeAsync(cookie, RangeBody("mark", Touched, 1, 6));
        JsonNode both = await StoryAsync(cookie);
        Assert.Equal(1, Reviewed(both));
        Assert.Equal("[[1,6]]", both["reviewedRanges"]![0]!["ranges"]!.ToJsonString());

        await PostAsync(cookie, Mark("hunk", Hunk, to: false));
        JsonNode rangesOnly = await StoryAsync(cookie);
        Assert.Equal(0, Reviewed(rangesOnly));
        Assert.Equal("[[1,6]]", rangesOnly["reviewedRanges"]![0]!["ranges"]!.ToJsonString());

        await PostAsync(cookie, Mark("all", "all"));
        await RangeAsync(cookie, RangeBody("unmark", Touched, 1, 6));
        JsonNode unitsOnly = await StoryAsync(cookie);
        Assert.Equal(4, Reviewed(unitsOnly));
        Assert.Empty(unitsOnly["reviewedRanges"]!.AsArray());

        Assert.Equal(4, JsonNode.Parse(File.ReadAllText(ProgressFile))!["reviewedUnits"]!.AsArray().Count);
    }

    [Fact]
    public async Task A_progress_file_from_before_ranges_still_loads_and_keeps_its_units()
    {
        string cookie = await LoginAsync();
        JsonNode story = await StoryAsync(cookie);
        string fingerprint = story["fingerprint"]!.GetValue<string>();
        _tree.WriteFile(ProgressFile, new JsonObject
        {
            ["schemaVersion"] = "1.0",
            ["kind"] = "prtool-review-progress",
            ["prRef"] = new JsonObject { ["owner"] = "example-org", ["repo"] = "example-repo", ["number"] = 42 },
            ["diffFingerprint"] = fingerprint,
            ["reviewedUnits"] = new JsonArray("h1-4f018df856fca1c3"),
            ["updatedAt"] = "2026-12-01T00:00:00Z",
        }.ToJsonString());

        JsonNode loaded = await StoryAsync(cookie);
        Assert.Equal(1, Reviewed(loaded));
        Assert.False(loaded["stale"]!.GetValue<bool>());
        Assert.Empty(loaded["reviewedRanges"]!.AsArray());

        await RangeAsync(cookie, RangeBody("mark", Touched, 2, 4));
        JsonNode saved = JsonNode.Parse(File.ReadAllText(ProgressFile))!;
        Assert.Equal("1.1", saved["schemaVersion"]!.GetValue<string>());
        Assert.Single(saved["reviewedUnits"]!.AsArray());
        Assert.Single(saved["reviewedRanges"]!.AsArray());
    }

    [Fact]
    public async Task Ranges_saved_for_a_different_diff_are_not_applied_and_are_moved_aside_on_the_next_save()
    {
        string cookie = await LoginAsync();
        await RangeAsync(cookie, RangeBody("mark", Touched, 1, 3));
        JsonNode saved = JsonNode.Parse(File.ReadAllText(ProgressFile))!;
        saved["diffFingerprint"] = "dfp1-" + new string('0', 64);
        File.WriteAllText(ProgressFile, saved.ToJsonString());

        JsonNode story = await StoryAsync(cookie);
        Assert.True(story["stale"]!.GetValue<bool>());
        Assert.Empty(story["reviewedRanges"]!.AsArray());
        Assert.Equal(0, Reviewed(story));

        (HttpStatusCode status, JsonNode marked) = await RangeAsync(cookie, RangeBody("mark", Touched, 5, 5));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("5-5", Spans(marked));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(ProgressFile)!, "progress.stale-*.json"));
        Assert.False((await StoryAsync(cookie))["stale"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData("""[{"path":"src/Widgets/WidgetOptions.cs","side":"head","repo":null,"sha":null,"ranges":[[1,3],[4,5]]}]""")]
    [InlineData("""[{"path":"src/Widgets/WidgetOptions.cs","side":"head","repo":null,"sha":null,"ranges":[[1,3]],"x":1}]""")]
    [InlineData("""{"path":"a"}""")]
    public async Task A_tampered_ranges_member_makes_the_progress_stale_and_is_never_applied(string ranges)
    {
        string cookie = await LoginAsync();
        string fingerprint = (await StoryAsync(cookie))["fingerprint"]!.GetValue<string>();
        _tree.WriteFile(ProgressFile, $$"""{"schemaVersion":"1.1","kind":"prtool-review-progress","diffFingerprint":"{{fingerprint}}","reviewedUnits":["h1-4f018df856fca1c3"],"reviewedRanges":{{ranges}},"updatedAt":"2026-12-01T00:00:00Z"}""");

        JsonNode story = await StoryAsync(cookie);

        Assert.True(story["stale"]!.GetValue<bool>());
        Assert.Empty(story["reviewedRanges"]!.AsArray());
        Assert.Equal(0, Reviewed(story));
        await RangeAsync(cookie, RangeBody("mark", Touched, 1, 1));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(ProgressFile)!, "progress.stale-*.json"));
    }

    [Fact]
    public async Task A_progress_file_over_the_range_caps_is_refused()
    {
        string cookie = await LoginAsync();
        string fingerprint = (await StoryAsync(cookie))["fingerprint"]!.GetValue<string>();
        string ranges = "[" + string.Join(",", Enumerable.Range(0, 2001).Select(i => $"[{(i * 2) + 1},{(i * 2) + 1}]")) + "]";
        _tree.WriteFile(ProgressFile, $$"""{"schemaVersion":"1.1","kind":"prtool-review-progress","diffFingerprint":"{{fingerprint}}","reviewedUnits":[],"reviewedRanges":[{"path":"a.cs","side":"head","repo":null,"sha":null,"ranges":{{ranges}}}],"updatedAt":"2026-12-01T00:00:00Z"}""");

        JsonNode story = await StoryAsync(cookie);

        Assert.True(story["stale"]!.GetValue<bool>());
        Assert.Empty(story["reviewedRanges"]!.AsArray());
    }

    [Fact]
    public async Task Parallel_range_and_unit_marks_all_land()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "big.txt", string.Join('\n', Enumerable.Range(1, 200).Select(i => $"l{i}")) + "\n");
        string cookie = await LoginAsync();

        // 40 non-adjacent single lines in parallel, plus a unit mark in the middle of them.
        List<Task<HttpResponseMessage>> posts = [.. Enumerable.Range(0, 40).Select(i => PostAsync(cookie, RangeBody("mark", "big.txt", (i * 4) + 1, (i * 4) + 1), RangesUrl))];
        posts.Add(PostAsync(cookie, Mark("hunk", "h1-4f018df856fca1c3")));
        HttpResponseMessage[] responses = await Task.WhenAll(posts);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        JsonNode story = await StoryAsync(cookie);
        Assert.Equal(1, Reviewed(story));
        JsonNode entry = Assert.Single(story["reviewedRanges"]!.AsArray())!;
        Assert.Equal(40, entry["ranges"]!.AsArray().Count);
    }

    // ---- remove a PR ----

    private const string RemoveUrl = "/api/pr/example-org/example-repo/42/remove";
    private const string Confirm42 = """{"confirm":"example-org/example-repo#42"}""";

    private string StoriesDirectory => Path.Combine(_stories, "example-org", "example-repo", "42");

    private string ReviewsDirectory => Path.Combine(_reviews, "example-org", "example-repo", "42");

    private string ContextLockFile => Path.Combine(_raw, "example-org", "example-repo", ".42.context.lock");

    private async Task MakeReviewsAsync(string cookie)
    {
        await PostAsync(cookie, Mark("hunk", "h1-4f018df856fca1c3"));
        await RangeAsync(cookie, RangeBody("mark", Touched, 1, 3));
        Assert.True(File.Exists(ProgressFile));
    }

    [Fact]
    public async Task Removing_a_PR_deletes_its_snapshot_stories_and_review_marks_and_it_vanishes_from_the_list()
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/Notes.md", "a\nb\n");
        Assert.True(File.Exists(ContextLockFile));
        JsonNode before = await JsonAsync(await GetAsync("/api/stories", cookie));
        Assert.Equal("example-org/example-repo#42", Assert.Single(before["stories"]!.AsArray())!["id"]!.GetValue<string>());

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string raw = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        JsonNode removed = JsonNode.Parse(raw)!["removed"]!;
        Assert.True(removed["snapshot"]!.GetValue<bool>());
        Assert.Equal(1, removed["stories"]!.GetValue<int>());
        Assert.True(removed["reviews"]!.GetValue<bool>());
        Assert.DoesNotContain(_tree.Root, raw, StringComparison.Ordinal);
        Assert.False(Directory.Exists(SnapshotDirectory));
        Assert.False(Directory.Exists(StoriesDirectory));
        Assert.False(Directory.Exists(ReviewsDirectory));
        Assert.False(File.Exists(ContextLockFile));
        Assert.True(Directory.Exists(_raw) && Directory.Exists(_stories));
        Assert.Empty((await JsonAsync(await GetAsync("/api/stories", cookie)))["stories"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(StoryApiUrl, cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync($"{FileApi}?path={Touched}", cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(cookie, Mark("all", "all"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(cookie, RangeBody("mark", Touched, 1, 1), RangesUrl)).StatusCode);
        Assert.False(Directory.Exists(ReviewsDirectory));
    }

    [Fact]
    public async Task Removing_is_idempotent_and_a_PR_without_reviews_or_stories_is_fine()
    {
        string cookie = await LoginAsync();
        Directory.Delete(StoriesDirectory, recursive: true);

        JsonNode removed = (await JsonAsync(await PostAsync(cookie, Confirm42, RemoveUrl)))["removed"]!;

        Assert.True(removed["snapshot"]!.GetValue<bool>());
        Assert.Equal(0, removed["stories"]!.GetValue<int>());
        Assert.False(removed["reviews"]!.GetValue<bool>());
        HttpResponseMessage again = await PostAsync(cookie, Confirm42, RemoveUrl);
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.Equal("not-found", (await JsonAsync(again))["status"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(cookie, """{"confirm":"example-org/example-repo#7"}""", "/api/pr/example-org/example-repo/7/remove")).StatusCode);
    }

    [Theory]
    [InlineData("""{"confirm":"Example-Org/example-repo#42"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#43"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#042"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42 "}""")]
    [InlineData("""{"confirm":""}""")]
    [InlineData("""{"confirm":"example-org/other-repo#42"}""")]
    public async Task A_confirmation_that_is_not_exactly_the_PR_id_is_a_409_and_deletes_nothing(string body)
    {
        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);

        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(cookie, body, RemoveUrl)).StatusCode);

        Assert.True(Directory.Exists(SnapshotDirectory) && Directory.Exists(StoriesDirectory) && File.Exists(ProgressFile));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"confirm":5}""")]
    [InlineData("""{"confirm":null}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42","extra":1}""")]
    [InlineData("""{"confirm":"nope","confirm":"example-org/example-repo#42"}""")]
    [InlineData("""{"confirm":"example-org/example-repo#42","confirm":"example-org/example-repo#42"}""")]
    public async Task A_malformed_remove_body_is_a_400_and_deletes_nothing(string body)
    {
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(cookie, body, RemoveUrl)).StatusCode);

        Assert.True(Directory.Exists(SnapshotDirectory) && Directory.Exists(StoriesDirectory));
    }

    [Fact]
    public async Task The_remove_post_has_the_same_guards_as_the_other_posts()
    {
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("prtool=wrong", Confirm42, RemoveUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Confirm42, RemoveUrl, origin: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Confirm42, RemoveUrl, origin: "https://evil.example")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Confirm42, RemoveUrl, origin: "null")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Confirm42, RemoveUrl, site: "cross-site")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Confirm42, RemoveUrl, site: "none")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, Confirm42, RemoveUrl, contentType: "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, Confirm42 + new string(' ', 9000), RemoveUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(RemoveUrl, cookie)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync(RemoveUrl, cookie, method: HttpMethod.Delete)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync(RemoveUrl, cookie, method: HttpMethod.Put)).StatusCode);
        Assert.True(Directory.Exists(SnapshotDirectory) && Directory.Exists(StoriesDirectory));
    }

    [Theory]
    [InlineData("/api/pr/example-org/example-repo/42/remove/")]
    [InlineData("/api/pr/example-org/example-repo/42/remove/x")]
    [InlineData("/api/pr/example-org/example-repo/42")]
    [InlineData("/api/pr/example-org/../42/remove")]
    [InlineData("/api/pr/example-org/%2e%2e/42/remove")]
    [InlineData("/api/pr/example-org%2Fexample-repo/42/remove")]
    [InlineData("/api/pr/..%2Fexample-org/example-repo/42/remove")]
    [InlineData("/api/pr/example-org/example-repo/4x/remove")]
    [InlineData("/api/pr/example-org/example-repo/-1/remove")]
    [InlineData("/api/pr/./example-repo/42/remove")]
    [InlineData("/api/pr/example-org/example-repo/42/Remove")]
    public async Task A_remove_path_outside_the_strict_grammar_is_not_routed_and_deletes_nothing(string path)
    {
        string cookie = await LoginAsync();

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, path);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.True(Directory.Exists(SnapshotDirectory) && Directory.Exists(StoriesDirectory));
    }

    [Fact]
    public async Task A_link_at_the_target_or_at_a_parent_refuses_the_whole_removal_and_deletes_nothing()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string cookie = await LoginAsync();
        await MakeReviewsAsync(cookie);
        string outside = Path.Combine(_tree.Root, "outside");
        Directory.CreateDirectory(Path.Combine(outside, "42"));
        File.WriteAllText(Path.Combine(outside, "42", "precious.txt"), "keep");
        string storiesRepo = Path.Combine(_stories, "example-org", "example-repo");
        string reviewsRepo = Path.Combine(_reviews, "example-org", "example-repo");

        // A parent directory of the reviews is a link.
        string movedReviews = Path.Combine(_tree.Root, "moved-reviews");
        Directory.Move(reviewsRepo, movedReviews);
        Directory.CreateSymbolicLink(reviewsRepo, outside);
        HttpResponseMessage parentLink = await PostAsync(cookie, Confirm42, RemoveUrl);
        Assert.Equal(HttpStatusCode.InternalServerError, parentLink.StatusCode);
        Assert.Equal("refused", (await JsonAsync(parentLink))["error"]!.GetValue<string>());
        File.Delete(reviewsRepo);
        Directory.Move(movedReviews, reviewsRepo);

        // The stories target itself is a link.
        string movedStories = Path.Combine(_tree.Root, "moved-stories");
        Directory.Move(StoriesDirectory, movedStories);
        Directory.CreateSymbolicLink(StoriesDirectory, Path.Combine(outside, "42"));
        Assert.Equal(HttpStatusCode.InternalServerError, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);
        File.Delete(StoriesDirectory);
        Directory.Move(movedStories, StoriesDirectory);

        // The snapshot repo directory is a link.
        string rawRepo = Path.Combine(_raw, "example-org", "example-repo");
        string movedRaw = Path.Combine(_tree.Root, "moved-raw");
        Directory.Move(rawRepo, movedRaw);
        Directory.CreateSymbolicLink(rawRepo, outside);
        Assert.Equal(HttpStatusCode.InternalServerError, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);
        File.Delete(rawRepo);
        Directory.Move(movedRaw, rawRepo);

        Assert.True(File.Exists(Path.Combine(outside, "42", "precious.txt")));
        Assert.True(Directory.Exists(SnapshotDirectory) && Directory.Exists(StoriesDirectory) && File.Exists(ProgressFile));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);
        Assert.True(File.Exists(Path.Combine(outside, "42", "precious.txt")));
    }

    [Fact]
    public async Task A_link_inside_the_tree_is_removed_as_a_link_and_its_target_survives()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string cookie = await LoginAsync();
        string outside = Path.Combine(_tree.Root, "outside-target");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "precious.txt"), "keep");
        Directory.CreateSymbolicLink(Path.Combine(StoriesDirectory, "inner-link"), outside);

        HttpResponseMessage response = await PostAsync(cookie, Confirm42, RemoveUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(Directory.Exists(StoriesDirectory));
        Assert.True(File.Exists(Path.Combine(outside, "precious.txt")));
    }

    [Fact]
    public async Task Marks_racing_a_removal_never_leave_review_marks_behind()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "big.txt", string.Join('\n', Enumerable.Range(1, 200).Select(i => $"l{i}")) + "\n");
        string cookie = await LoginAsync();
        List<Task<HttpResponseMessage>> marks = [.. Enumerable.Range(0, 40).Select(i => PostAsync(cookie, RangeBody("mark", "big.txt", (i * 4) + 1, (i * 4) + 1), RangesUrl))];
        Task<HttpResponseMessage> remove = PostAsync(cookie, Confirm42, RemoveUrl);
        marks.AddRange(Enumerable.Range(0, 10).Select(_ => PostAsync(cookie, Mark("all", "all"))));

        HttpResponseMessage[] results = await Task.WhenAll(marks);
        HttpResponseMessage removed = await remove;

        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.All(results, r => Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound, r.StatusCode.ToString()));
        Assert.False(Directory.Exists(ReviewsDirectory));
        Assert.False(Directory.Exists(SnapshotDirectory));
    }

    // ---- the command ----

    [Fact]
    public async Task The_command_refuses_a_bad_port_or_root_and_serves_from_a_root_override()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        CliHost host = _tree.Host(new FakeProcessRunner());
        Assert.Equal(2, await ServeCommand.RunAsync(host, 80, null, stdout, stderr, TestContext.Current.CancellationToken));
        Assert.Contains("--port", stderr.ToString(), StringComparison.Ordinal);

        using var empty = new ConfigTestTree();
        Assert.Equal(2, await ServeCommand.RunAsync(empty.Host(new FakeProcessRunner()), 0, null, stdout, stderr, TestContext.Current.CancellationToken));
        Assert.Contains("stories/ and fixtures/raw/", stderr.ToString(), StringComparison.Ordinal);

        Assert.Equal(2, await ServeCommand.RunAsync(host, 0, Path.Combine(_tree.Root, "no-such-dir"), stdout, stderr, TestContext.Current.CancellationToken));
        Assert.Contains("--root", stderr.ToString(), StringComparison.Ordinal);

        // The empty tree has a solution root but no data; a root override pointing at the populated tree serves it.
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        using var running = new StringWriter();
        Assert.Equal(0, await ServeCommand.RunAsync(empty.Host(new FakeProcessRunner()), 0, _tree.SolutionRoot, running, stderr, cancel.Token));
        Assert.Contains("http://127.0.0.1:", running.ToString(), StringComparison.Ordinal);
        Assert.Contains("saved locally", running.ToString(), StringComparison.Ordinal);
    }
}
