using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PrTooling.Cli.Authoring;
using PrTooling.Cli.Comments;
using PrTooling.Cli.Files;
using PrTooling.Core.Intervals;
using PrTooling.Core.Json;
using PrTooling.Core.Model;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;
using PrTooling.Store;

namespace PrTooling.Cli.Stories;

/// <summary>
/// The loopback HTTP server behind <c>prtool serve</c>: a small JSON API over the local stories and
/// snapshots, plus the built viewer app as static files. Nothing leaves the machine.
/// <list type="bullet">
/// <item>Binds <c>127.0.0.1</c> only. The Host header must be exactly <c>127.0.0.1:&lt;port&gt;</c> (a DNS-rebinding
/// page can send any other); a cross-site <c>Sec-Fetch-Site</c> or a foreign <c>Origin</c> is refused.</item>
/// <item>A per-run random token. Visiting <c>/?t=&lt;token&gt;</c> sets an HttpOnly, SameSite=Strict cookie and
/// redirects; every other request needs that cookie (constant-time compare).</item>
/// <item>Routes are a fixed grammar, every segment matched against a strict pattern, so there is no traversal:
/// <c>GET /api/stories</c>, <c>GET /api/story/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/&lt;file&gt;.json</c>,
/// <c>POST /api/review/...</c> (the one write: local review progress), <c>GET /assets/&lt;file&gt;</c>, and the app's
/// <c>index.html</c> for <c>/</c>, <c>/s/...</c> (a story, or a rabbit-hole stop under <c>.../h/&lt;tour&gt;/&lt;step&gt;</c>)
/// and <c>/f/...</c> (a code view), so a refresh, Back or a shared link reaches the app. <c>GET /api/file/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;?path=..</c> serves
/// a touched file or a cached context file as sanitised lines (never eval-only, never the network). Directories and files that are links are refused.</item>
/// <item>A POST needs the cookie, an <c>Origin</c> that is ours, a same-origin fetch, a JSON content type and a
/// small body; every field is matched against a fixed set or pattern. The scope is resolved on the server from
/// the validated story, never from ids the client sends.</item>
/// <item>Only the author-visible partition is read, through <see cref="StoryRenderCommand.Load"/>, and only a story
/// that validates is served. Responses carry a Content-Security-Policy (the app: <c>script-src 'self'</c>, no
/// inline script, no network but this origin), no-store caching, a same-origin referrer policy, nosniff and no
/// framing.</item>
/// </list>
/// Requests are handled one at a time.
/// </summary>
internal sealed partial class StoryServer : IDisposable
{
    internal const string AppPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data:; font-src 'self'; base-uri 'none'; form-action 'none'";
    private const string LockedPolicy = "default-src 'none'; base-uri 'none'; form-action 'none'";
    private const string FramePolicy = "; frame-ancestors 'none'";
    private const string CookieName = "prtool";
    private const int MaxBodyBytes = 8192;
    private const int MaxCommentBodyBytes = (4 * 65536) + 8192;
    private const long MaxAssetBytes = 16L * 1024 * 1024;
    private const string Json = "application/json; charset=utf-8";
    private const string Text = "text/plain; charset=utf-8";

    private static readonly Dictionary<string, string> AssetTypes = new(StringComparer.Ordinal)
    {
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".woff2"] = "font/woff2",
        [".png"] = "image/png",
        [".ico"] = "image/x-icon",
    };

    private readonly CliHost _host;
    private readonly string _storiesRoot;
    private readonly string _reviewsRoot;
    private readonly string _rawRoot;
    private readonly string _webRoot;
    private readonly ReviewProgressStore _progress;

    /// <summary>Where code-navigation worktrees live: <c>.prtool/work</c> beside <c>reviews/</c> (gitignored, removed with the PR and by purge).</summary>
    private string WorkRoot => Path.Combine(Path.GetDirectoryName(_reviewsRoot)!, ".prtool", "work");
    private readonly CommentsService _comments;
    private readonly byte[] _token;
    private readonly HttpListener _listener = new();
    private CancellationTokenSource? _stop;
    private Task? _loop;

    public StoryServer(CliHost host, string storiesRoot, string rawRoot, string reviewsRoot, string webRoot, int port, Func<GhClient>? ghFactory = null)
    {
        _host = host;
        _storiesRoot = storiesRoot;
        _rawRoot = rawRoot;
        _webRoot = webRoot;
        _reviewsRoot = reviewsRoot;
        _progress = new ReviewProgressStore(reviewsRoot);
        _comments = new CommentsService(host, _progress, ghFactory ?? (() => new GhClient(
            host.ProcessRunner,
            new GhOptions(ExecutableResolver.Resolve("gh", Environment.GetEnvironmentVariable("PATH"))) { Timeout = TimeSpan.FromSeconds(45) },
            new InterimStderrRedactor())));
        Port = port == 0 ? FreePort() : port;
        _token = RandomNumberGenerator.GetBytes(32);
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
    }

    public int Port { get; }

    /// <summary>The URL to open once: it carries the token that is exchanged for the cookie.</summary>
    public Uri LoginUri => new($"http://127.0.0.1:{Port}/?t={Base64Url(_token)}");

    public void Start()
    {
        _listener.Start();
        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_stop.Token));
    }

    public static async Task WaitAsync(CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public void Dispose()
    {
        _stop?.Cancel();
        _listener.Close();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        _stop?.Dispose();
    }

    private async Task LoopAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            try
            {
                Handle(context);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The class only; never a message or a path.
                Respond(context, 500, Json, StoryApi.ErrorJson("internal", message: ex.GetType().Name));
            }
        }
    }

    private void Handle(HttpListenerContext context)
    {
        HttpListenerRequest request = context.Request;

        if (!string.Equals(request.Headers["Host"], $"127.0.0.1:{Port}", StringComparison.Ordinal))
        {
            Respond(context, 400, Text, "bad host");
            return;
        }

        string? site = request.Headers["Sec-Fetch-Site"];
        string? origin = request.Headers["Origin"];
        if ((site is not null && site is not ("none" or "same-origin"))
            || (origin is not null && !string.Equals(origin, $"http://127.0.0.1:{Port}", StringComparison.Ordinal)))
        {
            Respond(context, 403, Text, "forbidden");
            return;
        }

        string path = request.Url?.AbsolutePath ?? "/";
        Match reviewRoute = ApiReviewPath().Match(path);
        Match rangesRoute = ApiRangesPath().Match(path);
        Match removeRoute = ApiPrRemovePath().Match(path);
        Match bookmarksRoute = ApiBookmarksPath().Match(path);
        Match commentsRoute = ApiCommentsPath().Match(path);
        bool isPost = request.HttpMethod == "POST";
        bool commentsPost = commentsRoute.Success && commentsRoute.Groups["sub"].Success;
        if (!(request.HttpMethod is "GET" or "HEAD") && !(isPost && (reviewRoute.Success || rangesRoute.Success || removeRoute.Success || bookmarksRoute.Success || commentsPost)))
        {
            context.Response.AddHeader("Allow", "GET, HEAD");
            Respond(context, 405, Text, "method not allowed");
            return;
        }

        string? offered = request.QueryString["t"];
        if (path == "/" && offered is not null)
        {
            if (!TokenMatches(offered))
            {
                Respond(context, 403, Text, "forbidden");
                return;
            }

            context.Response.AppendHeader("Set-Cookie", $"{CookieName}={Base64Url(_token)}; Path=/; HttpOnly; SameSite=Strict");
            context.Response.Redirect("/");
            context.Response.StatusCode = 302;
            Seal(context.Response, LockedPolicy);
            context.Response.Close();
            return;
        }

        Cookie? cookie = request.Cookies[CookieName];
        if (cookie is null || !TokenMatches(cookie.Value))
        {
            Respond(context, 403, Text, "forbidden: open the URL that prtool serve printed");
            return;
        }

        bool head = request.HttpMethod == "HEAD";
        if (path.StartsWith("/api/lsp/", StringComparison.Ordinal))
        {
            // Every guard above has passed. Only /api/lsp/* leaves the request thread (a language server can take minutes);
            // all other routes stay on it, one at a time.
            _ = Task.Run(() => HandleLspAsync(context, path, head));
            return;
        }

        if (isPost)
        {
            if (commentsPost)
            {
                HandleCommentsPost(context, commentsRoute);
            }
            else if (bookmarksRoute.Success)
            {
                HandleBookmarks(context, bookmarksRoute);
            }
            else if (removeRoute.Success)
            {
                HandleRemove(context, removeRoute);
            }
            else if (rangesRoute.Success)
            {
                HandleRanges(context, rangesRoute);
            }
            else
            {
                HandleReview(context, reviewRoute);
            }

            return;
        }

        if (path == "/api/stories")
        {
            Respond(context, 200, Json, StoriesJson(), head);
            return;
        }

        if (commentsRoute.Success && !commentsPost)
        {
            HandleCommentsGet(context, commentsRoute, head);
            return;
        }

        if (path == "/api/bookmarks")
        {
            Respond(context, 200, Json, BookmarksOverviewJson(), head);
            return;
        }

        Match apiStory = ApiStoryPath().Match(path);
        if (apiStory.Success)
        {
            HandleStory(context, apiStory, head);
            return;
        }

        Match apiFile = ApiFilePath().Match(path);
        if (apiFile.Success)
        {
            HandleFile(context, apiFile, head);
            return;
        }

        Match asset = AssetPath().Match(path);
        if (asset.Success)
        {
            HandleAsset(context, asset.Groups["f"].Value, head);
            return;
        }

        if (path == "/" || StoryPagePath().IsMatch(path) || TrailPagePath().IsMatch(path) || FilePagePath().IsMatch(path))
        {
            HandleApp(context, head);
            return;
        }

        Respond(context, 404, Text, "not found");
    }

    /// <summary>Test hook: runs inside an /api/lsp request before it answers (proves such a request does not block other routes).</summary>
    internal Func<Task>? LspRequestHook { get; set; }

    /// <summary>
    /// /api/lsp/*, off the request thread. Slice 0: <c>GET /api/lsp/status</c> answers <c>{enabled:false,servers:[]}</c>; everything else is 404
    /// (no POST route exists yet, so a POST never gets here: the method check in <see cref="Handle"/> answered 405). See docs/design/lsp.md.
    /// </summary>
    private async Task HandleLspAsync(HttpListenerContext context, string path, bool head)
    {
        try
        {
            if (LspRequestHook is { } hook)
            {
                await hook().ConfigureAwait(false);
            }

            if (path == "/api/lsp/status")
            {
                Respond(context, 200, Json, new JsonObject { ["enabled"] = false, ["servers"] = new JsonArray() }.ToJsonString(), head);
                return;
            }

            Respond(context, 404, Text, "not found");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            try
            {
                Respond(context, 500, Json, StoryApi.ErrorJson("internal", message: ex.GetType().Name));
            }
            catch (Exception inner) when (inner is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                // The client went away.
            }
        }
    }

    private void HandleApp(HttpListenerContext context, bool head)
    {
        string index = Path.Combine(_webRoot, "index.html");
        if (!IsRealFile(index, _webRoot))
        {
            Respond(context, 503, Text, "the viewer app is not built: run `npm ci && npm run build` in web/ and restart prtool serve.");
            return;
        }

        Respond(context, 200, "text/html; charset=utf-8", File.ReadAllText(index), head, AppPolicy);
    }

    private void HandleAsset(HttpListenerContext context, string file, bool head)
    {
        string path = Path.Combine(_webRoot, "assets", file);
        string extension = Path.GetExtension(file);
        if (!AssetTypes.TryGetValue(extension, out string? type) || !IsRealFile(path, _webRoot) || new FileInfo(path).Length > MaxAssetBytes)
        {
            Respond(context, 404, Text, "not found");
            return;
        }

        byte[] bytes = File.ReadAllBytes(path);
        RespondBytes(context, 200, type, bytes, head, AppPolicy);
    }

    private void HandleStory(HttpListenerContext context, Match match, bool head)
    {
        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        string file = match.Groups["f"].Value;
        if (!TryPaths(owner, repo, number, file, out string storyFile, out string snapshot))
        {
            Respond(context, 404, Json, StoryApi.ErrorJson("not-found"), head);
            return;
        }

        StoryRenderCommand.Loaded loaded = StoryRenderCommand.Load(_host, storyFile, snapshot, $"fixtures/raw/{owner}/{repo}/{number}");
        if (loaded.Value is not { } prepared)
        {
            Respond(context, loaded.Error is null ? 422 : 500, Json, loaded.Error is null ? StoryApi.ErrorJson("invalid", loaded.Violations) : StoryApi.ErrorJson("load", message: loaded.Error), head);
            return;
        }

        var scopes = new ReviewScopes(prepared.Story, prepared.Units);
        ReviewProgressStore.State state = _progress.Load(owner, repo, number, prepared.Fingerprint, scopes.Contains);
        Respond(context, 200, Json, StoryApi.StoryJson(prepared, state.Reviewed, state.Ranges, _progress.LoadBookmarks(owner, repo, number).Bookmarks, state.Stale), head);
    }

    /// <summary>
    /// POST /api/review/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/&lt;file&gt;, body <c>{"scope":..,"key":..,"to":true|false}</c>: marks or unmarks units as
    /// reviewed and answers the full reviewed set.
    /// </summary>
    private void HandleReview(HttpListenerContext context, Match match)
    {
        if (!TryReadPostBody(context, MaxBodyBytes, out string body))
        {
            return;
        }

        string scope = string.Empty;
        string key = string.Empty;
        bool to = false;
        bool toGiven = false;
        try
        {
            if (JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false }) is JsonObject fields)
            {
                scope = fields["scope"] is JsonValue s && s.TryGetValue(out string? sv) ? sv : string.Empty;
                key = fields["key"] is JsonValue k && k.TryGetValue(out string? kv) ? kv : string.Empty;
                toGiven = fields["to"] is JsonValue t && t.TryGetValue(out to);
            }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
            return;
        }

        if (scope is not ("hunk" or "file" or "group" or "class" or "all") || !KeyPattern().IsMatch(key) || !toGiven)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
            return;
        }

        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        string file = match.Groups["f"].Value;
        if (!TryPaths(owner, repo, number, file, out string storyFile, out string snapshot))
        {
            Respond(context, 404, Json, StoryApi.ErrorJson("not-found"));
            return;
        }

        StoryRenderCommand.Loaded loaded = StoryRenderCommand.Load(_host, storyFile, snapshot, $"fixtures/raw/{owner}/{repo}/{number}");
        if (loaded.Value is not { } prepared)
        {
            Respond(context, 422, Json, StoryApi.ErrorJson("invalid", message: "the story does not validate; nothing was saved"));
            return;
        }

        var scopes = new ReviewScopes(prepared.Story, prepared.Units);
        IReadOnlyList<string>? ids = scopes.Resolve(scope, key);
        if (ids is null)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("unknown-scope"));
            return;
        }

        ReviewProgressStore.State? saved = _progress.Update(
            owner,
            repo,
            number,
            prepared.Story["prRef"]!,
            prepared.Fingerprint,
            scopes.Contains,
            state =>
            {
                if (to)
                {
                    state.Reviewed.UnionWith(ids);
                }
                else
                {
                    state.Reviewed.ExceptWith(ids);
                }

                return true;
            },
            _host.Clock.GetUtcNow(),
            () => IsRealDirectory(snapshot, _rawRoot));
        if (saved is null)
        {
            Respond(context, 404, Json, StoryApi.ErrorJson("not-found"));
            return;
        }

        HashSet<string> reviewed = saved.Reviewed;
        Respond(context, 200, Json, StoryApi.ReviewedJson(reviewed, scopes.All.Count));
    }

    /// <summary>
    /// The checks every POST passes: our Origin must be present (never "null"; the Origin value itself was checked in Handle),
    /// same-origin fetch metadata, JSON content type and a bounded body. Answers the refusal itself and returns false.
    /// </summary>
    private static bool TryReadPostBody(HttpListenerContext context, int maxBytes, out string body)
    {
        body = string.Empty;
        HttpListenerRequest request = context.Request;
        string? site = request.Headers["Sec-Fetch-Site"];
        if (request.Headers["Origin"] is null || (site is not null && site != "same-origin"))
        {
            Respond(context, 403, Text, "forbidden");
            return false;
        }

        if (!IsJsonContentType(request.ContentType))
        {
            Respond(context, 415, Text, "unsupported media type");
            return false;
        }

        if (request.ContentLength64 is < 0 or > int.MaxValue || request.ContentLength64 > maxBytes)
        {
            Respond(context, 413, Text, "bad request size");
            return false;
        }

        using var reader = new StreamReader(request.InputStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        body = reader.ReadToEnd();
        return true;
    }

    /// <summary>
    /// POST /api/review/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/ranges, body <c>{"op":"mark"|"unmark","path","side":"head"|"base","repo"?,"sha"?,"from","to"}</c>:
    /// marks (union) or unmarks (subtract) lines of a file as reviewed, independent of the hunk marks. The file must resolve as in
    /// <c>GET /api/file</c> (404 <c>not-found</c> / <c>not-fetched</c> otherwise); <c>to</c> is clamped to the file's last line.
    /// Answers the merged ranges of that file and the totals. Progress for a different diff is discarded, as for unit marks.
    /// </summary>
    private void HandleRanges(HttpListenerContext context, Match match)
    {
        if (!TryReadPostBody(context, MaxBodyBytes, out string body))
        {
            return;
        }

        if (!TryParseRangeRequest(body, out RangeRequest? request) || request is null)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
            return;
        }

        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        string snapshot = Path.Combine(_rawRoot, owner, repo, number);
        if (!IsRealDirectory(snapshot, _rawRoot))
        {
            Respond(context, 404, Json, FileStatus("not-found"));
            return;
        }

        FileResolution resolved = ResolveFile(snapshot, request.Path, request.Side, request.Repository, request.Sha);
        if (resolved.Failure is { } failure)
        {
            Respond(context, failure.Status, Json, FileStatus(failure.Name));
            return;
        }

        if (resolved.Content is null)
        {
            Respond(context, 404, Json, FileStatus("not-fetched", FileText.FetchCommand(snapshot, resolved.CommandRepo, resolved.CommandSha, request.Path)));
            return;
        }

        int total = FileText.Of(resolved.Content).TotalLines;
        if (LineRanges.Clamp(request.From, request.To, total) is not { } range)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
            return;
        }

        // The same key GET /api/file reports: a touched file has no repo/sha; a context file is head side, lower-case repo, the SHA.
        var key = new RangeKey(request.Path, resolved.FileRepo is null ? request.Side : "head", resolved.FileRepo, resolved.FileSha);
        string fingerprint;
        JsonNode prRefNode;
        try
        {
            AuthoringInput input = AuthoringInput.Open(_host, snapshot);
            fingerprint = input.Diff.Fingerprint;
            PrRef pr = input.Reader.PrRef;
            prRefNode = new JsonObject { ["owner"] = pr.Owner, ["repo"] = pr.Repo, ["number"] = pr.Number, ["baseSha"] = pr.BaseSha, ["headSha"] = pr.HeadSha };
        }
        catch (Exception ex) when (ex is AuthoringInputException or SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Respond(context, 500, Json, FileStatus("snapshot-error"));
            return;
        }

        bool accepted = true;
        ReviewProgressStore.State? saved = _progress.Update(
            owner,
            repo,
            number,
            prRefNode,
            fingerprint,
            _ => true,
            state =>
            {
                accepted = request.Mark ? state.Ranges.TryMark(key, range) : state.Ranges.TryUnmark(key, range);
                return accepted;
            },
            _host.Clock.GetUtcNow(),
            () => IsRealDirectory(snapshot, _rawRoot));
        if (saved is null)
        {
            Respond(context, 404, Json, FileStatus("not-found"));
            return;
        }

        if (!accepted)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("limit-reached"));
            return;
        }

        IReadOnlyList<LineSpan> ranges = saved.Ranges.Get(key);
        var result = new JsonObject
        {
            ["path"] = ShowCommand.Clean(key.Path),
            ["side"] = key.Side,
            ["repo"] = key.Repo,
            ["sha"] = key.Sha,
            ["totalLines"] = total,
            ["ranges"] = ReviewedRanges.RangesJson(ranges),
            ["reviewedLines"] = LineRanges.Coverage(ranges),
            ["totals"] = new JsonObject { ["files"] = saved.Ranges.Files, ["ranges"] = saved.Ranges.RangeCount, ["lines"] = saved.Ranges.Lines },
        };
        Respond(context, 200, Json, result.ToJsonString());
    }

    private sealed record RangeRequest(bool Mark, string Path, string Side, RepositoryName? Repository, string? Sha, long From, long To);

    /// <summary>The strict body of the range route: exactly the known members, the right types, and the key rules. No clamping here.</summary>
    private static bool TryParseRangeRequest(string body, out RangeRequest? request)
    {
        request = null;
        try
        {
            if (JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonObject o || o.Any(m => m.Key is not ("op" or "path" or "side" or "repo" or "sha" or "from" or "to")))
            {
                return false;
            }

            string? op = o["op"] is JsonValue ov && ov.TryGetValue(out string? opText) ? opText : null;
            string? path = o["path"] is JsonValue pv && pv.TryGetValue(out string? pathText) ? pathText : null;
            string? side = o["side"] is JsonValue sv && sv.TryGetValue(out string? sideText) ? sideText : null;
            string? repoText = null;
            string? sha = null;
            if ((o["repo"] is not null && !(o["repo"] is JsonValue rv && rv.TryGetValue(out repoText)))
                || (o["sha"] is not null && !(o["sha"] is JsonValue hv && hv.TryGetValue(out sha))))
            {
                return false;
            }

            if (op is not ("mark" or "unmark") || path is null || path.Length is 0 or > 400 || side is not ("head" or "base")
                || (!RepoPath.IsValid(path) && ContextPath.Check(path) is not null)
                || (repoText is null) != (sha is null)
                || (sha is not null && !FilesCommand.FullShaPattern().IsMatch(sha))
                || !(o["from"] is JsonValue fv && fv.TryGetValue(out long from))
                || !(o["to"] is JsonValue tv && tv.TryGetValue(out long to))
                || from < 1 || to < from || to > LineRanges.MaxLine)
            {
                return false;
            }

            RepositoryName? repository = null;
            if (repoText is not null && !RepositoryName.TryParse(repoText, out repository))
            {
                return false;
            }

            request = new RangeRequest(op == "mark", path, side, repository, sha, from, to);
            return true;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            // ArgumentException: a member that appears twice.
            return false;
        }
    }

    /// <summary>
    /// POST /api/pr/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/remove, body <c>{"confirm":"&lt;o&gt;/&lt;r&gt;#&lt;n&gt;"}</c> (exactly, case-sensitive): deletes everything for that PR under
    /// the server's own roots (snapshot with its context partition and lock file, stories, review progress). Answers
    /// <c>{"removed":{"snapshot":bool,"stories":int,"reviews":bool}}</c>. 400 bad-request, 409 confirm-mismatch, 404 not-found when nothing existed,
    /// 500 refused (a link or path outside the roots; nothing deleted) or remove-failed. Never echoes a path. See docs/design/landing-page.md.
    /// </summary>
    private void HandleRemove(HttpListenerContext context, Match match)
    {
        if (!TryReadPostBody(context, MaxBodyBytes, out string body))
        {
            return;
        }

        string? confirm = null;
        try
        {
            if (JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false }) is JsonObject o
                && o.Count == 1 && o["confirm"] is JsonValue v && v.TryGetValue(out string? text))
            {
                confirm = text;
            }
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            confirm = null;
        }

        if (confirm is null)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
            return;
        }

        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        if (!string.Equals(confirm, $"{owner}/{repo}#{number}", StringComparison.Ordinal))
        {
            Respond(context, 409, Json, StoryApi.ErrorJson("confirm-mismatch"));
            return;
        }

        PrRemoval.Result result = _progress.Exclusive(() => PrRemoval.Run(_rawRoot, _storiesRoot, _reviewsRoot, owner, repo, number, WorkRoot));
        switch (result.Outcome)
        {
            case PrRemoval.Outcome.Removed:
                Respond(context, 200, Json, new JsonObject
                {
                    ["removed"] = new JsonObject { ["snapshot"] = result.Snapshot, ["stories"] = result.Stories, ["reviews"] = result.Reviews },
                }.ToJsonString());
                break;
            case PrRemoval.Outcome.NothingThere:
                Respond(context, 404, Json, FileStatus("not-found"));
                break;
            case PrRemoval.Outcome.Refused:
                Respond(context, 500, Json, StoryApi.ErrorJson("refused"));
                break;
            default:
                Respond(context, 500, Json, StoryApi.ErrorJson("remove-failed"));
                break;
        }
    }

    /// <summary>Exactly the media type <c>application/json</c>, case-insensitively, optionally followed by parameters (<c>; charset=utf-8</c>). Not <c>application/jsonx</c>.</summary>
    internal static bool IsJsonContentType(string? contentType)
    {
        if (contentType is null)
        {
            return false;
        }

        int semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        string mediaType = (semicolon < 0 ? contentType : contentType[..semicolon]).Trim();
        return string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase);
    }

    private bool TryPaths(string owner, string repo, string number, string file, out string storyFile, out string snapshot)
    {
        storyFile = Path.Combine(_storiesRoot, owner, repo, number, file);
        snapshot = Path.Combine(_rawRoot, owner, repo, number);
        return IsRealFile(storyFile, _storiesRoot) && IsRealDirectory(snapshot, _rawRoot);
    }

    private string StoriesJson()
    {
        var items = new JsonArray();
        foreach (string ownerDir in Safe(Directory.EnumerateDirectories(_storiesRoot)).Order(StringComparer.Ordinal))
        {
            foreach (string repoDir in Safe(Directory.EnumerateDirectories(ownerDir)).Order(StringComparer.Ordinal))
            {
                foreach (string numberDir in Safe(Directory.EnumerateDirectories(repoDir)).Order(StringComparer.Ordinal))
                {
                    string owner = Path.GetFileName(ownerDir);
                    string repo = Path.GetFileName(repoDir);
                    string number = Path.GetFileName(numberDir);
                    foreach (string file in Safe(Directory.EnumerateFiles(numberDir, "*.json")).Order(StringComparer.Ordinal))
                    {
                        string name = Path.GetFileName(file);
                        if (!SegmentPattern().IsMatch(owner) || !SegmentPattern().IsMatch(repo) || !NumberPattern().IsMatch(number)
                            || !FilePattern().IsMatch(name) || !IsRealFile(file, _storiesRoot) || !IsRealDirectory(Path.Combine(_rawRoot, owner, repo, number), _rawRoot)
                            || !ParsesAsStory(file))
                        {
                            continue;
                        }

                        items.Add(new JsonObject { ["id"] = $"{owner}/{repo}#{number}", ["owner"] = owner, ["repo"] = repo, ["number"] = int.Parse(number, System.Globalization.CultureInfo.InvariantCulture), ["file"] = name });
                    }
                }
            }
        }

        return new JsonObject { ["stories"] = items }.ToJsonString();
    }

    /// <summary>True when the file is a regular file within the size cap that parses as a PrStory. Spec, ops and other JSON in the folder do not.</summary>
    private static bool ParsesAsStory(string file)
    {
        try
        {
            byte[]? bytes = UserFile.TryRead(file, ValidateCommand.MaxDocumentBytes);
            if (bytes is null)
            {
                return false;
            }

            _ = PrToolJson.ReadPrStory(bytes);
            return true;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return false;
        }
    }

    private const int MaxBookmarkPrs = 200;

    /// <summary>GET /api/bookmarks: <c>{prs:[{id, owner, repo, number, title, bookmarks:[...]}]}</c> for every listed PR that has bookmarks, newest bookmark first.</summary>
    private string BookmarksOverviewJson()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var prs = new List<(string Newest, JsonObject Item)>();
        foreach (JsonNode? entry in JsonNode.Parse(StoriesJson())!["stories"]!.AsArray())
        {
            string owner = entry!["owner"]!.GetValue<string>();
            string repo = entry["repo"]!.GetValue<string>();
            int number = entry["number"]!.GetValue<int>();
            string id = entry["id"]!.GetValue<string>();
            if (!seen.Add(id))
            {
                continue;
            }

            List<Bookmark> list = _progress.LoadBookmarks(owner, repo, number.ToString(System.Globalization.CultureInfo.InvariantCulture)).Bookmarks;
            if (list.Count == 0)
            {
                continue;
            }

            string title = string.Empty;
            try
            {
                title = ShowCommand.Clean(ShowCommand.Read(AuthoringInput.OpenReader(_host, Path.Combine(_rawRoot, owner, repo, number.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Title);
            }
            catch (Exception ex) when (ex is AuthoringInputException or SnapshotException or IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException)
            {
                // The title is a convenience; the bookmarks still list.
            }

            prs.Add((list.Max(b => b.CreatedAt) ?? string.Empty, new JsonObject
            {
                ["id"] = id,
                ["owner"] = owner,
                ["repo"] = repo,
                ["number"] = number,
                ["title"] = title,
                ["bookmarks"] = StoryApi.BookmarksJson(list),
            }));
        }

        var array = new JsonArray([.. prs.OrderByDescending(p => p.Newest, StringComparer.Ordinal).ThenBy(p => p.Item["id"]!.GetValue<string>(), StringComparer.Ordinal).Take(MaxBookmarkPrs).Select(p => (JsonNode)p.Item)]);
        return new JsonObject { ["prs"] = array }.ToJsonString();
    }

    /// <summary>
    /// GET /api/comments/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;[?refresh=1]: the cached GitHub comments (never gh unless <c>refresh=1</c>, and then at most once per interval and pull request).
    /// 404 not-found for a pull request that is not fetched; 502 github-error, 503 gh-unavailable. See docs/design/github-comments.md.
    /// </summary>
    private void HandleCommentsGet(HttpListenerContext context, Match match, bool head)
    {
        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        string snapshot = Path.Combine(_rawRoot, owner, repo, number);
        if (!IsRealDirectory(snapshot, _rawRoot))
        {
            Respond(context, 404, Json, FileStatus("not-found"), head);
            return;
        }

        bool refresh = !head && context.Request.QueryString["refresh"] == "1";
        CommentsResult result = _comments.Get(owner, repo, number, refresh, () => IsRealDirectory(snapshot, _rawRoot));
        Respond(context, result.Status, Json, result.Json, head);
    }

    /// <summary>
    /// POST /api/comments/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/preview <c>{op,...}</c> answers <c>{nonce,target,summary,bodyHtmlSafe?,expires}</c>; POST .../op <c>{nonce,op,...}</c> performs it once.
    /// The body limit is larger than for other POSTs (a comment body is up to 65536 characters).
    /// </summary>
    private void HandleCommentsPost(HttpListenerContext context, Match match)
    {
        if (!TryReadPostBody(context, MaxCommentBodyBytes, out string body))
        {
            return;
        }

        JsonObject? request = null;
        try
        {
            request = JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            request = null;
        }

        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        string snapshot = Path.Combine(_rawRoot, owner, repo, number);
        if (request is null || number.TrimStart('0').Length == 0)
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
            return;
        }

        if (!IsRealDirectory(snapshot, _rawRoot))
        {
            Respond(context, 404, Json, FileStatus("not-found"));
            return;
        }

        bool present() => IsRealDirectory(snapshot, _rawRoot);
        CommentsResult result = match.Groups["sub"].Value == "/preview"
            ? _comments.Preview(owner, repo, number, request, present)
            : _comments.Execute(owner, repo, number, request, present);
        Respond(context, result.Status, Json, result.Json);
    }

    /// <summary>
    /// POST /api/bookmarks/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;: <c>{"op":"add","bookmark":{path,side,repo?,sha?,from,to,label,note?,story?}}</c> answers <c>{bookmark,total}</c>;
    /// <c>{"op":"update","id","label"?,"note"?}</c> answers <c>{bookmark}</c> (a null note clears it); <c>{"op":"remove","id"}</c> answers <c>{removed:true,total}</c>.
    /// A bookmark is a line range of a file that resolves as in <c>GET /api/file</c> (touched or cached), so it cannot point at nothing; <c>to</c> is clamped to the last
    /// line. 400 bad-request, 404 not-found (no snapshot, unknown id) or not-fetched, 409 limit-reached. See docs/design/bookmarks.md.
    /// </summary>
    private void HandleBookmarks(HttpListenerContext context, Match match)
    {
        if (!TryReadPostBody(context, MaxBodyBytes, out string body))
        {
            return;
        }

        JsonObject? request = null;
        try
        {
            request = JsonNode.Parse(body, documentOptions: new System.Text.Json.JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or ArgumentException)
        {
            request = null;
        }

        string? op = request?["op"] is JsonValue ov && ov.TryGetValue(out string? opText) ? opText : null;
        string? id = request?["id"] is JsonValue iv && iv.TryGetValue(out string? idText) ? idText : null;
        if (request is null || op is not ("add" or "update" or "remove")
            || request.Any(m => m.Key is not ("op" or "bookmark" or "id" or "label" or "note"))
            || (op == "add" && (request["bookmark"] is not JsonObject || request.Count != 2))
            || (op != "add" && (!Bookmarks.IsValidId(id) || request["bookmark"] is not null))
            || (op == "remove" && request.Count != 2)
            || (op == "update" && (request.Count < 3 || (request["label"] is not null && !Bookmarks.IsValidLabel(request["label"] is JsonValue lv && lv.TryGetValue(out string? l) ? l : null))
                || (request["note"] is not null && !Bookmarks.IsValidNote(request["note"] is JsonValue nv && nv.TryGetValue(out string? nt) ? nt : null))
                || (request["note"] is JsonValue nn && !nn.TryGetValue(out string? _))))
            || (op != "update" && (request["label"] is not null || request["note"] is not null)))
        {
            Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
            return;
        }

        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        string snapshot = Path.Combine(_rawRoot, owner, repo, number);
        if (!IsRealDirectory(snapshot, _rawRoot))
        {
            Respond(context, 404, Json, FileStatus("not-found"));
            return;
        }

        Bookmark? add = null;
        int total = 0;
        if (op == "add")
        {
            JsonObject fields = (JsonObject)request["bookmark"]!;
            if (fields["repo"] is JsonValue repoValue && repoValue.TryGetValue(out string? spelledRepo))
            {
                // GitHub ignores case; the stored key is lower case (as GET /api/file reports it).
                fields["repo"] = spelledRepo.ToLowerInvariant();
            }

            if (fields.Any(m => m.Key is not ("path" or "side" or "repo" or "sha" or "from" or "to" or "label" or "note" or "story"))
                || !Bookmarks.TryFields(fields, out Bookmark? parsed, requireId: false)
                || (parsed.Key.Repo is null) != (parsed.Key.Sha is null))
            {
                Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
                return;
            }

            RepositoryName? repository = null;
            if (parsed.Key.Repo is not null && !RepositoryName.TryParse(parsed.Key.Repo, out repository))
            {
                Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
                return;
            }

            FileResolution resolved = ResolveFile(snapshot, parsed.Key.Path, parsed.Key.Side, repository, parsed.Key.Sha);
            if (resolved.Failure is { } failure)
            {
                Respond(context, failure.Status, Json, FileStatus(failure.Name));
                return;
            }

            if (resolved.Content is null)
            {
                Respond(context, 404, Json, FileStatus("not-fetched", FileText.FetchCommand(snapshot, resolved.CommandRepo, resolved.CommandSha, parsed.Key.Path)));
                return;
            }

            if (LineRanges.Clamp(parsed.From, parsed.To, FileText.Of(resolved.Content).TotalLines) is not { } span)
            {
                Respond(context, 400, Json, StoryApi.ErrorJson("bad-request"));
                return;
            }

            var key = new RangeKey(parsed.Key.Path, resolved.FileRepo is null ? parsed.Key.Side : "head", resolved.FileRepo, resolved.FileSha);
            add = new Bookmark(Bookmarks.NewId(), key, span.From, span.To, parsed.Label, parsed.Note, parsed.Story, Bookmarks.Now(_host.Clock.GetUtcNow()));
        }

        JsonNode prRefNode;
        try
        {
            PrRef pr = AuthoringInput.OpenReader(_host, snapshot).PrRef;
            prRefNode = new JsonObject { ["owner"] = pr.Owner, ["repo"] = pr.Repo, ["number"] = pr.Number, ["baseSha"] = pr.BaseSha, ["headSha"] = pr.HeadSha };
        }
        catch (Exception ex) when (ex is AuthoringInputException or SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Respond(context, 500, Json, FileStatus("snapshot-error"));
            return;
        }

        string outcome = "ok";
        Bookmark? result = null;
        ReviewProgressStore.BookmarkState? saved = _progress.UpdateBookmarks(
            owner,
            repo,
            number,
            prRefNode,
            list =>
            {
                switch (op)
                {
                    case "add":
                        if (list.Count >= Bookmarks.MaxPerPr)
                        {
                            outcome = "limit-reached";
                            return false;
                        }

                        list.Add(add!);
                        result = add;
                        return true;
                    case "update":
                        int at = list.FindIndex(b => b.Id == id);
                        if (at < 0)
                        {
                            outcome = "unknown";
                            return false;
                        }

                        Bookmark current = list[at];
                        string label = request["label"] is JsonValue lv2 && lv2.TryGetValue(out string? l2) ? l2 : current.Label;
                        string? note = request.ContainsKey("note") ? (request["note"] is JsonValue nv2 && nv2.TryGetValue(out string? n2) ? n2 : null) : current.Note;
                        result = current with { Label = label, Note = note };
                        list[at] = result;
                        return true;
                    default:
                        if (list.RemoveAll(b => b.Id == id) == 0)
                        {
                            outcome = "unknown";
                            return false;
                        }

                        return true;
                }
            },
            _host.Clock.GetUtcNow(),
            () => IsRealDirectory(snapshot, _rawRoot));
        total = saved?.Bookmarks.Count ?? 0;
        if (saved is null || outcome == "unknown")
        {
            Respond(context, 404, Json, FileStatus("not-found"));
            return;
        }

        if (outcome == "limit-reached")
        {
            Respond(context, 409, Json, StoryApi.ErrorJson("limit-reached"));
            return;
        }

        JsonObject answer = op switch
        {
            "add" => new JsonObject { ["bookmark"] = StoryApi.BookmarksJson([result!])[0]!.DeepClone(), ["total"] = total },
            "update" => new JsonObject { ["bookmark"] = StoryApi.BookmarksJson([result!])[0]!.DeepClone() },
            _ => new JsonObject { ["removed"] = true, ["total"] = total },
        };
        Respond(context, 200, Json, answer.ToJsonString());
    }

    private const int MaxFileLines = 5000;

    private sealed record Refusal(int Status, string Name);

    /// <summary>What <see cref="ResolveFile"/> found. <see cref="FileRepo"/>/<see cref="FileSha"/> are set for a cached context file only; the command fields say what would fetch a missing file.</summary>
    private sealed record FileResolution(byte[]? Content, string? FileRepo, string? FileSha, string? CommandRepo, string? CommandSha, Refusal? Failure);

    /// <summary>
    /// The one file-resolution rule for the file route and the range route: a touched file of the author-visible partition, or a cached
    /// context file (the PR repo at its head SHA, or another repository at a given SHA). Never eval-only, never fetches.
    /// </summary>
    private FileResolution ResolveFile(string snapshot, string path, string side, RepositoryName? repository, string? sha)
    {
        byte[]? content = null;
        string? fileRepo = null;
        string? fileSha = null;
        string? commandRepo = null;
        string? commandSha = null;
        try
        {
            IAuthorVisibleSnapshotReader reader = AuthoringInput.OpenReader(_host, snapshot);
            PrRef prRef = reader.PrRef;
            bool prRepo = repository is null || (string.Equals(repository.Owner, prRef.Owner, StringComparison.OrdinalIgnoreCase) && string.Equals(repository.Repo, prRef.Repo, StringComparison.OrdinalIgnoreCase));
            bool defaultMode = prRepo && (sha is null || string.Equals(sha, prRef.HeadSha, StringComparison.Ordinal));
            if (defaultMode)
            {
                if (RepoPath.IsValid(path))
                {
                    content = reader.TryReadFile(side == "base" ? Side.Base : Side.Head, path);
                }

                if (content is null && side == "head" && ContextPath.Check(path) is null)
                {
                    content = ReadContext(snapshot, prRef.Owner, prRef.Repo, prRef.HeadSha, path);
                    if (content is not null)
                    {
                        fileRepo = $"{prRef.Owner.ToLowerInvariant()}/{prRef.Repo.ToLowerInvariant()}";
                        fileSha = prRef.HeadSha;
                    }
                }
            }
            else
            {
                if (side == "base" || sha is null)
                {
                    return new FileResolution(null, null, null, null, null, new Refusal(400, "bad-request"));
                }

                commandRepo = $"{repository!.Owner}/{repository.Repo}";
                commandSha = sha;
                if (ContextPath.Check(path) is null)
                {
                    content = ReadContext(snapshot, repository.Owner, repository.Repo, sha, path);
                    if (content is not null)
                    {
                        fileRepo = $"{repository.Owner.ToLowerInvariant()}/{repository.Repo.ToLowerInvariant()}";
                        fileSha = sha;
                    }
                }
            }
        }
        catch (CacheException)
        {
            return new FileResolution(null, null, null, null, null, new Refusal(500, "cache-error"));
        }
        catch (Exception ex) when (ex is AuthoringInputException or SnapshotException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new FileResolution(null, null, null, null, null, new Refusal(500, "snapshot-error"));
        }

        return new FileResolution(content, fileRepo, fileSha, commandRepo, commandSha, null);
    }

    /// <summary>
    /// GET /api/file/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;?path=&lt;p&gt;&amp;side=head|base[&amp;repo=&lt;o/r&gt;&amp;sha=&lt;sha&gt;][&amp;from=&lt;a&gt;&amp;to=&lt;b&gt;]: the text of a file the PR touched
    /// (author-visible partition) or of a cached context file, as sanitised numbered lines. Same resolution as <c>prtool files show</c>:
    /// never eval-only, never fetches. 404 <c>not-fetched</c> carries the command that would make the file available;
    /// 400 <c>bad-request</c>; 500 <c>cache-error</c> (a tampered cache) carries no content. File content is never logged.
    /// </summary>
    private void HandleFile(HttpListenerContext context, Match match, bool head)
    {
        string owner = match.Groups["o"].Value;
        string repoSegment = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        System.Collections.Specialized.NameValueCollection query = context.Request.QueryString;
        string[] known = ["path", "side", "repo", "sha", "from", "to"];
        if (query.AllKeys.Any(k => k is null || !known.Contains(k, StringComparer.Ordinal)) || known.Any(k => (query.GetValues(k)?.Length ?? 0) > 1))
        {
            Respond(context, 400, Json, FileStatus("bad-request"), head);
            return;
        }

        string? path = query["path"];
        string side = query["side"] ?? "head";
        string? repoArgument = query["repo"];
        string? sha = query["sha"];
        int from = 1;
        int? to = null;
        RepositoryName? repository = null;
        if (path is null || path.Length is 0 or > 400 || side is not ("head" or "base")
            || (sha is not null && (repoArgument is null || !FilesCommand.FullShaPattern().IsMatch(sha)))
            || (repoArgument is not null && !RepositoryName.TryParse(repoArgument, out repository))
            || (!RepoPath.IsValid(path) && ContextPath.Check(path) is not null)
            || !TryWindow(query["from"], query["to"], ref from, ref to))
        {
            Respond(context, 400, Json, FileStatus("bad-request"), head);
            return;
        }

        string snapshot = Path.Combine(_rawRoot, owner, repoSegment, number);
        if (!IsRealDirectory(snapshot, _rawRoot))
        {
            Respond(context, 404, Json, FileStatus("not-found"), head);
            return;
        }

        FileResolution resolved = ResolveFile(snapshot, path, side, repository, sha);
        if (resolved.Failure is { } failure)
        {
            Respond(context, failure.Status, Json, FileStatus(failure.Name), head);
            return;
        }

        byte[]? content = resolved.Content;
        string? fileRepo = resolved.FileRepo;
        string? fileSha = resolved.FileSha;
        string? commandRepo = resolved.CommandRepo;
        string? commandSha = resolved.CommandSha;

        if (content is null)
        {
            Respond(context, 404, Json, FileStatus("not-fetched", FileText.FetchCommand(snapshot, commandRepo, commandSha, path)), head);
            return;
        }

        var file = FileText.Of(content);
        int total = file.TotalLines;
        if (total > 0 && from > total)
        {
            Respond(context, 400, Json, FileStatus("bad-request"), head);
            return;
        }

        int wanted = Math.Min(to ?? int.MaxValue, total);
        int last = total == 0 ? 0 : (int)Math.Min(wanted, (long)from + MaxFileLines - 1);
        int first = total == 0 ? 1 : from;
        var lines = new JsonArray();
        for (int n = first; n <= last; n++)
        {
            lines.Add(new JsonObject { ["n"] = n, ["text"] = file.Line(n) });
        }

        var result = new JsonObject
        {
            ["path"] = ShowCommand.Clean(path),
            ["side"] = fileRepo is null ? side : "head",
            ["repo"] = fileRepo,
            ["sha"] = fileSha,
            ["totalLines"] = total,
            ["from"] = first,
            ["to"] = last,
            ["truncated"] = last < wanted,
            ["lines"] = lines,
        };
        Respond(context, 200, Json, result.ToJsonString(), head);
    }

    /// <summary>A failure of the context cache (tampered index or file, link, size or hash mismatch).</summary>
    private sealed class CacheException : Exception
    {
        public CacheException()
        {
        }

        public CacheException(string message)
            : base(message)
        {
        }

        public CacheException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    private static byte[]? ReadContext(string snapshot, string owner, string repo, string sha, string path)
    {
        try
        {
            return ContextFiles.Open(snapshot).TryRead(owner, repo, sha, path);
        }
        catch (Exception ex) when (ex is SnapshotException or IOException or UnauthorizedAccessException)
        {
            throw new CacheException("context cache refused", ex);
        }
    }

    private static bool TryWindow(string? fromText, string? toText, ref int from, ref int? to)
    {
        if (fromText is not null)
        {
            if (!LineNumberPattern().IsMatch(fromText))
            {
                return false;
            }

            from = int.Parse(fromText, System.Globalization.CultureInfo.InvariantCulture);
        }

        if (toText is not null)
        {
            if (!LineNumberPattern().IsMatch(toText))
            {
                return false;
            }

            to = int.Parse(toText, System.Globalization.CultureInfo.InvariantCulture);
        }

        return to is null || to >= from;
    }

    private static string FileStatus(string status, string? command = null)
    {
        var o = new JsonObject { ["status"] = status };
        if (command is not null)
        {
            o["command"] = command;
        }

        return o.ToJsonString();
    }

    private static void Respond(HttpListenerContext context, int status, string contentType, string body, bool head = false, string? policy = null) =>
        RespondBytes(context, status, contentType, Encoding.UTF8.GetBytes(body), head, policy);

    private static void RespondBytes(HttpListenerContext context, int status, string contentType, byte[] bytes, bool head, string? policy)
    {
        try
        {
            HttpListenerResponse response = context.Response;
            response.StatusCode = status;
            response.ContentType = contentType;
            Seal(response, policy ?? LockedPolicy);
            response.ContentLength64 = bytes.Length;
            if (!head)
            {
                response.OutputStream.Write(bytes);
            }

            response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException)
        {
            // The client went away.
        }
    }

    private static void Seal(HttpListenerResponse response, string policy)
    {
        response.Headers["Content-Security-Policy"] = policy + FramePolicy;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        // same-origin, not no-referrer: with no-referrer browsers send "Origin: null" on same-origin posts, which the review POST refuses.
        response.Headers["Referrer-Policy"] = "same-origin";
        response.Headers["Cache-Control"] = "no-store";
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
    }

    private bool TokenMatches(string offered)
    {
        byte[] expected = Encoding.ASCII.GetBytes(Base64Url(_token));
        byte[] given = Encoding.UTF8.GetBytes(offered);
        return given.Length == expected.Length && CryptographicOperations.FixedTimeEquals(given, expected);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try
        {
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        finally
        {
            probe.Stop();
        }
    }

    private static IEnumerable<string> Safe(IEnumerable<string> entries)
    {
        try
        {
            return [.. entries];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>A regular file below <paramref name="root"/>, with no symbolic link at the file or any directory between.</summary>
    private static bool IsRealFile(string path, string root) => File.Exists(path) && NoLinks(path, root, isFile: true);

    private static bool IsRealDirectory(string path, string root) => Directory.Exists(path) && NoLinks(path, root, isFile: false);

    private static bool NoLinks(string path, string root, bool isFile)
    {
        string full = Path.GetFullPath(path);
        string fullRoot = Path.GetFullPath(root).TrimEnd('/');
        if (!full.StartsWith(fullRoot + "/", StringComparison.Ordinal))
        {
            return false;
        }

        if (isFile && new FileInfo(full).LinkTarget is not null)
        {
            return false;
        }

        for (DirectoryInfo? dir = isFile ? new FileInfo(full).Directory : new DirectoryInfo(full);
            dir is not null && dir.FullName.TrimEnd('/').Length >= fullRoot.Length;
            dir = dir.Parent)
        {
            if (dir.LinkTarget is not null)
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(@"^/api/story/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$")]
    private static partial Regex ApiStoryPath();

    [GeneratedRegex(@"^/api/comments/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})(?<sub>/preview|/op)?$")]
    private static partial Regex ApiCommentsPath();

    [GeneratedRegex(@"^/api/bookmarks/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})$")]
    private static partial Regex ApiBookmarksPath();

    [GeneratedRegex(@"^/api/pr/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/remove$")]
    private static partial Regex ApiPrRemovePath();

    [GeneratedRegex(@"^/api/review/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/ranges$")]
    private static partial Regex ApiRangesPath();

    [GeneratedRegex(@"^/api/review/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$")]
    private static partial Regex ApiReviewPath();

    /// <summary>The app's own route; the app reads the same path to know which story to ask the API for.</summary>
    [GeneratedRegex(@"^/s/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[0-9]{1,9}/[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json$")]
    private static partial Regex StoryPagePath();

    [GeneratedRegex(@"^/api/file/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})$")]
    private static partial Regex ApiFilePath();

    /// <summary>A rabbit-hole stop: the story route plus <c>/h/&lt;tour&gt;/&lt;step&gt;</c>.</summary>
    [GeneratedRegex(@"^/s/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[0-9]{1,9}/[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json/h/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[0-9]{1,5}$")]
    private static partial Regex TrailPagePath();

    /// <summary>A code view; the file and lines are in the query, which the app reads.</summary>
    [GeneratedRegex(@"^/f/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[0-9]{1,9}/[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json$")]
    private static partial Regex FilePagePath();

    [GeneratedRegex(@"^[1-9][0-9]{0,8}$")]
    private static partial Regex LineNumberPattern();

    [GeneratedRegex(@"^/assets/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,120})$")]
    private static partial Regex AssetPath();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,80}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$")]
    private static partial Regex SegmentPattern();

    [GeneratedRegex(@"^[0-9]{1,9}$")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json$")]
    private static partial Regex FilePattern();
}
