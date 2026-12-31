using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PrTooling.Cli.Comments;

/// <summary>
/// The normalised GitHub comments of one pull request (docs/design/github-comments.md), built from the <c>read-comments</c> graphql
/// response. It is kept only in <c>reviews/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/comments.cache.json</c>; it never enters a snapshot, a story or any command that talks to an author.
/// </summary>
internal static class CommentsDocument
{
    public const string Kind = "prtool-comments";
    public const string SchemaVersion = "1.0";

    /// <summary>Builds the document, or null when the response has no such pull request.</summary>
    public static JsonObject? Normalise(JsonObject data, DateTimeOffset now)
    {
        JsonNode? pr = data["repository"]?["pullRequest"];
        string? login = data["viewer"]?["login"]?.GetValue<string>();
        if (pr is null || login is null || Text(pr["id"]) is not { } prId)
        {
            return null;
        }

        bool truncated = HasNext(pr["reviewThreads"]) || HasNext(pr["comments"]);
        var threads = new JsonArray();
        var pendingComments = new JsonArray();
        foreach (JsonNode? t in Nodes(pr["reviewThreads"]))
        {
            if (t is null)
            {
                continue;
            }

            truncated |= HasNext(t["comments"]);
            var comments = new JsonArray();
            string side = Text(t["diffSide"]) ?? "RIGHT";
            foreach (JsonNode? c in Nodes(t["comments"]))
            {
                if (c is null)
                {
                    continue;
                }

                JsonObject comment = Comment(c);
                comments.Add(comment);
                if (comment["pending"]!.GetValue<bool>() && comment["canDelete"]!.GetValue<bool>())
                {
                    pendingComments.Add(new JsonObject
                    {
                        ["id"] = comment["id"]!.GetValue<string>(),
                        ["threadId"] = Text(t["id"]),
                        ["path"] = Text(t["path"]),
                        ["side"] = side,
                        ["line"] = Int(t["line"]) ?? Int(t["originalLine"]),
                        ["startLine"] = Int(t["startLine"]) ?? Int(t["originalStartLine"]),
                        ["body"] = comment["body"]!.GetValue<string>(),
                    });
                }
            }

            threads.Add(new JsonObject
            {
                ["id"] = Text(t["id"]),
                ["resolved"] = t["isResolved"]?.GetValue<bool>() ?? false,
                ["outdated"] = t["isOutdated"]?.GetValue<bool>() ?? false,
                ["path"] = Text(t["path"]),
                ["side"] = side,
                ["line"] = Int(t["line"]),
                ["startLine"] = Int(t["startLine"]),
                ["startSide"] = Int(t["startLine"]) is null ? null : Text(t["startDiffSide"]) ?? side,
                ["originalLine"] = Int(t["originalLine"]),
                ["canResolve"] = t["viewerCanResolve"]?.GetValue<bool>() ?? false,
                ["canUnresolve"] = t["viewerCanUnresolve"]?.GetValue<bool>() ?? false,
                ["comments"] = comments,
            });
        }

        var conversation = new JsonArray();
        foreach (JsonNode? c in Nodes(pr["comments"]))
        {
            if (c is not null)
            {
                conversation.Add(Comment(c));
            }
        }

        JsonNode? pendingReview = null;
        foreach (JsonNode? review in Nodes(pr["reviews"]))
        {
            if (review?["viewerDidAuthor"]?.GetValue<bool>() == true && Text(review["id"]) is { } reviewId)
            {
                pendingReview = new JsonObject { ["id"] = reviewId, ["comments"] = pendingComments };
                break;
            }
        }

        return new JsonObject
        {
            ["schemaVersion"] = SchemaVersion,
            ["kind"] = Kind,
            ["viewer"] = new JsonObject { ["login"] = login },
            ["fetchedAt"] = now.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["pullRequestId"] = prId,
            ["headSha"] = Text(pr["headRefOid"]),
            ["truncated"] = truncated,
            ["threads"] = threads,
            ["conversation"] = conversation,
            ["pendingReview"] = pendingReview,
        };
    }

    /// <summary>The document served when nothing has been fetched yet.</summary>
    public static JsonObject Empty() => new()
    {
        ["schemaVersion"] = SchemaVersion,
        ["kind"] = Kind,
        ["viewer"] = null,
        ["fetchedAt"] = null,
        ["pullRequestId"] = null,
        ["headSha"] = null,
        ["truncated"] = false,
        ["threads"] = new JsonArray(),
        ["conversation"] = new JsonArray(),
        ["pendingReview"] = null,
    };

    /// <summary>True for a cache file this code wrote (strict parse, right kind and shape).</summary>
    public static bool TryRead(byte[] bytes, out JsonObject document)
    {
        document = Empty();
        try
        {
            if (JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is JsonObject node
                && Text(node["kind"]) == Kind
                && Text(node["schemaVersion"]) == SchemaVersion
                && node["viewer"] is JsonObject { } viewer && Text(viewer["login"]) is not null
                && node["threads"] is JsonArray
                && node["conversation"] is JsonArray
                && Text(node["pullRequestId"]) is not null
                && (node["pendingReview"] is null || node["pendingReview"] is JsonObject))
            {
                document = node;
                return true;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return false;
        }

        return false;
    }

    private static JsonObject Comment(JsonNode c) => new()
    {
        ["id"] = Text(c["id"]) ?? string.Empty,
        ["databaseId"] = Long(c["databaseId"]),
        ["author"] = Text(c["author"]?["login"]) ?? "ghost",
        ["body"] = Text(c["body"]) ?? string.Empty,
        ["createdAt"] = Text(c["createdAt"]),
        ["updatedAt"] = Text(c["updatedAt"]),
        ["canUpdate"] = c["viewerCanUpdate"]?.GetValue<bool>() ?? false,
        ["canDelete"] = c["viewerCanDelete"]?.GetValue<bool>() ?? false,
        ["pending"] = Text(c["state"]) == "PENDING",
        ["reactions"] = Reactions(c["reactionGroups"]),
    };

    private static JsonArray Reactions(JsonNode? groups)
    {
        var result = new JsonArray();
        if (groups is JsonArray array)
        {
            foreach (JsonNode? g in array)
            {
                int count = Int(g?["reactors"]?["totalCount"]) ?? 0;
                bool mine = g?["viewerHasReacted"]?.GetValue<bool>() ?? false;
                if (g is not null && Text(g["content"]) is { } content && (count > 0 || mine))
                {
                    result.Add(new JsonObject { ["content"] = content, ["count"] = count, ["viewerReacted"] = mine });
                }
            }
        }

        return result;
    }

    private static JsonArray Nodes(JsonNode? connection) => connection?["nodes"] is JsonArray array ? array : [];

    private static bool HasNext(JsonNode? connection) => connection?["pageInfo"]?["hasNextPage"]?.GetValue<bool>() ?? false;

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue(out int i) ? i : null;

    private static long? Long(JsonNode? node) => node is JsonValue v && v.TryGetValue(out long l) ? l : null;
}
