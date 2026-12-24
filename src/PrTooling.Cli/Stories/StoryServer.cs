using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace PrTooling.Cli.Stories;

/// <summary>
/// A read-only, loopback-only HTTP server for the story pages (<c>prtool serve</c>). It exists so a reviewer
/// can open a story in a browser without a hosted site: the page is rendered on each request from the local
/// stories and the local author-visible snapshot, and nothing leaves the machine.
/// <list type="bullet">
/// <item>Binds <c>127.0.0.1</c> only. The Host header must be exactly <c>127.0.0.1:&lt;port&gt;</c> (a DNS-rebinding
/// page can send any other); a cross-site <c>Sec-Fetch-Site</c> or a foreign <c>Origin</c> is refused.</item>
/// <item>A per-run random token. Visiting <c>/?t=&lt;token&gt;</c> sets an HttpOnly, SameSite=Strict cookie and
/// redirects; every other request needs that cookie (constant-time compare).</item>
/// <item>GET and HEAD only. Paths are a fixed grammar: <c>/</c> and <c>/s/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;/&lt;file&gt;.json</c>,
/// every segment matched against a strict pattern, so there is no traversal. Directories and files that are
/// symbolic links are refused.</item>
/// <item>Only the author-visible partition is read, through <see cref="StoryRenderCommand.Build"/>, and only a
/// story that validates is shown. Responses carry a Content-Security-Policy that forbids script and every
/// network load, no-store caching, a same-origin referrer policy (no referrer reaches other sites), nosniff and no framing.</item>
/// </list>
/// Requests are handled one at a time. Pure local state: no writes at all in this version.
/// </summary>
internal sealed partial class StoryServer : IDisposable
{
    private const string FramePolicy = "; frame-ancestors 'none'";
    private const int MaxFormBytes = 8192;
    private const string CookieName = "prtool";

    private readonly CliHost _host;
    private readonly string _storiesRoot;
    private readonly string _rawRoot;
    private readonly ReviewProgressStore _progress;
    private readonly byte[] _token;
    private readonly HttpListener _listener = new();
    private CancellationTokenSource? _stop;
    private Task? _loop;

    public StoryServer(CliHost host, string storiesRoot, string rawRoot, string reviewsRoot, int port)
    {
        _host = host;
        _storiesRoot = storiesRoot;
        _rawRoot = rawRoot;
        _progress = new ReviewProgressStore(reviewsRoot);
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
                TryRespond(context, 500, "text/plain; charset=utf-8", "internal error: " + ex.GetType().Name);
            }
        }
    }

    private void Handle(HttpListenerContext context)
    {
        HttpListenerRequest request = context.Request;

        if (!string.Equals(request.Headers["Host"], $"127.0.0.1:{Port}", StringComparison.Ordinal))
        {
            TryRespond(context, 400, "text/plain; charset=utf-8", "bad host");
            return;
        }

        string? site = request.Headers["Sec-Fetch-Site"];
        string? origin = request.Headers["Origin"];
        if ((site is not null && site is not ("none" or "same-origin"))
            || (origin is not null && !string.Equals(origin, $"http://127.0.0.1:{Port}", StringComparison.Ordinal)))
        {
            TryRespond(context, 403, "text/plain; charset=utf-8", "forbidden");
            return;
        }

        string path = request.Url?.AbsolutePath ?? "/";
        Match review = ReviewPath().Match(path);
        bool isPost = request.HttpMethod == "POST";
        if (!(request.HttpMethod is "GET" or "HEAD") && !(isPost && review.Success))
        {
            context.Response.AddHeader("Allow", "GET, HEAD");
            TryRespond(context, 405, "text/plain; charset=utf-8", "method not allowed");
            return;
        }

        string? offered = request.QueryString["t"];
        if (path == "/" && offered is not null)
        {
            if (!TokenMatches(offered))
            {
                TryRespond(context, 403, "text/plain; charset=utf-8", "forbidden");
                return;
            }

            context.Response.AppendHeader("Set-Cookie", $"{CookieName}={Base64Url(_token)}; Path=/; HttpOnly; SameSite=Strict");
            context.Response.Redirect("/");
            context.Response.StatusCode = 302;
            Seal(context.Response);
            context.Response.Close();
            return;
        }

        Cookie? cookie = request.Cookies[CookieName];
        if (cookie is null || !TokenMatches(cookie.Value))
        {
            TryRespond(context, 403, "text/plain; charset=utf-8", "forbidden: open the URL that prtool serve printed");
            return;
        }

        if (isPost)
        {
            HandleReview(context, review);
            return;
        }

        if (path == "/")
        {
            TryRespond(context, 200, "text/html; charset=utf-8", IndexPage(), head: request.HttpMethod == "HEAD");
            return;
        }

        Match story = StoryPath().Match(path);
        if (!story.Success)
        {
            TryRespond(context, 404, "text/plain; charset=utf-8", "not found");
            return;
        }

        string owner = story.Groups["o"].Value;
        string repo = story.Groups["r"].Value;
        string number = story.Groups["n"].Value;
        string file = story.Groups["f"].Value;
        string storyFile = Path.Combine(_storiesRoot, owner, repo, number, file);
        string snapshot = Path.Combine(_rawRoot, owner, repo, number);
        if (!IsRealFile(storyFile, _storiesRoot) || !IsRealDirectory(snapshot, _rawRoot))
        {
            TryRespond(context, 404, "text/plain; charset=utf-8", "not found");
            return;
        }

        StoryRenderCommand.Loaded loaded = StoryRenderCommand.Load(_host, storyFile, snapshot, $"fixtures/raw/{owner}/{repo}/{number}");
        bool head = request.HttpMethod == "HEAD";
        if (loaded.Value is { } prepared)
        {
            string view = request.QueryString["view"] is "files" or "cat" ? request.QueryString["view"]! : "story";
            bool hide = request.QueryString["hide"] == "1";
            var scopes = new ReviewScopes(prepared.Story, prepared.Units);
            ReviewProgressStore.State state = _progress.Load(owner, repo, number, prepared.Fingerprint, scopes.Contains);
            var page = new StoryHtml.ReviewPage(owner, repo, number, file, state.Reviewed, view, hide, state.Stale);
            string html = StoryHtml.Build(prepared.Story, prepared.Units, prepared.Lines, prepared.Title, prepared.Body, prepared.Commits, page);
            TryRespond(context, 200, "text/html; charset=utf-8", html, head, StoryHtml.Policy(interactive: true));
            return;
        }

        var outcome = new StoryRenderCommand.Outcome(null, loaded.Violations, loaded.Error);
        TryRespond(context, loaded.Error is null ? 422 : 500, "text/html; charset=utf-8", ProblemPage(owner, repo, number, file, outcome), head);
    }

    /// <summary>
    /// POST /review/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/&lt;file&gt;: marks or unmarks units as reviewed. Same-origin form posts only: the cookie
    /// is SameSite=Strict, the Origin header must be present and ours, the body is a small urlencoded form, and
    /// every field is matched against a fixed set or pattern. The scope is resolved here from the validated
    /// story, never from ids the client sends. Answers 303 back to the page.
    /// </summary>
    private void HandleReview(HttpListenerContext context, Match match)
    {
        HttpListenerRequest request = context.Request;
        string? site = request.Headers["Sec-Fetch-Site"];
        if (request.Headers["Origin"] is null || (site is not null && site != "same-origin"))
        {
            TryRespond(context, 403, "text/plain; charset=utf-8", "forbidden");
            return;
        }

        if (!(request.ContentType ?? string.Empty).StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            TryRespond(context, 415, "text/plain; charset=utf-8", "unsupported media type");
            return;
        }

        if (request.ContentLength64 is < 0 or > MaxFormBytes)
        {
            TryRespond(context, 413, "text/plain; charset=utf-8", "bad request size");
            return;
        }

        string body;
        using (var reader = new StreamReader(request.InputStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true))
        {
            body = reader.ReadToEnd();
        }

        System.Collections.Specialized.NameValueCollection form = HttpUtility.ParseQueryString(body);
        string scope = form["scope"] ?? string.Empty;
        string key = form["key"] ?? string.Empty;
        string to = form["to"] ?? string.Empty;
        string view = form["view"] ?? "story";
        string hide = form["hide"] ?? "0";
        string at = form["at"] ?? string.Empty;
        if (scope is not ("hunk" or "file" or "group" or "class" or "all") || !KeyPattern().IsMatch(key)
            || to is not ("0" or "1") || view is not ("story" or "files" or "cat") || hide is not ("0" or "1") || !AnchorPattern().IsMatch(at))
        {
            TryRespond(context, 400, "text/plain; charset=utf-8", "bad request");
            return;
        }

        string owner = match.Groups["o"].Value;
        string repo = match.Groups["r"].Value;
        string number = match.Groups["n"].Value;
        string file = match.Groups["f"].Value;
        string storyFile = Path.Combine(_storiesRoot, owner, repo, number, file);
        string snapshot = Path.Combine(_rawRoot, owner, repo, number);
        if (!IsRealFile(storyFile, _storiesRoot) || !IsRealDirectory(snapshot, _rawRoot))
        {
            TryRespond(context, 404, "text/plain; charset=utf-8", "not found");
            return;
        }

        StoryRenderCommand.Loaded loaded = StoryRenderCommand.Load(_host, storyFile, snapshot, $"fixtures/raw/{owner}/{repo}/{number}");
        if (loaded.Value is not { } prepared)
        {
            TryRespond(context, 422, "text/plain; charset=utf-8", "the story does not validate; nothing was saved");
            return;
        }

        var scopes = new ReviewScopes(prepared.Story, prepared.Units);
        IReadOnlyList<string>? ids = scopes.Resolve(scope, key);
        if (ids is null)
        {
            TryRespond(context, 400, "text/plain; charset=utf-8", "unknown scope");
            return;
        }

        ReviewProgressStore.State state = _progress.Load(owner, repo, number, prepared.Fingerprint, scopes.Contains);
        HashSet<string> reviewed = state.Reviewed;
        if (to == "1")
        {
            reviewed.UnionWith(ids);
        }
        else
        {
            reviewed.ExceptWith(ids);
        }

        _progress.Save(owner, repo, number, prepared.Story["prRef"]!, prepared.Fingerprint, reviewed, _host.Clock.GetUtcNow());

        string location = $"/s/{owner}/{repo}/{number}/{file}?view={view}&hide={hide}" + (at.Length > 0 ? "#" + at : string.Empty);
        context.Response.StatusCode = 303;
        context.Response.Headers["Location"] = location;
        Seal(context.Response, StoryHtml.Policy(interactive: false));
        context.Response.ContentLength64 = 0;
        context.Response.Close();
    }

    private string IndexPage()
    {
        var items = new StringBuilder();
        int count = 0;
        foreach (string ownerDir in Safe(Directory.EnumerateDirectories(_storiesRoot)))
        {
            foreach (string repoDir in Safe(Directory.EnumerateDirectories(ownerDir)))
            {
                foreach (string numberDir in Safe(Directory.EnumerateDirectories(repoDir)))
                {
                    string owner = Path.GetFileName(ownerDir);
                    string repo = Path.GetFileName(repoDir);
                    string number = Path.GetFileName(numberDir);
                    foreach (string file in Safe(Directory.EnumerateFiles(numberDir, "*.json")).Order(StringComparer.Ordinal))
                    {
                        string name = Path.GetFileName(file);
                        if (!SegmentPattern().IsMatch(owner) || !SegmentPattern().IsMatch(repo) || !NumberPattern().IsMatch(number)
                            || !FilePattern().IsMatch(name) || !IsRealFile(file, _storiesRoot) || !IsRealDirectory(Path.Combine(_rawRoot, owner, repo, number), _rawRoot))
                        {
                            continue;
                        }

                        count++;
                        items.Append("<li><a href=\"/s/").Append(StoryHtml.Esc(owner)).Append('/').Append(StoryHtml.Esc(repo)).Append('/').Append(StoryHtml.Esc(number)).Append('/').Append(StoryHtml.Esc(name)).Append("\">")
                            .Append(StoryHtml.Esc($"{owner}/{repo}#{number}")).Append("</a> <span class=\"f\">").Append(StoryHtml.Esc(name)).Append("</span></li>");
                    }
                }
            }
        }

        string body = count == 0
            ? "<p>No stories yet. Write one with the retro-author, then reload. Stories live in <code>stories/&lt;owner&gt;/&lt;repo&gt;/&lt;n&gt;/</code>, and each needs its fetched snapshot.</p>"
            : "<ul>" + items + "</ul>";
        return Shell("prtool stories", "<h1>Stories</h1>" + body + "<p class=\"f\">Local only. Pages hold source code from the snapshots.</p>");
    }

    private static string ProblemPage(string owner, string repo, string number, string file, StoryRenderCommand.Outcome outcome)
    {
        var sb = new StringBuilder();
        sb.Append("<h1>").Append(StoryHtml.Esc($"{owner}/{repo}#{number}")).Append("</h1><p><code>").Append(StoryHtml.Esc(file)).Append("</code> was not rendered.</p>");
        if (outcome.Error is not null)
        {
            sb.Append("<p>").Append(StoryHtml.Esc(outcome.Error)).Append("</p>");
        }
        else
        {
            sb.Append("<p>The story does not validate against the snapshot:</p><pre>");
            foreach (string violation in outcome.Violations.Take(200))
            {
                sb.Append(StoryHtml.Esc(violation)).Append('\n');
            }

            sb.Append("</pre>");
        }

        sb.Append("<p><a href=\"/\">All stories</a></p>");
        return Shell("not rendered", sb.ToString());
    }

    private static string Shell(string title, string body) =>
        "<!doctype html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
        + $"<meta http-equiv=\"Content-Security-Policy\" content=\"{StoryHtml.Policy(interactive: false)}\"><title>{StoryHtml.Esc(title)}</title>"
        + "<style>:root{color-scheme:light dark}body{font:14px/1.5 system-ui,sans-serif;max-width:760px;margin:32px auto;padding:0 16px}li{margin:6px 0}.f{color:#656d76;font-size:12px}pre{overflow:auto}a{color:#0969da}</style></head><body>"
        + body + "</body></html>\n";

    private static void TryRespond(HttpListenerContext context, int status, string contentType, string body, bool head = false, string? policy = null)
    {
        try
        {
            HttpListenerResponse response = context.Response;
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            response.StatusCode = status;
            response.ContentType = contentType;
            Seal(response, policy ?? StoryHtml.Policy(interactive: false));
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

    private static void Seal(HttpListenerResponse response, string? policy = null)
    {
        response.Headers["Content-Security-Policy"] = (policy ?? StoryHtml.Policy(interactive: false)) + FramePolicy;
        response.Headers["X-Content-Type-Options"] = "nosniff";
        // same-origin, not no-referrer: with no-referrer browsers send "Origin: null" on form posts, which the review POST (rightly) refuses.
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

    [GeneratedRegex(@"^/s/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$")]
    private static partial Regex StoryPath();

    [GeneratedRegex(@"^/review/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$")]
    private static partial Regex ReviewPath();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,80}$")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_-]{0,40}$")]
    private static partial Regex AnchorPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$")]
    private static partial Regex SegmentPattern();

    [GeneratedRegex(@"^[0-9]{1,9}$")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json$")]
    private static partial Regex FilePattern();
}
