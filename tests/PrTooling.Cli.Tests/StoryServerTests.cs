using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Stories;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Core.Model;
using PrTooling.Store;

namespace PrTooling.Cli.Tests;

/// <summary>
/// <c>prtool serve</c>: the loopback JSON API and static file server, driven over real HTTP on a free port.
/// Synthetic snapshots from the real snapshot writer, stories from the schema example (4 units: one
/// significant hunk, two supporting hunks, one trivial whole-file unit).
/// </summary>
public sealed class StoryServerTests : IDisposable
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
        _server = new StoryServer(_tree.Host(new FakeProcessRunner()), _stories, _raw, _reviews, _web, 0);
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
    public async Task Only_get_and_head_are_allowed_except_the_review_and_edit_posts()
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

    // ---- group editing ----

    private const string EditApiUrl = "/api/edit/example-org/example-repo/42/story.json";

    private string[] EditedFiles() => [.. Directory.GetFiles(Path.Combine(_stories, "example-org", "example-repo", "42"), "story.edit-*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal)!];

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task An_edit_writes_a_new_story_that_is_listed_and_served_and_leaves_the_input_unchanged()
    {
        string cookie = await LoginAsync();
        string before = File.ReadAllText(Path.Combine(_stories, "example-org", "example-repo", "42", "story.json"));
        HttpResponseMessage response = await PostAsync(cookie, """{"ops":[{"op":"updateGroup","id":"g0","title":"Renamed from the UI"}]}""", EditApiUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonNode result = await JsonAsync(response);
        Assert.Equal("story.edit-1.json", result["file"]!.GetValue<string>());
        Assert.Equal(before, File.ReadAllText(Path.Combine(_stories, "example-org", "example-repo", "42", "story.json")));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_stories, "example-org", "example-repo", "42", "story.edit-1.json")));

        JsonNode listing = await JsonAsync(await GetAsync("/api/stories", cookie));
        Assert.Contains(listing["stories"]!.AsArray(), s => s!["file"]!.GetValue<string>() == "story.edit-1.json");
        JsonNode served = await JsonAsync(await GetAsync("/api/story/example-org/example-repo/42/story.edit-1.json", cookie));
        Assert.Contains(served["groups"]!.AsArray(), g => g!["title"]!.GetValue<string>() == "Renamed from the UI");

        // Editing the edit continues the numbering.
        HttpResponseMessage again = await PostAsync(cookie, """{"ops":[{"op":"reclassify","changeIds":["c1"],"class":"trivial"}]}""", "/api/edit/example-org/example-repo/42/story.edit-1.json");
        Assert.Equal("story.edit-2.json", (await JsonAsync(again))["file"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_refused_edit_answers_422_with_the_reason_and_writes_nothing()
    {
        string cookie = await LoginAsync();
        HttpResponseMessage refused = await PostAsync(cookie, """{"ops":[{"op":"moveChanges","changeIds":["nope"],"to":"g1"}]}""", EditApiUrl);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        JsonNode body = await JsonAsync(refused);
        Assert.Equal("refused", body["error"]!.GetValue<string>());
        Assert.Contains("does not exist", body["message"]!.GetValue<string>());
        Assert.Empty(EditedFiles());
    }

    [Theory]
    [InlineData("""{"ops":[]}""")]
    [InlineData("""{"ops":{"op":"x"}}""")]
    [InlineData("""{"ops":[1]}""")]
    [InlineData("""{"ops":[{"op":"reclassify","changeIds":["c1"],"class":"trivial"}],"out":"/tmp/x.json"}""")]
    [InlineData("""[{"op":"reclassify"}]""")]
    [InlineData("not json")]
    public async Task Malformed_edit_bodies_are_refused_and_write_nothing(string body)
    {
        string cookie = await LoginAsync();
        HttpResponseMessage response = await PostAsync(cookie, body, EditApiUrl);
        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity, response.StatusCode.ToString());
        Assert.Empty(EditedFiles());
    }

    [Fact]
    public async Task The_edit_post_has_the_same_guards_as_the_review_post()
    {
        string cookie = await LoginAsync();
        const string Good = """{"ops":[{"op":"reclassify","changeIds":["c1"],"class":"trivial"}]}""";

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("prtool=wrong", Good, EditApiUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Good, EditApiUrl, origin: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Good, EditApiUrl, origin: "https://evil.example")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Good, EditApiUrl, origin: "null")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Good, EditApiUrl, site: "cross-site")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, Good, EditApiUrl, contentType: "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, Good + new string(' ', 70000), EditApiUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(cookie, Good, "/api/edit/example-org/example-repo/42/missing.json")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await GetAsync(EditApiUrl, cookie, method: HttpMethod.Put)).StatusCode);
        Assert.Empty(EditedFiles());
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Good, EditApiUrl)).StatusCode);
    }

    [Fact]
    public async Task An_edit_that_would_leave_the_story_invalid_is_refused_by_the_validator()
    {
        // The example's tour points at group g0; deleting it with no target is refused by the editor, and a
        // comment link to a deleted group is caught only by the validator.
        string cookie = await LoginAsync();
        HttpResponseMessage response = await PostAsync(cookie, """{"ops":[{"op":"deleteGroup","id":"g0"}]}""", EditApiUrl);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Empty(EditedFiles());
    }

    private const string PreviewApiUrl = "/api/edit-preview/example-org/example-repo/42/story.json";

    [Fact]
    public async Task A_preview_answers_the_edited_story_without_writing_anything_and_keeps_review_progress()
    {
        string cookie = await LoginAsync();
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Mark("hunk", "h1-4f018df856fca1c3"))).StatusCode);

        HttpResponseMessage response = await PostAsync(cookie, """{"ops":[{"op":"updateGroup","id":"g0","title":"Previewed title"},{"op":"createGroup","title":"Fresh","changeIds":["c6"]}]}""", PreviewApiUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonNode story = await JsonAsync(response);
        Assert.Contains(story["groups"]!.AsArray(), g => g!["title"]!.GetValue<string>() == "Previewed title");
        JsonNode fresh = Assert.Single(story["groups"]!.AsArray(), g => g!["title"]!.GetValue<string>() == "Fresh")!;
        Assert.Equal("c6", Assert.Single(fresh["changeIds"]!.AsArray())!.GetValue<string>());
        Assert.Equal(1, Reviewed(story));
        Assert.Empty(EditedFiles());

        // The same ops applied for real give the same generated group id as the preview showed.
        HttpResponseMessage applied = await PostAsync(cookie, """{"ops":[{"op":"updateGroup","id":"g0","title":"Previewed title"},{"op":"createGroup","title":"Fresh","changeIds":["c6"]}]}""", EditApiUrl);
        JsonNode real = await JsonAsync(await GetAsync("/api/story/example-org/example-repo/42/" + (await JsonAsync(applied))["file"]!.GetValue<string>(), cookie));
        Assert.Equal(fresh["id"]!.GetValue<string>(), Assert.Single(real["groups"]!.AsArray(), g => g!["title"]!.GetValue<string>() == "Fresh")!["id"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_refused_preview_answers_422_and_the_preview_has_the_same_guards()
    {
        string cookie = await LoginAsync();
        const string Good = """{"ops":[{"op":"reclassify","changeIds":["c1"],"class":"trivial"}]}""";
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await PostAsync(cookie, """{"ops":[{"op":"deleteGroup","id":"nope"}]}""", PreviewApiUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, Good, PreviewApiUrl, origin: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("prtool=wrong", Good, PreviewApiUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, Good, PreviewApiUrl, contentType: "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, Good + new string(' ', 70000), PreviewApiUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(cookie, Good, "/api/edit-preview/example-org/example-repo/42/missing.json")).StatusCode);
        Assert.Empty(EditedFiles());
    }
}
