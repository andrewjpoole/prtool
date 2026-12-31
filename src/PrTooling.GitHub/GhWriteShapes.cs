using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PrTooling.GitHub;

/// <summary>
/// The closed set of gh calls that take input on stdin: the comment read query, the comment write mutations and two REST
/// writes (docs/safety.md, docs/design/github-comments.md). Nothing else may send input or use a write method.
/// <list type="bullet">
/// <item><c>api graphql --input -</c>: stdin is <c>{"query":&lt;one of <see cref="Operations"/>&gt;,"variables":{...}}</c>, nothing else. The query text must equal
/// a registered constant, and every variable must be present, named by the operation and of its declared kind.</item>
/// <item><c>api repos/&lt;o&gt;/&lt;r&gt;/pulls/&lt;n&gt;/comments --method POST --input -</c>: a line comment (immediate).</item>
/// <item><c>api repos/&lt;o&gt;/&lt;r&gt;/pulls/&lt;n&gt;/comments/&lt;id&gt;/replies --method POST --input -</c>: a reply in a thread.</item>
/// </list>
/// All user text travels as JSON on stdin, never in an argument. The endpoint is built only from a validated owner, repository and
/// decimal numbers. No merge, close, label, review dismissal, deletion of another user's comment, or repository or branch change exists in the set.
/// </summary>
public static partial class GhWriteShapes
{
    public const int MaxBodyChars = 65536;

    private const int MaxPathChars = 1024;

    private static readonly string[] Sides = ["LEFT", "RIGHT"];
    private static readonly string[] Events = ["COMMENT", "APPROVE", "REQUEST_CHANGES"];
    private static readonly string[] Reactions = ["THUMBS_UP", "THUMBS_DOWN", "LAUGH", "HOORAY", "CONFUSED", "HEART", "ROCKET", "EYES"];

    /// <summary>The variable kinds an operation may declare.</summary>
    private enum Kind
    {
        Owner,
        Repo,
        Number,
        Id,
        Body,
        OptionalBody,
        Path,
        Line,
        OptionalLine,
        Side,
        OptionalSide,
        Event,
        Reaction,
    }

    private sealed record Operation(string Name, string Query, bool Mutation, IReadOnlyDictionary<string, Kind> Variables);

    private const string ReactionFields = "reactionGroups { content viewerHasReacted reactors { totalCount } }";

    private const string CommentFields =
        "id databaseId body createdAt updatedAt author { login } viewerCanUpdate viewerCanDelete state " + ReactionFields;

    private static readonly Dictionary<string, Operation> Registry = Build();

    /// <summary>Operation names, for callers.</summary>
    public static IReadOnlyCollection<string> Operations => Registry.Keys;

    private static Dictionary<string, Operation> Build()
    {
        var map = new Dictionary<string, Operation>(StringComparer.Ordinal);
        void Add(string name, bool mutation, string query, params (string Name, Kind Kind)[] variables) =>
            map[name] = new Operation(name, query, mutation, variables.ToDictionary(v => v.Name, v => v.Kind, StringComparer.Ordinal));

        Add(
            "read-comments",
            false,
            "query($owner: String!, $repo: String!, $number: Int!) { viewer { login } repository(owner: $owner, name: $repo) { pullRequest(number: $number) { id headRefOid "
            + "reviewThreads(first: 100) { pageInfo { hasNextPage } nodes { id isResolved isOutdated path diffSide startDiffSide line startLine originalLine originalStartLine viewerCanResolve viewerCanUnresolve "
            + "comments(first: 100) { pageInfo { hasNextPage } nodes { " + CommentFields + " } } } } "
            + "comments(first: 100) { pageInfo { hasNextPage } nodes { id databaseId body createdAt updatedAt author { login } viewerCanUpdate viewerCanDelete " + ReactionFields + " } } "
            + "reviews(first: 20, states: PENDING) { nodes { id viewerDidAuthor } } } } }",
            ("owner", Kind.Owner),
            ("repo", Kind.Repo),
            ("number", Kind.Number));
        Add(
            "resolve-thread",
            true,
            "mutation($id: ID!) { resolveReviewThread(input: {threadId: $id}) { thread { id isResolved } } }",
            ("id", Kind.Id));
        Add(
            "unresolve-thread",
            true,
            "mutation($id: ID!) { unresolveReviewThread(input: {threadId: $id}) { thread { id isResolved } } }",
            ("id", Kind.Id));
        Add(
            "add-conversation-comment",
            true,
            "mutation($id: ID!, $body: String!) { addComment(input: {subjectId: $id, body: $body}) { commentEdge { node { id } } } }",
            ("id", Kind.Id),
            ("body", Kind.Body));
        Add(
            "update-conversation-comment",
            true,
            "mutation($id: ID!, $body: String!) { updateIssueComment(input: {id: $id, body: $body}) { issueComment { id } } }",
            ("id", Kind.Id),
            ("body", Kind.Body));
        Add(
            "delete-conversation-comment",
            true,
            "mutation($id: ID!) { deleteIssueComment(input: {id: $id}) { clientMutationId } }",
            ("id", Kind.Id));
        Add(
            "update-review-comment",
            true,
            "mutation($id: ID!, $body: String!) { updatePullRequestReviewComment(input: {pullRequestReviewCommentId: $id, body: $body}) { pullRequestReviewComment { id } } }",
            ("id", Kind.Id),
            ("body", Kind.Body));
        Add(
            "delete-review-comment",
            true,
            "mutation($id: ID!) { deletePullRequestReviewComment(input: {id: $id}) { pullRequestReview { id } } }",
            ("id", Kind.Id));
        Add(
            "add-reaction",
            true,
            "mutation($id: ID!, $content: ReactionContent!) { addReaction(input: {subjectId: $id, content: $content}) { reaction { content } } }",
            ("id", Kind.Id),
            ("content", Kind.Reaction));
        Add(
            "remove-reaction",
            true,
            "mutation($id: ID!, $content: ReactionContent!) { removeReaction(input: {subjectId: $id, content: $content}) { reaction { content } } }",
            ("id", Kind.Id),
            ("content", Kind.Reaction));
        Add(
            "add-pending-review",
            true,
            "mutation($pr: ID!) { addPullRequestReview(input: {pullRequestId: $pr}) { pullRequestReview { id } } }",
            ("pr", Kind.Id));
        Add(
            "add-pending-thread",
            true,
            "mutation($pr: ID!, $review: ID!, $path: String!, $body: String!, $line: Int!, $side: DiffSide!, $startLine: Int, $startSide: DiffSide) "
            + "{ addPullRequestReviewThread(input: {pullRequestId: $pr, pullRequestReviewId: $review, path: $path, body: $body, line: $line, side: $side, startLine: $startLine, startSide: $startSide}) { thread { id } } }",
            ("pr", Kind.Id),
            ("review", Kind.Id),
            ("path", Kind.Path),
            ("body", Kind.Body),
            ("line", Kind.Line),
            ("side", Kind.Side),
            ("startLine", Kind.OptionalLine),
            ("startSide", Kind.OptionalSide));
        Add(
            "submit-review",
            true,
            "mutation($review: ID!, $event: PullRequestReviewEvent!, $body: String) { submitPullRequestReview(input: {pullRequestReviewId: $review, event: $event, body: $body}) { pullRequestReview { id state } } }",
            ("review", Kind.Id),
            ("event", Kind.Event),
            ("body", Kind.OptionalBody));
        return map;
    }

    /// <summary>The registered query text of an operation; null when there is no such operation.</summary>
    public static string? Query(string operation) => Registry.TryGetValue(operation, out Operation? op) ? op.Query : null;

    /// <summary>True when the operation changes data on GitHub.</summary>
    public static bool IsMutation(string operation) => Registry.TryGetValue(operation, out Operation? op) && op.Mutation;

    /// <summary>The argument list for every graphql operation: fixed.</summary>
    public static string[] GraphQlArguments { get; } = ["api", "graphql", "--input", "-"];

    /// <summary>The argument list of a line comment on a pull request (stdin: <see cref="LineCommentInput"/>).</summary>
    public static string[] LineCommentArguments(RepositoryName repository, int number)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return ["api", string.Create(CultureInfo.InvariantCulture, $"repos/{repository.Owner}/{repository.Repo}/pulls/{number}/comments"), "--method", "POST", "--input", "-"];
    }

    /// <summary>The argument list of a reply to a review comment (stdin: <c>{"body":...}</c>).</summary>
    public static string[] ReplyArguments(RepositoryName repository, int number, long commentId)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return ["api", string.Create(CultureInfo.InvariantCulture, $"repos/{repository.Owner}/{repository.Repo}/pulls/{number}/comments/{commentId}/replies"), "--method", "POST", "--input", "-"];
    }

    /// <summary>The stdin text of one graphql call.</summary>
    public static string GraphQlInput(string operation, JsonObject variables)
    {
        ArgumentNullException.ThrowIfNull(variables);
        string query = Query(operation) ?? throw new GhException(GhFailureKind.Refused, "gh call refused: unknown graphql operation.");
        return new JsonObject { ["query"] = query, ["variables"] = variables.DeepClone() }.ToJsonString();
    }

    /// <summary>The stdin text of a line comment: <c>body, commit_id, path, line, side</c> and optional <c>start_line, start_side</c>.</summary>
    public static string LineCommentInput(string body, string commitId, string path, int line, string side, int? startLine, string? startSide)
    {
        var json = new JsonObject { ["body"] = body, ["commit_id"] = commitId, ["path"] = path, ["line"] = line, ["side"] = side };
        if (startLine is { } start)
        {
            json["start_line"] = start;
            json["start_side"] = startSide ?? side;
        }

        return json.ToJsonString();
    }

    /// <summary>True when the argument list has the outline of an input-taking shape (then <see cref="Check"/> decides).</summary>
    internal static bool HasShape(IReadOnlyList<string> arguments) =>
        arguments.Count >= 4 && arguments[0] == "api" && arguments[^2] == "--input" && arguments[^1] == "-"
        && (arguments.Count == 4 || (arguments.Count == 6 && arguments[2] == "--method" && arguments[3] == "POST"));

    /// <summary>Null when <paramref name="arguments"/> and <paramref name="input"/> are one of the allowed shapes, otherwise a one-line reason.</summary>
    internal static string? Check(IReadOnlyList<string> arguments, string? input)
    {
        if (input is null || input.Length > 4 * MaxBodyChars + 8192)
        {
            return "a gh call that takes input needs bounded input";
        }

        JsonObject? json;
        try
        {
            json = JsonNode.Parse(input, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            return "gh input is not a JSON object";
        }

        if (json is null)
        {
            return "gh input is not a JSON object";
        }

        if (arguments.Count == 4)
        {
            return arguments[1] == "graphql" ? CheckGraphQl(json) : "'gh api' input is allowed only for graphql and the comment writes";
        }

        Match line = LineCommentEndpoint().Match(arguments[1]);
        if (line.Success)
        {
            return CheckRepository(line) ?? CheckLineComment(json);
        }

        Match reply = ReplyEndpoint().Match(arguments[1]);
        if (reply.Success)
        {
            return CheckRepository(reply) ?? CheckFields(json, ("body", Kind.Body));
        }

        return "'gh api' input is allowed only for graphql and the comment writes";
    }

    private static string? CheckRepository(Match match) =>
        RepositoryName.TryParse(match.Groups["owner"].Value + "/" + match.Groups["repo"].Value, out _) ? null : "not a valid owner/repo";

    private static string? CheckGraphQl(JsonObject json)
    {
        if (json.Count != 2 || json["query"] is not JsonValue queryValue || !queryValue.TryGetValue(out string? query) || json["variables"] is not JsonObject variables)
        {
            return "graphql input must be exactly {query, variables}";
        }

        Operation? operation = Registry.Values.FirstOrDefault(o => string.Equals(o.Query, query, StringComparison.Ordinal));
        if (operation is null)
        {
            return "this graphql operation is not in the allowed set";
        }

        return CheckFields(variables, [.. operation.Variables.Select(v => (v.Key, v.Value))]);
    }

    private static string? CheckLineComment(JsonObject json)
    {
        string? start = json.ContainsKey("start_line") || json.ContainsKey("start_side")
            ? CheckFields(json, ("body", Kind.Body), ("commit_id", Kind.Id), ("path", Kind.Path), ("line", Kind.Line), ("side", Kind.Side), ("start_line", Kind.Line), ("start_side", Kind.Side))
            : CheckFields(json, ("body", Kind.Body), ("commit_id", Kind.Id), ("path", Kind.Path), ("line", Kind.Line), ("side", Kind.Side));
        if (start is not null)
        {
            return start;
        }

        return CommitIdPattern().IsMatch((string)json["commit_id"]!) ? null : "commit_id must be a full hex sha";
    }

    /// <summary>The object must have exactly these members, each valid for its kind (optional kinds may be null).</summary>
    private static string? CheckFields(JsonObject json, params (string Name, Kind Kind)[] fields)
    {
        if (json.Count != fields.Length)
        {
            return "unexpected or missing input members";
        }

        foreach ((string name, Kind kind) in fields)
        {
            if (!json.TryGetPropertyValue(name, out JsonNode? value) || !Valid(kind, value))
            {
                return $"input member '{name}' is missing or not valid";
            }
        }

        return null;
    }

    private static bool Valid(Kind kind, JsonNode? node)
    {
        if (node is null)
        {
            return kind is Kind.OptionalBody or Kind.OptionalLine or Kind.OptionalSide;
        }

        if (node is not JsonValue value)
        {
            return false;
        }

        if (kind is Kind.Number or Kind.Line or Kind.OptionalLine)
        {
            return value.TryGetValue(out int number) && number is >= 1 and <= 999_999_999;
        }

        if (!value.TryGetValue(out string? text))
        {
            return false;
        }

        return kind switch
        {
            Kind.Owner => OwnerPattern().IsMatch(text),
            Kind.Repo => RepoPattern().IsMatch(text) && text is not ("." or ".."),
            Kind.Id => IdPattern().IsMatch(text),
            Kind.Body => ValidBody(text, allowEmpty: false),
            Kind.OptionalBody => ValidBody(text, allowEmpty: true),
            Kind.Path => ValidPath(text),
            Kind.Side or Kind.OptionalSide => Sides.Contains(text, StringComparer.Ordinal),
            Kind.Event => Events.Contains(text, StringComparer.Ordinal),
            Kind.Reaction => Reactions.Contains(text, StringComparer.Ordinal),
            _ => false,
        };
    }

    /// <summary>A body is non-blank text of at most <see cref="MaxBodyChars"/> characters; control characters other than newline, carriage return and tab are refused.</summary>
    public static bool ValidBody(string text, bool allowEmpty) =>
        text.Length <= MaxBodyChars
        && (allowEmpty || !string.IsNullOrWhiteSpace(text))
        && !text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'));

    /// <summary>A repository path: relative, no control characters, no '.' or '..' segment, no backslash.</summary>
    public static bool ValidPath(string text) =>
        text.Length is > 0 and <= MaxPathChars
        && text[0] != '/'
        && !text.Contains('\\', StringComparison.Ordinal)
        && !text.Any(char.IsControl)
        && !text.Split('/').Any(segment => segment is "" or "." or "..");

    /// <summary>True for a GraphQL node id as GitHub issues them (letters, digits, '_', '=', '-').</summary>
    public static bool ValidNodeId(string? text) => text is not null && IdPattern().IsMatch(text);

    /// <summary>True for a reaction content name in the allowed set.</summary>
    public static bool ValidReaction(string? text) => text is not null && Reactions.Contains(text, StringComparer.Ordinal);

    /// <summary>True for a review event in the allowed set.</summary>
    public static bool ValidEvent(string? text) => text is not null && Events.Contains(text, StringComparer.Ordinal);

    [GeneratedRegex(@"^[A-Za-z0-9_=-]{4,200}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^[0-9a-f]{40}([0-9a-f]{24})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitIdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex OwnerPattern();

    [GeneratedRegex(@"^[A-Za-z0-9._-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex RepoPattern();

    [GeneratedRegex(@"^repos/(?<owner>[A-Za-z0-9-]+)/(?<repo>[A-Za-z0-9._-]+)/pulls/[1-9][0-9]{0,8}/comments\z", RegexOptions.CultureInvariant)]
    private static partial Regex LineCommentEndpoint();

    [GeneratedRegex(@"^repos/(?<owner>[A-Za-z0-9-]+)/(?<repo>[A-Za-z0-9._-]+)/pulls/[1-9][0-9]{0,8}/comments/[1-9][0-9]{0,17}/replies\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReplyEndpoint();
}
