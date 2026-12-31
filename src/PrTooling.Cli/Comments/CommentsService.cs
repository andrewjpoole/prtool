using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using PrTooling.Cli.Stories;
using PrTooling.GitHub;

namespace PrTooling.Cli.Comments;

/// <summary>An HTTP status and a JSON body.</summary>
internal sealed record CommentsResult(int Status, string Json);

/// <summary>
/// Reads, previews and performs GitHub comment operations for <c>prtool serve</c> (docs/design/github-comments.md). Every outward write needs a
/// preview first: the preview returns a single-use, short-lived nonce bound to (repository, pull request, the exact operation including its body).
/// Before any write the pull request's comments are fetched again, so ids must belong to this pull request and edit or delete only reach comments of the
/// signed-in gh user. A write succeeds only on GitHub's confirmation and is never retried. Comment text never reaches argv (stdin only) and never leaves this
/// cache and the viewer.
/// </summary>
internal sealed class CommentsService(CliHost host, ReviewProgressStore progress, Func<GhClient> gh)
{
    internal static readonly TimeSpan NonceLifetime = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan MinRefreshInterval = TimeSpan.FromSeconds(10);
    private const int MaxNonces = 64;

    private sealed record Spec(string[] Required, string[] Optional);

    private sealed record Pending(string Repo, int Number, string Hash, string Login, DateTimeOffset Expires);

    private static readonly Dictionary<string, Spec> Ops = new(StringComparer.Ordinal)
    {
        ["comment-line"] = new(["path", "side", "line", "body"], ["startLine", "startSide", "pending"]),
        ["pending-add"] = new(["path", "side", "line", "body"], ["startLine", "startSide"]),
        ["reply"] = new(["threadId", "body"], []),
        ["edit"] = new(["commentId", "body"], []),
        ["delete"] = new(["commentId"], []),
        ["pending-edit"] = new(["commentId", "body"], []),
        ["pending-delete"] = new(["commentId"], []),
        ["resolve"] = new(["threadId"], []),
        ["unresolve"] = new(["threadId"], []),
        ["conversation-add"] = new(["body"], []),
        ["conversation-edit"] = new(["commentId", "body"], []),
        ["conversation-delete"] = new(["commentId"], []),
        ["review-submit"] = new(["event"], ["body"]),
        ["react-add"] = new(["subjectId", "content"], []),
        ["react-remove"] = new(["subjectId", "content"], []),
    };

    private readonly object _gate = new();
    private readonly Dictionary<string, Pending> _nonces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _lastRefresh = new(StringComparer.Ordinal);

    /// <summary>A failure to answer, with the error name the viewer reads.</summary>
    private sealed class Refusal(int status, string error, string? message = null) : Exception(error)
    {
        public int Status { get; } = status;

        public string? Detail { get; } = message;
    }

    /// <summary>GET: the cache; with <paramref name="refresh"/> a gh read first (at most one per <see cref="MinRefreshInterval"/> and pull request).</summary>
    public CommentsResult Get(string owner, string repo, string number, bool refresh, Func<bool> isPresent)
    {
        try
        {
            ReviewProgressStore.CommentsState cache = progress.LoadComments(owner, repo, number);
            bool refreshed = false;
            bool throttled = false;
            JsonObject document = cache.Document ?? CommentsDocument.Empty();
            if (refresh)
            {
                string key = Key(owner, repo, number);
                DateTimeOffset now = host.Clock.GetUtcNow();
                bool tooSoon;
                lock (_gate)
                {
                    tooSoon = _lastRefresh.TryGetValue(key, out DateTimeOffset last) && now - last < MinRefreshInterval && cache.Document is not null;
                    if (!tooSoon)
                    {
                        _lastRefresh[key] = now;
                    }
                }

                if (tooSoon)
                {
                    throttled = true;
                }
                else
                {
                    document = Fetch(owner, repo, number, isPresent);
                    refreshed = true;
                }
            }

            document = (JsonObject)document.DeepClone();
            document["cached"] = cache.Document is not null || refreshed;
            document["refreshed"] = refreshed;
            document["throttled"] = throttled;
            document["cacheDamaged"] = cache.Damaged && !refreshed;
            return new CommentsResult(200, document.ToJsonString());
        }
        catch (Refusal refusal)
        {
            return Fail(refusal);
        }
    }

    /// <summary>POST preview: checks the operation against fresh data and answers the nonce that confirms it.</summary>
    public CommentsResult Preview(string owner, string repo, string number, JsonObject request, Func<bool> isPresent)
    {
        try
        {
            (string op, JsonObject fields) = Validate(request, expectNonce: false);
            JsonObject document = Fetch(owner, repo, number, isPresent);
            string login = document["viewer"]!["login"]!.GetValue<string>();
            string summary = Check(op, fields, document);

            string nonce = WebEncoders(RandomNumberGenerator.GetBytes(24));
            DateTimeOffset now = host.Clock.GetUtcNow();
            DateTimeOffset expires = now + NonceLifetime;
            lock (_gate)
            {
                foreach (string stale in _nonces.Where(p => p.Value.Expires <= now).Select(p => p.Key).ToList())
                {
                    _nonces.Remove(stale);
                }

                while (_nonces.Count >= MaxNonces)
                {
                    _nonces.Remove(_nonces.MinBy(p => p.Value.Expires).Key);
                }

                _nonces[nonce] = new Pending(Key(owner, repo, number), int.Parse(number, CultureInfo.InvariantCulture), Hash(op, fields), login, expires);
            }

            var answer = new JsonObject
            {
                ["nonce"] = nonce,
                ["op"] = op,
                ["target"] = new JsonObject { ["repo"] = owner + "/" + repo, ["number"] = int.Parse(number, CultureInfo.InvariantCulture), ["login"] = login },
                ["summary"] = summary,
                ["expires"] = expires.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            };
            if (fields["body"] is JsonValue body && body.TryGetValue(out string? text))
            {
                answer["bodyHtmlSafe"] = WebUtility.HtmlEncode(text);
            }

            return new CommentsResult(200, answer.ToJsonString());
        }
        catch (Refusal refusal)
        {
            return Fail(refusal);
        }
    }

    /// <summary>POST op: performs a previewed operation once.</summary>
    public CommentsResult Execute(string owner, string repo, string number, JsonObject request, Func<bool> isPresent)
    {
        try
        {
            (string op, JsonObject fields) = Validate(request, expectNonce: true);
            string nonce = request["nonce"]!.GetValue<string>();
            Pending? pending;
            DateTimeOffset now = host.Clock.GetUtcNow();
            lock (_gate)
            {
                // Single use: the nonce is spent by the first attempt, whatever its outcome.
                _ = _nonces.Remove(nonce, out pending);
            }

            if (pending is null || pending.Expires <= now || pending.Repo != Key(owner, repo, number) || pending.Hash != Hash(op, fields))
            {
                throw new Refusal(409, "nonce-invalid");
            }

            JsonObject document = Fetch(owner, repo, number, isPresent);
            if (!string.Equals(document["viewer"]!["login"]!.GetValue<string>(), pending.Login, StringComparison.Ordinal))
            {
                throw new Refusal(409, "login-changed");
            }

            _ = Check(op, fields, document);
            Write(new PullRequestRef(Repo(owner, repo), pending.Number), op, fields, document);

            JsonObject? fresh = null;
            string? refreshError = null;
            try
            {
                fresh = Fetch(owner, repo, number, isPresent);
            }
            catch (Refusal failure)
            {
                refreshError = failure.Detail ?? failure.Message;
            }

            var answer = new JsonObject { ["ok"] = true, ["op"] = op, ["comments"] = fresh, ["refreshError"] = refreshError };
            return new CommentsResult(200, answer.ToJsonString());
        }
        catch (Refusal refusal)
        {
            return Fail(refusal);
        }
    }

    private static (string Op, JsonObject Fields) Validate(JsonObject request, bool expectNonce)
    {
        if (request["op"] is not JsonValue opValue || !opValue.TryGetValue(out string? op) || !Ops.TryGetValue(op, out Spec? spec))
        {
            throw new Refusal(400, "bad-request");
        }

        var fields = new JsonObject();
        foreach ((string name, JsonNode? value) in request)
        {
            if (name == "op" || (expectNonce && name == "nonce"))
            {
                continue;
            }

            if (!spec.Required.Contains(name) && !spec.Optional.Contains(name))
            {
                throw new Refusal(400, "bad-request");
            }

            if (!ValidField(name, value))
            {
                throw new Refusal(400, "bad-request");
            }

            fields[name] = value?.DeepClone();
        }

        if (spec.Required.Any(r => !fields.ContainsKey(r))
            || (expectNonce && (request["nonce"] is not JsonValue nv || !nv.TryGetValue(out string? n) || n.Length is < 16 or > 64)))
        {
            throw new Refusal(400, "bad-request");
        }

        if (op != "review-submit" && fields["body"] is JsonValue body && string.IsNullOrWhiteSpace(body.GetValue<string>()))
        {
            throw new Refusal(400, "bad-request");
        }

        if (fields["startSide"] is not null && fields["startLine"] is null)
        {
            throw new Refusal(400, "bad-request");
        }

        if (fields["startLine"] is JsonValue sl && fields["line"] is JsonValue l && sl.GetValue<int>() > l.GetValue<int>())
        {
            throw new Refusal(400, "bad-request");
        }

        return (op, fields);
    }

    private static bool ValidField(string name, JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return false;
        }

        switch (name)
        {
            case "line" or "startLine":
                return value.TryGetValue(out int number) && number is >= 1 and <= 999_999_999;
            case "pending":
                return value.TryGetValue(out bool _);
        }

        if (!value.TryGetValue(out string? text))
        {
            return false;
        }

        return name switch
        {
            "body" => GhWriteShapes.ValidBody(text, allowEmpty: true),
            "path" => GhWriteShapes.ValidPath(text),
            "side" or "startSide" => text is "LEFT" or "RIGHT",
            "threadId" or "commentId" or "subjectId" => GhWriteShapes.ValidNodeId(text),
            "content" => GhWriteShapes.ValidReaction(text),
            "event" => GhWriteShapes.ValidEvent(text),
            _ => false,
        };
    }

    /// <summary>
    /// Checks the operation against the fresh document: ids must be in this pull request, edit and delete only reach the signed-in user's comments.
    /// Returns a one-line summary for the confirm step.
    /// </summary>
    private static string Check(string op, JsonObject fields, JsonObject document)
    {
        string login = document["viewer"]!["login"]!.GetValue<string>();
        switch (op)
        {
            case "comment-line" or "pending-add":
                return $"{(op == "pending-add" || fields["pending"]?.GetValue<bool>() == true ? "Add a pending review comment" : "Post a line comment")} on {Str(fields, "path")} line {Int(fields, "line")}";
            case "reply":
                JsonObject thread = FindThread(document, Str(fields, "threadId"));
                if (thread["comments"] is not JsonArray { Count: > 0 } || ((JsonArray)thread["comments"]!)[0]!["databaseId"] is null)
                {
                    throw new Refusal(409, "bad-state");
                }

                return $"Reply in the thread on {Str(thread, "path")}";
            case "edit" or "delete" or "pending-edit" or "pending-delete":
                JsonObject comment = FindReviewComment(document, Str(fields, "commentId"));
                RequireOwn(comment, login, op.EndsWith("edit", StringComparison.Ordinal) ? "canUpdate" : "canDelete");
                if (op.StartsWith("pending", StringComparison.Ordinal) && comment["pending"]!.GetValue<bool>() == false)
                {
                    throw new Refusal(409, "bad-state");
                }

                return (op.EndsWith("edit", StringComparison.Ordinal) ? "Edit" : "Delete") + " your comment";
            case "resolve" or "unresolve":
                JsonObject target = FindThread(document, Str(fields, "threadId"));
                bool resolved = target["resolved"]!.GetValue<bool>();
                if (op == "resolve" ? resolved || !target["canResolve"]!.GetValue<bool>() : !resolved || !target["canUnresolve"]!.GetValue<bool>())
                {
                    throw new Refusal(409, "bad-state");
                }

                return (op == "resolve" ? "Resolve" : "Unresolve") + $" the thread on {Str(target, "path")}";
            case "conversation-add":
                return "Post a comment on the conversation";
            case "conversation-edit" or "conversation-delete":
                JsonObject own = FindConversation(document, Str(fields, "commentId"));
                RequireOwn(own, login, op == "conversation-edit" ? "canUpdate" : "canDelete");
                return (op == "conversation-edit" ? "Edit" : "Delete") + " your conversation comment";
            case "review-submit":
                return $"Submit your review as {Str(fields, "event")}";
            default:
                _ = FindAnyComment(document, Str(fields, "subjectId"));
                return (op == "react-add" ? "Add" : "Remove") + $" a {Str(fields, "content")} reaction";
        }
    }

    private void Write(PullRequestRef pr, string op, JsonObject fields, JsonObject document)
    {
        GhClient client = gh();
        string prId = document["pullRequestId"]!.GetValue<string>();
        try
        {
            switch (op)
            {
                case "comment-line" or "pending-add":
                    int line = Int(fields, "line");
                    int? start = fields["startLine"] is null ? null : Int(fields, "startLine");
                    string side = Str(fields, "side");
                    string? startSide = start is null ? null : fields["startSide"] is null ? side : Str(fields, "startSide");
                    if (op == "pending-add" || fields["pending"]?.GetValue<bool>() == true)
                    {
                        string review = document["pendingReview"]?["id"]?.GetValue<string>() ?? PendingReview(client, prId);
                        var variables = new JsonObject
                        {
                            ["pr"] = prId,
                            ["review"] = review,
                            ["path"] = Str(fields, "path"),
                            ["body"] = Str(fields, "body"),
                            ["line"] = line,
                            ["side"] = side,
                            ["startLine"] = start,
                            ["startSide"] = startSide,
                        };
                        _ = Run(client.GraphQlAsync("add-pending-thread", variables, default));
                    }
                    else
                    {
                        string head = document["headSha"]?.GetValue<string>() ?? throw new Refusal(409, "bad-state");
                        _ = Run(client.PostLineCommentAsync(pr, Str(fields, "body"), head, Str(fields, "path"), line, side, start, startSide, default));
                    }

                    break;
                case "reply":
                    JsonObject thread = FindThread(document, Str(fields, "threadId"));
                    long first = ((JsonArray)thread["comments"]!)[0]!["databaseId"]!.GetValue<long>();
                    _ = Run(client.PostReplyAsync(pr, first, Str(fields, "body"), default));
                    break;
                case "edit" or "pending-edit":
                    _ = Run(client.GraphQlAsync("update-review-comment", Vars(("id", Str(fields, "commentId")), ("body", Str(fields, "body"))), default));
                    break;
                case "delete" or "pending-delete":
                    _ = Run(client.GraphQlAsync("delete-review-comment", Vars(("id", Str(fields, "commentId"))), default));
                    break;
                case "resolve":
                    _ = Run(client.GraphQlAsync("resolve-thread", Vars(("id", Str(fields, "threadId"))), default));
                    break;
                case "unresolve":
                    _ = Run(client.GraphQlAsync("unresolve-thread", Vars(("id", Str(fields, "threadId"))), default));
                    break;
                case "conversation-add":
                    _ = Run(client.GraphQlAsync("add-conversation-comment", Vars(("id", prId), ("body", Str(fields, "body"))), default));
                    break;
                case "conversation-edit":
                    _ = Run(client.GraphQlAsync("update-conversation-comment", Vars(("id", Str(fields, "commentId")), ("body", Str(fields, "body"))), default));
                    break;
                case "conversation-delete":
                    _ = Run(client.GraphQlAsync("delete-conversation-comment", Vars(("id", Str(fields, "commentId"))), default));
                    break;
                case "review-submit":
                    string pendingId = document["pendingReview"]?["id"]?.GetValue<string>() ?? PendingReview(client, prId);
                    string? text = fields["body"] is null || Str(fields, "body").Length == 0 ? null : Str(fields, "body");
                    _ = Run(client.GraphQlAsync("submit-review", new JsonObject { ["review"] = pendingId, ["event"] = Str(fields, "event"), ["body"] = text }, default));
                    break;
                default:
                    _ = Run(client.GraphQlAsync(op == "react-add" ? "add-reaction" : "remove-reaction", Vars(("id", Str(fields, "subjectId")), ("content", Str(fields, "content"))), default));
                    break;
            }
        }
        catch (GhException ex)
        {
            throw Wrap(ex);
        }
    }

    private static string PendingReview(GhClient client, string prId)
    {
        JsonObject data = Run(client.GraphQlAsync("add-pending-review", Vars(("pr", prId)), default));
        return data["addPullRequestReview"]?["pullRequestReview"]?["id"]?.GetValue<string>()
            ?? throw new Refusal(502, "github-error", "GitHub did not confirm the pending review.");
    }

    /// <summary>Reads the comments through gh, saves the cache and answers the document. Throws <see cref="Refusal"/>.</summary>
    private JsonObject Fetch(string owner, string repo, string number, Func<bool> isPresent)
    {
        try
        {
            var variables = new JsonObject { ["owner"] = owner, ["repo"] = repo, ["number"] = int.Parse(number, CultureInfo.InvariantCulture) };
            JsonObject data = gh().GraphQlAsync("read-comments", variables, default).GetAwaiter().GetResult();
            JsonObject document = CommentsDocument.Normalise(data, host.Clock.GetUtcNow()) ?? throw new Refusal(404, "pr-not-found");
            _ = progress.SaveComments(owner, repo, number, document, host.Clock.GetUtcNow(), isPresent);
            return document;
        }
        catch (GhException ex)
        {
            throw Wrap(ex);
        }
    }

    private static JsonObject Run(Task<JsonObject> task) => task.GetAwaiter().GetResult();

    private static JsonObject Run(Task<string> task)
    {
        _ = task.GetAwaiter().GetResult();
        return [];
    }

    private static Refusal Wrap(GhException ex) => ex.Kind switch
    {
        GhFailureKind.NotInstalled => new Refusal(503, "gh-unavailable", ex.Message),
        GhFailureKind.Refused => new Refusal(500, "refused", ex.Message),
        _ => new Refusal(502, "github-error", ex.Message),
    };

    private static CommentsResult Fail(Refusal refusal)
    {
        var json = new JsonObject { ["error"] = refusal.Message };
        if (refusal.Detail is not null)
        {
            json["message"] = refusal.Detail;
        }

        return new CommentsResult(refusal.Status, json.ToJsonString());
    }

    private static JsonObject Vars(params (string Name, string Value)[] values)
    {
        var json = new JsonObject();
        foreach ((string name, string value) in values)
        {
            json[name] = value;
        }

        return json;
    }

    private static void RequireOwn(JsonObject comment, string login, string permission)
    {
        if (!string.Equals(comment["author"]!.GetValue<string>(), login, StringComparison.OrdinalIgnoreCase) || !comment[permission]!.GetValue<bool>())
        {
            throw new Refusal(403, "not-yours");
        }
    }

    private static JsonObject FindThread(JsonObject document, string id) =>
        ((JsonArray)document["threads"]!).OfType<JsonObject>().FirstOrDefault(t => t["id"]!.GetValue<string>() == id) ?? throw new Refusal(404, "unknown-target");

    private static JsonObject FindReviewComment(JsonObject document, string id) =>
        ((JsonArray)document["threads"]!).OfType<JsonObject>().SelectMany(t => ((JsonArray)t["comments"]!).OfType<JsonObject>()).FirstOrDefault(c => c["id"]!.GetValue<string>() == id)
        ?? throw new Refusal(404, "unknown-target");

    private static JsonObject FindConversation(JsonObject document, string id) =>
        ((JsonArray)document["conversation"]!).OfType<JsonObject>().FirstOrDefault(c => c["id"]!.GetValue<string>() == id) ?? throw new Refusal(404, "unknown-target");

    private static JsonObject FindAnyComment(JsonObject document, string id)
    {
        foreach (JsonObject c in ((JsonArray)document["threads"]!).OfType<JsonObject>().SelectMany(t => ((JsonArray)t["comments"]!).OfType<JsonObject>())
            .Concat(((JsonArray)document["conversation"]!).OfType<JsonObject>()))
        {
            if (c["id"]!.GetValue<string>() == id)
            {
                return c;
            }
        }

        throw new Refusal(404, "unknown-target");
    }

    private static string Str(JsonObject json, string name) => json[name]!.GetValue<string>();

    private static int Int(JsonObject json, string name) => json[name]!.GetValue<int>();

    private static string Key(string owner, string repo, string number) =>
        owner.ToLowerInvariant() + "/" + repo.ToLowerInvariant() + "#" + int.Parse(number, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);

    private static RepositoryName Repo(string owner, string repo) =>
        RepositoryName.TryParse(owner + "/" + repo, out RepositoryName? name) ? name : throw new Refusal(400, "bad-request");

    /// <summary>A hash of the operation and every field, the body included, in a fixed member order.</summary>
    private static string Hash(string op, JsonObject fields)
    {
        var canonical = new JsonObject { ["op"] = op };
        foreach (string name in fields.Select(f => f.Key).Order(StringComparer.Ordinal))
        {
            canonical[name] = fields[name]?.DeepClone();
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToJsonString())));
    }

    private static string WebEncoders(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
