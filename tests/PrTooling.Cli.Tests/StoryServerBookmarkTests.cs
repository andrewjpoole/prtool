using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests;

// Bookmarks (docs/design/bookmarks.md) and the fixed default port. Same fixture as StoryServerTests (partial class).
public sealed partial class StoryServerTests
{
    private const string BookmarksUrl = "/api/bookmarks/example-org/example-repo/42";

    private string BookmarksFile => Path.Combine(ReviewsDirectory, "bookmarks.json");

    private static string AddBody(string path = Touched, int from = 2, int to = 4, string label = "look here", string? note = null, string side = "head", string? story = "story.json", string? repo = null, string? sha = null)
    {
        var b = new JsonObject { ["path"] = path, ["side"] = side, ["from"] = from, ["to"] = to, ["label"] = label };
        if (note is not null)
        {
            b["note"] = note;
        }

        if (story is not null)
        {
            b["story"] = story;
        }

        if (repo is not null)
        {
            b["repo"] = repo;
            b["sha"] = sha;
        }

        return new JsonObject { ["op"] = "add", ["bookmark"] = b }.ToJsonString();
    }

    private async Task<(HttpStatusCode Status, JsonNode Body)> BookmarkAsync(string cookie, string body)
    {
        HttpResponseMessage r = await PostAsync(cookie, body, BookmarksUrl);
        return (r.StatusCode, await JsonAsync(r));
    }

    [Fact]
    public async Task A_bookmark_is_added_listed_updated_and_removed()
    {
        string cookie = await LoginAsync();

        (HttpStatusCode status, JsonNode added) = await BookmarkAsync(cookie, AddBody(note: "why"));
        Assert.Equal(HttpStatusCode.OK, status);
        JsonNode b = added["bookmark"]!;
        string id = b["id"]!.GetValue<string>();
        Assert.Matches("^b_[0-9a-f]{12}$", id);
        Assert.Equal(1, added["total"]!.GetValue<int>());
        Assert.Equal((Touched, "head", 2, 4, "look here", "why", "story.json"), (b["path"]!.GetValue<string>(), b["side"]!.GetValue<string>(), b["from"]!.GetValue<int>(), b["to"]!.GetValue<int>(), b["label"]!.GetValue<string>(), b["note"]!.GetValue<string>(), b["story"]!.GetValue<string>()));
        Assert.Null(b["repo"]);
        Assert.Matches("^\\d{4}-\\d\\d-\\d\\dT\\d\\d:\\d\\d:\\d\\dZ$", b["createdAt"]!.GetValue<string>());

        JsonNode story = await StoryAsync(cookie);
        Assert.Equal(id, Assert.Single(story["bookmarks"]!.AsArray())!["id"]!.GetValue<string>());

        (_, JsonNode updated) = await BookmarkAsync(cookie, $$"""{"op":"update","id":"{{id}}","label":"renamed","note":null}""");
        Assert.Equal("renamed", updated["bookmark"]!["label"]!.GetValue<string>());
        Assert.Null(updated["bookmark"]!["note"]);
        Assert.Equal(2, updated["bookmark"]!["from"]!.GetValue<int>());

        (HttpStatusCode removedStatus, JsonNode removed) = await BookmarkAsync(cookie, $$"""{"op":"remove","id":"{{id}}"}""");
        Assert.Equal(HttpStatusCode.OK, removedStatus);
        Assert.True(removed["removed"]!.GetValue<bool>());
        Assert.Equal(0, removed["total"]!.GetValue<int>());
        Assert.Empty((await StoryAsync(cookie))["bookmarks"]!.AsArray());
        Assert.Equal(HttpStatusCode.NotFound, (await BookmarkAsync(cookie, $$"""{"op":"remove","id":"{{id}}"}""")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await BookmarkAsync(cookie, """{"op":"update","id":"b_000000000000","label":"x"}""")).Status);
    }

    [Fact]
    public async Task The_overview_lists_every_PR_with_bookmarks_newest_first_and_the_file_is_private_and_separate()
    {
        string cookie = await LoginAsync();
        Assert.Empty((await JsonAsync(await GetAsync("/api/bookmarks", cookie)))["prs"]!.AsArray());

        await BookmarkAsync(cookie, AddBody(label: "one"));
        await Task.Delay(1100, TestContext.Current.CancellationToken);
        await BookmarkAsync(cookie, AddBody(from: 5, to: 5, label: "two"));

        JsonNode pr = Assert.Single((await JsonAsync(await GetAsync("/api/bookmarks", cookie)))["prs"]!.AsArray())!;
        Assert.Equal("example-org/example-repo#42", pr["id"]!.GetValue<string>());
        Assert.Equal("Example", pr["title"]!.GetValue<string>());
        Assert.Equal(["two", "one"], pr["bookmarks"]!.AsArray().Select(x => x!["label"]!.GetValue<string>()));
        Assert.False(File.Exists(ProgressFile));
        JsonNode saved = JsonNode.Parse(File.ReadAllText(BookmarksFile))!;
        Assert.Equal("prtool-bookmarks", saved["kind"]!.GetValue<string>());
        Assert.Equal("1.0", saved["schemaVersion"]!.GetValue<string>());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(BookmarksFile));
        }
    }

    [Fact]
    public async Task A_bookmark_resolves_the_file_like_the_file_route_clamps_and_keys_a_context_file()
    {
        CacheContext("example-org", "example-repo", ExamplePrRef.HeadSha, "docs/Notes.md", "a\nb\nc\n");
        string cookie = await LoginAsync();

        (_, JsonNode clamped) = await BookmarkAsync(cookie, AddBody(from: 5, to: 99));
        Assert.Equal(6, clamped["bookmark"]!["to"]!.GetValue<int>());
        (_, JsonNode ctx) = await BookmarkAsync(cookie, AddBody("docs/Notes.md", 1, 2));
        Assert.Equal("example-org/example-repo", ctx["bookmark"]!["repo"]!.GetValue<string>());
        Assert.Equal(ExamplePrRef.HeadSha, ctx["bookmark"]!["sha"]!.GetValue<string>());
        (_, JsonNode cased) = await BookmarkAsync(cookie, AddBody("docs/Notes.md", 3, 3, repo: "Example-Org/Example-Repo", sha: ExamplePrRef.HeadSha));
        Assert.Equal("example-org/example-repo", cased["bookmark"]!["repo"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.BadRequest, (await BookmarkAsync(cookie, AddBody(from: 7, to: 8))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await BookmarkAsync(cookie, AddBody("docs/Nope.md", 1, 1))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await BookmarkAsync(cookie, AddBody(side: "base"))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(cookie, AddBody(), "/api/bookmarks/example-org/example-repo/7")).StatusCode);
    }

    public static TheoryData<string> BadBookmarkBodies() => new()
    {
        "not json",
        "[]",
        """{"op":"nope"}""",
        """{"op":"add"}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":""}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":"x","kind":"pr"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":0,"to":2,"label":"x"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":3,"to":2,"label":"x"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":10000001,"label":"x"}}""",
        """{"op":"add","bookmark":{"path":"../x","side":"head","from":1,"to":2,"label":"x"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"both","from":1,"to":2,"label":"x"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","repo":"example-org/example-repo","from":1,"to":2,"label":"x"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":"bad\u0007bell"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":"rtl\u202Eoverride"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":"x","note":"bad\u001bescape"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":"x","story":"../story.json"}}""",
        """{"op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":"x"},"extra":1}""",
        """{"op":"add","op":"add","bookmark":{"path":"src/Widgets/WidgetOptions.cs","side":"head","from":1,"to":2,"label":"x"}}""",
        """{"op":"update","id":"nope","label":"x"}""",
        """{"op":"update","id":"b_000000000000"}""",
        """{"op":"update","id":"b_000000000000","label":""}""",
        """{"op":"remove","id":"b_000000000000","label":"x"}""",
        """{"op":"remove"}""",
    };

    [Theory]
    [MemberData(nameof(BadBookmarkBodies))]
    public async Task A_bad_bookmark_request_is_a_400_and_writes_nothing(string body)
    {
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await BookmarkAsync(cookie, body)).Status);

        Assert.False(File.Exists(BookmarksFile));
    }

    [Fact]
    public async Task Label_and_note_limits_hold_at_their_boundaries_and_a_note_may_have_line_breaks()
    {
        string cookie = await LoginAsync();

        Assert.Equal(HttpStatusCode.OK, (await BookmarkAsync(cookie, AddBody(label: new string('l', 200), note: "line1\nline2\ttab"))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await BookmarkAsync(cookie, AddBody(label: new string('l', 201)))).Status);
        Assert.Equal(HttpStatusCode.OK, (await BookmarkAsync(cookie, AddBody(label: "n", note: new string('n', 2000)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await BookmarkAsync(cookie, AddBody(label: "n", note: new string('n', 2001)))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await BookmarkAsync(cookie, AddBody(label: "line\nbreak"))).Status);
    }

    [Fact]
    public async Task At_most_200_bookmarks_per_PR_then_409()
    {
        string cookie = await LoginAsync();
        for (int i = 0; i < 200; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await BookmarkAsync(cookie, AddBody(label: $"b{i}"))).Status);
        }

        (HttpStatusCode status, JsonNode body) = await BookmarkAsync(cookie, AddBody(label: "one too many"));

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("limit-reached", body["error"]!.GetValue<string>());
        Assert.Equal(200, (await StoryAsync(cookie))["bookmarks"]!.AsArray().Count);
    }

    [Fact]
    public async Task Parallel_adds_all_land_with_distinct_ids()
    {
        string cookie = await LoginAsync();

        HttpResponseMessage[] results = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => PostAsync(cookie, AddBody(label: $"p{i}"), BookmarksUrl)));

        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        JsonArray all = (await StoryAsync(cookie))["bookmarks"]!.AsArray();
        Assert.Equal(30, all.Count);
        Assert.Equal(30, all.Select(x => x!["id"]!.GetValue<string>()).Distinct().Count());
    }

    [Theory]
    [InlineData("""{"schemaVersion":"1.0","kind":"prtool-bookmarks","bookmarks":[{"id":"b_aaaaaaaaaaaa","path":"a.cs","side":"head","repo":null,"sha":null,"from":1,"to":2,"label":"x","createdAt":"2026-01-01T00:00:00Z"},{"id":"b_aaaaaaaaaaaa","path":"a.cs","side":"head","repo":null,"sha":null,"from":1,"to":2,"label":"x","createdAt":"2026-01-01T00:00:00Z"}]}""")]
    [InlineData("""{"schemaVersion":"1.0","kind":"prtool-bookmarks","bookmarks":[{"id":"b_aaaaaaaaaaaa","path":"a.cs","side":"head","from":1,"to":2,"label":"x","createdAt":"2026-01-01T00:00:00Z","extra":1}]}""")]
    [InlineData("""{"schemaVersion":"1.0","kind":"prtool-bookmarks","bookmarks":[],"bookmarks":[]}""")]
    [InlineData("""{"schemaVersion":"1.0","kind":"other","bookmarks":[]}""")]
    [InlineData("""{"schemaVersion":"1.0","kind":"prtool-bookmarks","bookmarks":[{"id":"x","path":"a.cs","side":"head","from":1,"to":2,"label":"x","createdAt":"2026-01-01T00:00:00Z"}]}""")]
    [InlineData("{broken")]
    public async Task A_damaged_bookmarks_file_lists_as_empty_and_is_moved_aside_on_the_next_save(string content)
    {
        string cookie = await LoginAsync();
        _tree.WriteFile(BookmarksFile, content);

        Assert.Empty((await StoryAsync(cookie))["bookmarks"]!.AsArray());
        Assert.Equal(HttpStatusCode.OK, (await BookmarkAsync(cookie, AddBody())).Status);

        Assert.Single(Directory.GetFiles(ReviewsDirectory, "bookmarks.stale-*.json"));
        Assert.Single((await StoryAsync(cookie))["bookmarks"]!.AsArray());
    }

    [Fact]
    public async Task Bookmarks_survive_a_different_diff_and_a_story_edit_and_the_progress_file_is_not_touched()
    {
        string cookie = await LoginAsync();
        await BookmarkAsync(cookie, AddBody());
        await PostAsync(cookie, Mark("all", "all"));
        JsonNode progress = JsonNode.Parse(File.ReadAllText(ProgressFile))!;
        progress["diffFingerprint"] = "dfp1-" + new string('0', 64);
        File.WriteAllText(ProgressFile, progress.ToJsonString());

        JsonNode story = await StoryAsync(cookie);

        Assert.True(story["stale"]!.GetValue<bool>());
        Assert.Single(story["bookmarks"]!.AsArray());
    }

    [Fact]
    public async Task Removing_the_PR_removes_its_bookmarks_and_a_bookmark_write_after_that_is_a_404()
    {
        string cookie = await LoginAsync();
        await BookmarkAsync(cookie, AddBody());
        Assert.True(File.Exists(BookmarksFile));

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);

        Assert.False(File.Exists(BookmarksFile));
        Assert.False(Directory.Exists(ReviewsDirectory));
        Assert.Equal(HttpStatusCode.NotFound, (await BookmarkAsync(cookie, AddBody())).Status);
        Assert.False(Directory.Exists(ReviewsDirectory));
        Assert.Empty((await JsonAsync(await GetAsync("/api/bookmarks", cookie)))["prs"]!.AsArray());
    }

    [Fact]
    public async Task The_bookmark_post_has_the_same_guards_as_the_other_posts()
    {
        string cookie = await LoginAsync();
        string good = AddBody();

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("prtool=wrong", good, BookmarksUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, BookmarksUrl, origin: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, BookmarksUrl, origin: "https://evil.example")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, good, BookmarksUrl, site: "cross-site")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, good, BookmarksUrl, contentType: "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, good + new string(' ', 9000), BookmarksUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await PostAsync(cookie, good, BookmarksUrl + "/")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await PostAsync(cookie, good, "/api/bookmarks")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(BookmarksUrl, cookie)).StatusCode);
        Assert.False(File.Exists(BookmarksFile));
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/api/bookmarks", cookie: null)).StatusCode);
    }

    // ---- the fixed default port ----

    [Fact]
    public async Task The_default_port_is_fixed_and_documented_in_help()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exit = await CliApp.RunAsync(["serve", "--help"], stdout, stderr, _ => null, _tree.Host(new FakeProcessRunner()));

        Assert.Equal(0, exit);
        Assert.Contains("47615", stdout.ToString(), StringComparison.Ordinal);
        Assert.InRange(Stories.ServeCommand.DefaultPort, 47000, 47999);
    }

    [Fact]
    public async Task A_busy_port_exits_2_with_a_one_line_message_and_no_silent_fallback()
    {
        using var occupier = new TcpListener(IPAddress.Loopback, 0);
        occupier.Start();
        int port = ((IPEndPoint)occupier.LocalEndpoint).Port;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        int exit = await Stories.ServeCommand.RunAsync(_tree.Host(new FakeProcessRunner()), port, _tree.SolutionRoot, stdout, stderr, TestContext.Current.CancellationToken);

        Assert.Equal(2, exit);
        string line = Assert.Single(stderr.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("--port 0", line, StringComparison.Ordinal);
        Assert.DoesNotContain("Serving stories", stdout.ToString(), StringComparison.Ordinal);
    }
}
