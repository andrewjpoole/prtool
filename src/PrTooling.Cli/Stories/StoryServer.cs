using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PrTooling.Cli.Authoring;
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
/// <c>index.html</c> for <c>/</c> and <c>/s/...</c>. Directories and files that are links are refused.</item>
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
    private const int MaxEditBodyBytes = 64 * 1024;
    private const int MaxEditableNameLength = 100;
    private const int MaxEditFiles = 200;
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
    private readonly string _rawRoot;
    private readonly string _webRoot;
    private readonly ReviewProgressStore _progress;
    private readonly byte[] _token;
    private readonly HttpListener _listener = new();
    private CancellationTokenSource? _stop;
    private Task? _loop;

    public StoryServer(CliHost host, string storiesRoot, string rawRoot, string reviewsRoot, string webRoot, int port)
    {
        _host = host;
        _storiesRoot = storiesRoot;
        _rawRoot = rawRoot;
        _webRoot = webRoot;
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
        Match editRoute = ApiEditPath().Match(path);
        Match previewRoute = ApiEditPreviewPath().Match(path);
        bool isPost = request.HttpMethod == "POST";
        if (!(request.HttpMethod is "GET" or "HEAD") && !(isPost && (reviewRoute.Success || editRoute.Success || previewRoute.Success)))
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
        if (isPost)
        {
            if (editRoute.Success || previewRoute.Success)
            {
                if (OperatingSystem.IsWindows())
                {
                    Respond(context, 501, Json, StoryApi.ErrorJson("unsupported"));
                }
                else
                {
                    HandleEdit(context, editRoute.Success ? editRoute : previewRoute, preview: previewRoute.Success);
                }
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

        Match apiStory = ApiStoryPath().Match(path);
        if (apiStory.Success)
        {
            HandleStory(context, apiStory, head);
            return;
        }

        Match asset = AssetPath().Match(path);
        if (asset.Success)
        {
            HandleAsset(context, asset.Groups["f"].Value, head);
            return;
        }

        if (path == "/" || StoryPagePath().IsMatch(path))
        {
            HandleApp(context, head);
            return;
        }

        Respond(context, 404, Text, "not found");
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
        Respond(context, 200, Json, StoryApi.StoryJson(prepared, state.Reviewed, state.Stale), head);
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
            if (JsonNode.Parse(body) is JsonObject fields)
            {
                scope = fields["scope"] is JsonValue s && s.TryGetValue(out string? sv) ? sv : string.Empty;
                key = fields["key"] is JsonValue k && k.TryGetValue(out string? kv) ? kv : string.Empty;
                toGiven = fields["to"] is JsonValue t && t.TryGetValue(out to);
            }
        }
        catch (System.Text.Json.JsonException)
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

        ReviewProgressStore.State state = _progress.Load(owner, repo, number, prepared.Fingerprint, scopes.Contains);
        HashSet<string> reviewed = state.Reviewed;
        if (to)
        {
            reviewed.UnionWith(ids);
        }
        else
        {
            reviewed.ExceptWith(ids);
        }

        _progress.Save(owner, repo, number, prepared.Story["prRef"]!, prepared.Fingerprint, reviewed, _host.Clock.GetUtcNow());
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

        if (!(request.ContentType ?? string.Empty).StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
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
    /// POST /api/edit/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/&lt;file&gt;, body <c>{"ops":[...]}</c> (see <see cref="PrTooling.Core.Editing.StoryEditor"/>): applies group
    /// edits to a copy, validates the result against the snapshot and writes a NEW story file next to the input
    /// (<c>&lt;name&gt;.edit-N.json</c>); the input is never changed. Answers <c>{"file":"&lt;new name&gt;"}</c>, or 422 with the reason.
    /// With <paramref name="preview"/> (POST /api/edit-preview/...) nothing is written and the answer is the edited story in the
    /// shape of GET /api/story, so the viewer can show the result of a draft before it is applied.
    /// </summary>
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private void HandleEdit(HttpListenerContext context, Match match, bool preview)
    {
        if (!TryReadPostBody(context, MaxEditBodyBytes, out string body))
        {
            return;
        }

        JsonNode? operations;
        try
        {
            if (JsonNode.Parse(body) is not JsonObject fields || fields.Count != 1 || fields["ops"] is not JsonArray array)
            {
                throw new System.Text.Json.JsonException("shape");
            }

            operations = array;
        }
        catch (System.Text.Json.JsonException)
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

        string directory = Path.GetDirectoryName(storyFile)!;
        if (!preview && (file.Length > MaxEditableNameLength || Directory.EnumerateFiles(directory, "*.edit-*.json").Count() >= MaxEditFiles))
        {
            Respond(context, 422, Json, StoryApi.ErrorJson("refused", message: "this story's name is too long to edit, or it already has too many edited copies"));
            return;
        }

        StoryEditCommand.Outcome outcome;
        try
        {
            outcome = StoryEditCommand.Execute(_host, storyFile, snapshot, operations, outPath: null, dryRun: preview);
        }
        catch (Exception ex) when (ex is AuthoringInputException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or SnapshotException)
        {
            Respond(context, 422, Json, StoryApi.ErrorJson("refused", message: "the story could not be edited"));
            return;
        }

        if (outcome.Error is not null)
        {
            Respond(context, 422, Json, StoryApi.ErrorJson("refused", outcome.Violations, outcome.Error));
            return;
        }

        if (preview)
        {
            StoryRenderCommand.Loaded edited = StoryRenderCommand.LoadBytes(_host, outcome.Bytes!, snapshot, $"fixtures/raw/{owner}/{repo}/{number}");
            if (edited.Value is not { } prepared)
            {
                Respond(context, 422, Json, StoryApi.ErrorJson("refused", message: "the edited story could not be shown"));
                return;
            }

            var scopes = new ReviewScopes(prepared.Story, prepared.Units);
            ReviewProgressStore.State state = _progress.Load(owner, repo, number, prepared.Fingerprint, scopes.Contains);
            Respond(context, 200, Json, StoryApi.StoryJson(prepared, state.Reviewed, state.Stale));
            return;
        }

        Respond(context, 200, Json, new JsonObject { ["file"] = Path.GetFileName(outcome.Target), ["note"] = outcome.Note }.ToJsonString());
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
                            || !FilePattern().IsMatch(name) || !IsRealFile(file, _storiesRoot) || !IsRealDirectory(Path.Combine(_rawRoot, owner, repo, number), _rawRoot))
                        {
                            continue;
                        }

                        items.Add(new JsonObject { ["owner"] = owner, ["repo"] = repo, ["number"] = int.Parse(number, System.Globalization.CultureInfo.InvariantCulture), ["file"] = name });
                    }
                }
            }
        }

        return new JsonObject { ["stories"] = items }.ToJsonString();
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

    [GeneratedRegex(@"^/api/edit/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$")]
    private static partial Regex ApiEditPath();

    [GeneratedRegex(@"^/api/edit-preview/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$")]
    private static partial Regex ApiEditPreviewPath();

    [GeneratedRegex(@"^/api/review/(?<o>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<r>[A-Za-z0-9][A-Za-z0-9._-]{0,99})/(?<n>[0-9]{1,9})/(?<f>[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json)$")]
    private static partial Regex ApiReviewPath();

    /// <summary>The app's own route; the app reads the same path to know which story to ask the API for.</summary>
    [GeneratedRegex(@"^/s/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[A-Za-z0-9][A-Za-z0-9._-]{0,99}/[0-9]{1,9}/[A-Za-z0-9][A-Za-z0-9._-]{0,127}\.json$")]
    private static partial Regex StoryPagePath();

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
