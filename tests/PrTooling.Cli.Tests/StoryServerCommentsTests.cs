using System.Net;
using System.Text.Json.Nodes;
using PrTooling.Cli.Comments;
using PrTooling.Cli.Stories;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;

namespace PrTooling.Cli.Tests;

internal sealed class ManualClock(Func<DateTimeOffset> now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now();
}

// GitHub comments (docs/design/github-comments.md): fake gh only, no network. Same fixture as StoryServerTests (partial class).
public sealed partial class StoryServerTests
{
    private const string CommentsUrl = "/api/comments/example-org/example-repo/42";
    private const string Marker = "BODY-MARKER <script>alert(1)</script> $(id)";
    private const string ThreadId = "PRRT_kwDOthread1";
    private const string MineId = "PRRC_kwDOmine1";
    private const string OtherId = "PRRC_kwDOother2";
    private const string MineConversation = "IC_kwDOmine1";
    private const string OtherConversation = "IC_kwDOother2";

    private Func<ProcessRequest, ProcessResult> _ghHandler = _ => new ProcessResult(ProcessOutcome.Exited, 0, """{"data":{}}""", string.Empty);
    private string _pendingReview = "[]";
    private string _resolved = "false";

    private ProcessResult GhReply(ProcessRequest request) => request.StandardInput is null || !request.Arguments.Contains("graphql")
        ? _ghHandler(request)
        : request.StandardInput.Contains("viewer { login }", StringComparison.Ordinal)
            ? Ok(ReadData())
            : _ghHandler(request);

    private static ProcessResult Ok(string stdout) => new(ProcessOutcome.Exited, 0, stdout, string.Empty);

    private string? _readOverride;

    private string ReadData() => (_readOverride ?? ReadTemplate)
        .Replace("@HEAD@", ExamplePrRef.HeadSha, StringComparison.Ordinal)
        .Replace("@THREAD@", ThreadId, StringComparison.Ordinal)
        .Replace("@MINE@", MineId, StringComparison.Ordinal)
        .Replace("@OTHER@", OtherId, StringComparison.Ordinal)
        .Replace("@CMINE@", MineConversation, StringComparison.Ordinal)
        .Replace("@COTHER@", OtherConversation, StringComparison.Ordinal)
        .Replace("@PATH@", Touched, StringComparison.Ordinal)
        .Replace("@RESOLVED@", _resolved, StringComparison.Ordinal)
        .Replace("@PENDING@", _pendingReview, StringComparison.Ordinal);

    private const string ReadTemplate = """
        {"data":{"viewer":{"login":"me"},"repository":{"pullRequest":{"id":"PR_kwDOpr42","headRefOid":"@HEAD@",
        "reviewThreads":{"pageInfo":{"hasNextPage":false},"nodes":[{"id":"@THREAD@","isResolved":@RESOLVED@,"isOutdated":false,"path":"@PATH@","diffSide":"RIGHT","line":3,"startLine":null,"originalLine":3,
          "viewerCanResolve":true,"viewerCanUnresolve":true,
          "comments":{"pageInfo":{"hasNextPage":false},"nodes":[
            {"id":"@MINE@","databaseId":101,"body":"mine","createdAt":"2026-12-01T10:00:00Z","updatedAt":"2026-12-01T10:00:00Z","author":{"login":"Me"},"viewerCanUpdate":true,"viewerCanDelete":true,"state":"SUBMITTED",
             "reactionGroups":[{"content":"HEART","viewerHasReacted":true,"reactors":{"totalCount":2}},{"content":"EYES","viewerHasReacted":false,"reactors":{"totalCount":0}}]},
            {"id":"@OTHER@","databaseId":102,"body":"theirs","createdAt":"2026-12-01T11:00:00Z","updatedAt":"2026-12-01T11:00:00Z","author":{"login":"other"},"viewerCanUpdate":false,"viewerCanDelete":false,"state":"SUBMITTED","reactionGroups":[]}]}}]},
        "comments":{"pageInfo":{"hasNextPage":false},"nodes":[
          {"id":"@CMINE@","databaseId":201,"body":"conv mine","createdAt":"2026-12-02T10:00:00Z","updatedAt":"2026-12-02T10:00:00Z","author":{"login":"me"},"viewerCanUpdate":true,"viewerCanDelete":true,"reactionGroups":[]},
          {"id":"@COTHER@","databaseId":202,"body":"conv theirs","createdAt":"2026-12-02T11:00:00Z","updatedAt":"2026-12-02T11:00:00Z","author":null,"viewerCanUpdate":false,"viewerCanDelete":false,"reactionGroups":[]}]},
        "reviews":{"nodes":@PENDING@}}}}}
        """;

    private static string Op(string op, params (string Name, object? Value)[] fields)
    {
        var json = new JsonObject { ["op"] = op };
        foreach ((string name, object? value) in fields)
        {
            json[name] = value switch { null => null, string s => s, int i => i, bool b => b, _ => throw new InvalidOperationException() };
        }

        return json.ToJsonString();
    }

    private async Task<(HttpStatusCode Status, JsonNode Body)> CommentsPostAsync(string cookie, string suffix, string body)
    {
        HttpResponseMessage r = await PostAsync(cookie, body, CommentsUrl + suffix);
        return (r.StatusCode, await JsonAsync(r));
    }

    /// <summary>Preview then confirm; returns the confirm answer.</summary>
    private async Task<(HttpStatusCode Status, JsonNode Body)> DoAsync(string cookie, string opJson)
    {
        (HttpStatusCode previewStatus, JsonNode preview) = await CommentsPostAsync(cookie, "/preview", opJson);
        if (previewStatus != HttpStatusCode.OK)
        {
            return (previewStatus, preview);
        }

        JsonObject confirm = JsonNode.Parse(opJson)!.AsObject();
        confirm["nonce"] = preview["nonce"]!.GetValue<string>();
        return await CommentsPostAsync(cookie, "/op", confirm.ToJsonString());
    }

    private List<ProcessRequest> Writes() => [.. _gh.Requests.Where(r => !(r.StandardInput?.Contains("viewer { login }", StringComparison.Ordinal) ?? false))];

    private string CommentsCache => Path.Combine(ReviewsDirectory, "comments.cache.json");

    [Fact]
    public async Task Comments_are_read_only_on_refresh_cached_privately_throttled_and_kept_out_of_stories_and_snapshots()
    {
        string cookie = await LoginAsync();
        JsonNode empty = await JsonAsync(await GetAsync(CommentsUrl, cookie));
        Assert.Null(empty["fetchedAt"]);
        Assert.Empty(_gh.Requests);

        JsonNode fresh = await JsonAsync(await GetAsync(CommentsUrl + "?refresh=1", cookie));
        Assert.Equal("me", fresh["viewer"]!["login"]!.GetValue<string>());
        Assert.True(fresh["refreshed"]!.GetValue<bool>());
        JsonNode thread = Assert.Single(fresh["threads"]!.AsArray())!;
        Assert.Equal((ThreadId, Touched, "RIGHT", 3, false), (thread["id"]!.GetValue<string>(), thread["path"]!.GetValue<string>(), thread["side"]!.GetValue<string>(), thread["line"]!.GetValue<int>(), thread["resolved"]!.GetValue<bool>()));
        JsonNode mine = thread["comments"]![0]!;
        Assert.Equal(("Me", 101, true, true), (mine["author"]!.GetValue<string>(), mine["databaseId"]!.GetValue<int>(), mine["canUpdate"]!.GetValue<bool>(), mine["canDelete"]!.GetValue<bool>()));
        JsonNode reaction = Assert.Single(mine["reactions"]!.AsArray())!;
        Assert.Equal(("HEART", 2, true), (reaction["content"]!.GetValue<string>(), reaction["count"]!.GetValue<int>(), reaction["viewerReacted"]!.GetValue<bool>()));
        Assert.Equal("ghost", fresh["conversation"]![1]!["author"]!.GetValue<string>());
        Assert.Null(fresh["pendingReview"]);

        // The only gh call is the fixed read, with its variables on stdin.
        ProcessRequest call = Assert.Single(_gh.Requests);
        Assert.Equal(["api", "graphql", "--input", "-"], call.Arguments);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(CommentsCache));
        }

        JsonNode cached = await JsonAsync(await GetAsync(CommentsUrl, cookie));
        Assert.True(cached["cached"]!.GetValue<bool>());
        Assert.False(cached["refreshed"]!.GetValue<bool>());
        Assert.Single(_gh.Requests);

        JsonNode throttled = await JsonAsync(await GetAsync(CommentsUrl + "?refresh=1", cookie));
        Assert.True(throttled["throttled"]!.GetValue<bool>());
        Assert.Single(_gh.Requests);
        _clockSkew += CommentsService.MinRefreshInterval + TimeSpan.FromSeconds(1);
        Assert.True((await JsonAsync(await GetAsync(CommentsUrl + "?refresh=1", cookie)))["refreshed"]!.GetValue<bool>());
        Assert.Equal(2, _gh.Requests.Count);

        // Comments never enter the story payload or the snapshot.
        string story = (await StoryAsync(cookie)).ToJsonString();
        Assert.DoesNotContain("conv mine", story, StringComparison.Ordinal);
        Assert.DoesNotContain(Directory.EnumerateFiles(_raw, "*", SearchOption.AllDirectories), f => File.ReadAllText(f).Contains("conv theirs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_damaged_cache_is_moved_aside_on_the_next_save_and_the_cache_goes_with_the_PR()
    {
        string cookie = await LoginAsync();
        Directory.CreateDirectory(ReviewsDirectory);
        File.WriteAllText(CommentsCache, """{"kind":"prtool-comments","kind":"x"}""");

        JsonNode damaged = await JsonAsync(await GetAsync(CommentsUrl, cookie));
        Assert.True(damaged["cacheDamaged"]!.GetValue<bool>());
        Assert.Null(damaged["fetchedAt"]);

        _ = await GetAsync(CommentsUrl + "?refresh=1", cookie);
        Assert.Single(Directory.GetFiles(ReviewsDirectory, "comments.stale-*.json"));
        Assert.False((await JsonAsync(await GetAsync(CommentsUrl, cookie)))["cacheDamaged"]!.GetValue<bool>());

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(cookie, Confirm42, RemoveUrl)).StatusCode);
        Assert.False(Directory.Exists(ReviewsDirectory));
    }

    public static TheoryData<string, string> Writes_ { get; } = new()
    {
        { """{"op":"comment-line","path":"src/Widgets/WidgetOptions.cs","side":"RIGHT","line":3,"body":"BODY-MARKER"}""", "repos/example-org/example-repo/pulls/42/comments" },
        { """{"op":"comment-line","path":"src/Widgets/WidgetOptions.cs","side":"RIGHT","line":4,"startLine":2,"body":"BODY-MARKER"}""", "repos/example-org/example-repo/pulls/42/comments" },
        { """{"op":"reply","threadId":"PRRT_kwDOthread1","body":"BODY-MARKER"}""", "repos/example-org/example-repo/pulls/42/comments/101/replies" },
        { """{"op":"edit","commentId":"PRRC_kwDOmine1","body":"BODY-MARKER"}""", "updatePullRequestReviewComment" },
        { """{"op":"delete","commentId":"PRRC_kwDOmine1"}""", "deletePullRequestReviewComment" },
        { """{"op":"resolve","threadId":"PRRT_kwDOthread1"}""", "resolveReviewThread" },
        { """{"op":"conversation-add","body":"BODY-MARKER"}""", "addComment" },
        { """{"op":"conversation-edit","commentId":"IC_kwDOmine1","body":"BODY-MARKER"}""", "updateIssueComment" },
        { """{"op":"conversation-delete","commentId":"IC_kwDOmine1"}""", "deleteIssueComment" },
        { """{"op":"react-add","subjectId":"PRRC_kwDOother2","content":"ROCKET"}""", "addReaction" },
        { """{"op":"react-remove","subjectId":"PRRC_kwDOmine1","content":"HEART"}""", "removeReaction" },
        { """{"op":"review-submit","event":"APPROVE"}""", "submitPullRequestReview" },
    };

    [Theory]
    [MemberData(nameof(Writes_))]
    public async Task A_confirmed_operation_makes_exactly_its_gh_calls_with_all_text_on_stdin(string opJson, string expected)
    {
        string cookie = await LoginAsync();
        _ghHandler = r => Ok("""{"data":{"addPullRequestReview":{"pullRequestReview":{"id":"PRR_kwDOpending1"}}}}""");

        (HttpStatusCode status, JsonNode answer) = await DoAsync(cookie, opJson);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(answer["ok"]!.GetValue<bool>());
        Assert.NotNull(answer["comments"]);
        List<ProcessRequest> writes = Writes();
        ProcessRequest last = writes[^1];
        Assert.Contains(expected, last.Arguments.Count == 4 ? last.StandardInput : last.Arguments[1], StringComparison.Ordinal);
        Assert.All(_gh.Requests, r => Assert.DoesNotContain(r.Arguments, a => a.Contains("MARKER", StringComparison.Ordinal) || a.Contains("script", StringComparison.Ordinal)));
        // review-submit with no pending review first creates one.
        Assert.Equal(opJson.Contains("review-submit", StringComparison.Ordinal) ? 2 : 1, writes.Count);
    }

    [Fact]
    public async Task The_preview_names_the_target_and_escapes_the_body_and_the_nonce_is_single_use_short_lived_and_bound()
    {
        string cookie = await LoginAsync();
        string op = Op("conversation-add", ("body", Marker));

        (HttpStatusCode status, JsonNode preview) = await CommentsPostAsync(cookie, "/preview", op);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(("example-org/example-repo", 42, "me"), (preview["target"]!["repo"]!.GetValue<string>(), preview["target"]!["number"]!.GetValue<int>(), preview["target"]!["login"]!.GetValue<string>()));
        Assert.Contains("&lt;script&gt;", preview["bodyHtmlSafe"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", preview["bodyHtmlSafe"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Empty(Writes());
        string nonce = preview["nonce"]!.GetValue<string>();

        string Confirm(string body, string n) => ((JsonObject)JsonNode.Parse(Op("conversation-add", ("body", body)))!).Also(o => o["nonce"] = n).ToJsonString();

        // wrong body, no nonce, unknown nonce, wrong op: refused, and a failed attempt spends the nonce
        Assert.Equal(HttpStatusCode.Conflict, (await CommentsPostAsync(cookie, "/op", Confirm("another body", nonce))).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await CommentsPostAsync(cookie, "/op", Confirm(Marker, nonce))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await CommentsPostAsync(cookie, "/op", op)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await CommentsPostAsync(cookie, "/op", Confirm(Marker, "A".PadRight(32, 'A')))).Status);
        Assert.Empty(Writes());

        // reuse after success
        nonce = (await CommentsPostAsync(cookie, "/preview", op)).Body["nonce"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.OK, (await CommentsPostAsync(cookie, "/op", Confirm(Marker, nonce))).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await CommentsPostAsync(cookie, "/op", Confirm(Marker, nonce))).Status);
        Assert.Single(Writes());

        // expiry
        nonce = (await CommentsPostAsync(cookie, "/preview", op)).Body["nonce"]!.GetValue<string>();
        _clockSkew += CommentsService.NonceLifetime + TimeSpan.FromSeconds(1);
        Assert.Equal(HttpStatusCode.Conflict, (await CommentsPostAsync(cookie, "/op", Confirm(Marker, nonce))).Status);
        Assert.Single(Writes());
    }

    [Fact]
    public void A_nonce_is_bound_to_its_pull_request()
    {
        var service = new CommentsService(
            _tree.Host(new FakeProcessRunner()) with { Clock = new ManualClock(() => DateTimeOffset.UtcNow + _clockSkew) },
            new ReviewProgressStore(_reviews),
            () => new GhClient(_gh, new GhOptions("/opt/fake/bin/gh"), new InterimStderrRedactor()));
        var op = (JsonObject)JsonNode.Parse(Op("conversation-add", ("body", "hi")))!;
        string nonce = JsonNode.Parse(service.Preview("example-org", "example-repo", "42", op, () => true).Json)!["nonce"]!.GetValue<string>();
        op["nonce"] = nonce;

        Assert.Equal(409, service.Execute("example-org", "example-repo", "43", op, () => true).Status);
        Assert.Equal(409, service.Execute("example-org", "example-repo", "42", op, () => true).Status);
        Assert.Empty(Writes());
    }

    public static TheoryData<string, HttpStatusCode, string> Refusals { get; } = new()
    {
        { """{"op":"edit","commentId":"PRRC_kwDOother2","body":"x"}""", HttpStatusCode.Forbidden, "not-yours" },
        { """{"op":"delete","commentId":"PRRC_kwDOother2"}""", HttpStatusCode.Forbidden, "not-yours" },
        { """{"op":"conversation-edit","commentId":"IC_kwDOother2","body":"x"}""", HttpStatusCode.Forbidden, "not-yours" },
        { """{"op":"conversation-delete","commentId":"IC_kwDOother2"}""", HttpStatusCode.Forbidden, "not-yours" },
        { """{"op":"edit","commentId":"PRRC_kwDOnotinthispr","body":"x"}""", HttpStatusCode.NotFound, "unknown-target" },
        { """{"op":"reply","threadId":"PRRT_kwDOnotinthispr","body":"x"}""", HttpStatusCode.NotFound, "unknown-target" },
        { """{"op":"conversation-edit","commentId":"PRRC_kwDOmine1","body":"x"}""", HttpStatusCode.NotFound, "unknown-target" },
        { """{"op":"unresolve","threadId":"PRRT_kwDOthread1"}""", HttpStatusCode.Conflict, "bad-state" },
        { """{"op":"pending-delete","commentId":"PRRC_kwDOmine1"}""", HttpStatusCode.Conflict, "bad-state" },
        { """{"op":"merge"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"conversation-add"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"conversation-add","body":"   "}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"conversation-add","body":"x","labels":"bug"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"conversation-add","body":"a\u0000b"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"delete","commentId":"x\"}) { y"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"comment-line","path":"../x","side":"RIGHT","line":1,"body":"x"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"comment-line","path":"a.cs","side":"UP","line":1,"body":"x"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"comment-line","path":"a.cs","side":"RIGHT","line":5,"startLine":9,"body":"x"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"review-submit","event":"DISMISS"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"react-add","subjectId":"PRRC_kwDOmine1","content":"POOP"}""", HttpStatusCode.BadRequest, "bad-request" },
        { """{"op":"op":"x"}""", HttpStatusCode.BadRequest, "bad-request" },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Operations_on_other_peoples_or_unknown_targets_or_malformed_input_are_refused_before_any_write(string opJson, HttpStatusCode expected, string error)
    {
        string cookie = await LoginAsync();
        _resolved = "false";

        (HttpStatusCode status, JsonNode answer) = await CommentsPostAsync(cookie, "/preview", opJson);

        Assert.Equal(expected, status);
        Assert.Equal(error, answer["error"]!.GetValue<string>());
        Assert.Empty(Writes());
    }

    [Fact]
    public async Task Ownership_is_checked_again_when_the_operation_runs()
    {
        string cookie = await LoginAsync();
        string op = Op("edit", ("commentId", MineId), ("body", "x"));
        JsonNode preview = (await CommentsPostAsync(cookie, "/preview", op)).Body;
        var confirm = (JsonObject)JsonNode.Parse(op)!;
        confirm["nonce"] = preview["nonce"]!.GetValue<string>();
        // GitHub now says the comment is not the viewer's (for example a different gh login).
        _ghHandler = r => Ok("{}");
        string other = ReadData().Replace("\"login\":\"me\"}", "\"login\":\"someone-else\"}", StringComparison.Ordinal);
        _readOverride = other;

        (HttpStatusCode status, JsonNode answer) = await CommentsPostAsync(cookie, "/op", confirm.ToJsonString());

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("login-changed", answer["error"]!.GetValue<string>());
        Assert.Empty(Writes());
    }

    [Fact]
    public async Task A_pending_comment_goes_into_one_pending_review_and_a_github_failure_is_shown_redacted_and_never_retried()
    {
        string cookie = await LoginAsync();
        _ghHandler = r => Ok("""{"data":{"addPullRequestReview":{"pullRequestReview":{"id":"PRR_kwDOpending1"}}}}""");
        (HttpStatusCode status, _) = await DoAsync(cookie, Op("comment-line", ("path", Touched), ("side", "RIGHT"), ("line", 2), ("body", "x"), ("pending", true)));
        Assert.Equal(HttpStatusCode.OK, status);
        List<ProcessRequest> writes = Writes();
        Assert.Equal(2, writes.Count);
        Assert.Contains("addPullRequestReview(", writes[0].StandardInput, StringComparison.Ordinal);
        Assert.Contains("addPullRequestReviewThread", writes[1].StandardInput, StringComparison.Ordinal);
        Assert.Contains("PRR_kwDOpending1", writes[1].StandardInput, StringComparison.Ordinal);

        // With a pending review already there, only the thread is added to it.
        _gh.Requests.Clear();
        _pendingReview = """[{"id":"PRR_kwDOexisting","viewerDidAuthor":true}]""";
        _ = await DoAsync(cookie, Op("comment-line", ("path", Touched), ("side", "RIGHT"), ("line", 2), ("body", "y"), ("pending", true)));
        ProcessRequest only = Assert.Single(Writes());
        Assert.Contains("PRR_kwDOexisting", only.StandardInput, StringComparison.Ordinal);

        _gh.Requests.Clear();
        _ghHandler = r => new ProcessResult(ProcessOutcome.Exited, 1, string.Empty, "HTTP 403: nope ghp_0123456789abcdefghijklmnopqrstuvwxyz");
        (HttpStatusCode failed, JsonNode body) = await DoAsync(cookie, Op("conversation-add", ("body", "x")));
        Assert.Equal(HttpStatusCode.BadGateway, failed);
        Assert.Equal("github-error", body["error"]!.GetValue<string>());
        Assert.DoesNotContain("ghp_", body["message"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Single(Writes());
    }

    [Theory]
    [InlineData("/preview")]
    [InlineData("/op")]
    public async Task Comment_posts_pass_every_post_guard(string suffix)
    {
        string cookie = await LoginAsync();
        string body = Op("conversation-add", ("body", "x"));
        string url = CommentsUrl + suffix;

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, body, url, origin: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, body, url, origin: "http://evil.example")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(cookie, body, url, site: "cross-site")).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await PostAsync(cookie, body, url, contentType: "text/plain")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync("prtool=wrong", body, url)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await PostAsync(cookie, new string(' ', 400_000) + body, url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(cookie, body, "/api/comments/example-org/example-repo/43" + suffix)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await PostAsync(cookie, body, CommentsUrl)).StatusCode);
        Assert.Empty(_gh.Requests);
    }
}

internal static class JsonObjectExtensions
{
    public static JsonObject Also(this JsonObject json, Action<JsonObject> change)
    {
        change(json);
        return json;
    }
}

public sealed partial class StoryServerTests
{
    [Fact]
    public async Task A_slow_lsp_request_does_not_block_other_routes_and_lsp_requests_keep_the_guards()
    {
        string cookie = await LoginAsync();
        var release = new TaskCompletionSource();
        _server.LspRequestHook = () => release.Task;

        Task<HttpResponseMessage> slow = GetAsync("/api/lsp/status", cookie);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(slow.IsCompleted);
        HttpResponseMessage stories = await GetAsync("/api/stories", cookie).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, stories.StatusCode);

        release.SetResult();
        HttpResponseMessage answered = await slow;
        JsonNode body = await JsonAsync(answered);
        Assert.False(body["enabled"]!.GetValue<bool>());
        Assert.Empty(body["servers"]!.AsArray());
        _server.LspRequestHook = null;

        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/api/lsp/status", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync("/api/lsp/status", cookie, r => r.Headers.Add("Origin", "http://evil.example"))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await PostAsync(cookie, "{}", "/api/lsp/status")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync("/api/lsp/other", cookie)).StatusCode);
    }
}
