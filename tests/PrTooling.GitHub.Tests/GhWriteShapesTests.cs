using System.Text.Json.Nodes;
using PrTooling.GitHub.Processes;

namespace PrTooling.GitHub.Tests;

/// <summary>The closed set of gh calls that take stdin (docs/safety.md): what is allowed, what is refused, and that text never reaches argv.</summary>
public sealed class GhWriteShapesTests
{
    private const string Secret = "BODY-MARKER $(id) `id` ; rm -rf / \"quoted\"\n- -X DELETE";
    private const string Sha = "2222222222222222222222222222222222222222";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Input(string operation, JsonObject variables) => GhWriteShapes.GraphQlInput(operation, variables);

    private static JsonObject Vars(params (string, JsonNode?)[] values)
    {
        var json = new JsonObject();
        foreach ((string name, JsonNode? value) in values)
        {
            json[name] = value;
        }

        return json;
    }

    public static TheoryData<string[], string> Allowed { get; } = new()
    {
        { GhWriteShapes.GraphQlArguments, Input("resolve-thread", Vars(("id", "PRRT_kwDOabc123"))) },
        { GhWriteShapes.GraphQlArguments, Input("add-conversation-comment", Vars(("id", "PR_kwDOabc123"), ("body", Secret))) },
        { GhWriteShapes.GraphQlArguments, Input("submit-review", Vars(("review", "PRR_kwDOabc123"), ("event", "REQUEST_CHANGES"), ("body", null))) },
        { GhWriteShapes.GraphQlArguments, Input("add-reaction", Vars(("id", "PRRC_kwDOabc123"), ("content", "EYES"))) },
        { GhWriteShapes.GraphQlArguments, Input("read-comments", Vars(("owner", "example-org"), ("repo", "example-repo"), ("number", 7))) },
        { GhWriteShapes.LineCommentArguments(TestValues.Allowed, 7), GhWriteShapes.LineCommentInput(Secret, Sha, "src/a b.cs", 3, "RIGHT", 1, "RIGHT") },
        { GhWriteShapes.ReplyArguments(TestValues.Allowed, 7, 123456789), new JsonObject { ["body"] = Secret }.ToJsonString() },
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public void The_closed_set_passes_with_its_input(string[] arguments, string input)
    {
        Assert.Null(GhArgumentPolicy.Check(arguments, input));
        Assert.DoesNotContain(arguments, a => a.Contains("MARKER", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Allowed))]
    public void The_same_shapes_without_input_are_refused(string[] arguments, string input)
    {
        Assert.NotNull(GhArgumentPolicy.Check(arguments));
        Assert.NotEmpty(input);
    }

    private static readonly string[] Graphql = ["api", "graphql", "--input", "-"];

    public static TheoryData<string[], string?> Refused { get; } = new()
    {
        // not in the set
        { Graphql, """{"query":"mutation { mergePullRequest(input:{pullRequestId:\"x\"}) { clientMutationId } }","variables":{}}""" },
        { Graphql, """{"query":"query { viewer { login } }","variables":{}}""" },
        { Graphql, Input("resolve-thread", Vars(("id", "PRRT_kwDOabc123"))).Replace("resolveReviewThread", "closePullRequest", StringComparison.Ordinal) },
        // variables: extra, missing, wrong kind, injection through ids, over limits
        { Graphql, Input("resolve-thread", Vars(("id", "PRRT_kwDOabc123"), ("extra", "x"))) },
        { Graphql, Input("resolve-thread", Vars()) },
        { Graphql, Input("resolve-thread", Vars(("id", "PRRT\"}) { x } mutation { y(input:{"))) },
        { Graphql, Input("resolve-thread", Vars(("id", 5))) },
        { Graphql, Input("add-reaction", Vars(("id", "PRRC_kwDOabc123"), ("content", "SKULL"))) },
        { Graphql, Input("submit-review", Vars(("review", "PRR_kwDOabc123"), ("event", "DISMISS"), ("body", null))) },
        { Graphql, Input("add-conversation-comment", Vars(("id", "PR_kwDOabc123"), ("body", "  "))) },
        { Graphql, Input("add-conversation-comment", Vars(("id", "PR_kwDOabc123"), ("body", new string('x', GhWriteShapes.MaxBodyChars + 1)))) },
        { Graphql, Input("add-conversation-comment", Vars(("id", "PR_kwDOabc123"), ("body", "a\0b"))) },
        { Graphql, Input("add-pending-thread", Vars(("pr", "PR_kwDOabc123"), ("review", "PRR_kwDOabc123"), ("path", "../../etc/passwd"), ("body", "x"), ("line", 1), ("side", "RIGHT"), ("startLine", null), ("startSide", null))) },
        { Graphql, Input("add-pending-thread", Vars(("pr", "PR_kwDOabc123"), ("review", "PRR_kwDOabc123"), ("path", "a.cs"), ("body", "x"), ("line", 0), ("side", "RIGHT"), ("startLine", null), ("startSide", null))) },
        { Graphql, Input("read-comments", Vars(("owner", "a/../b"), ("repo", "r"), ("number", 1))) },
        { Graphql, Input("read-comments", Vars(("owner", "o"), ("repo", ".."), ("number", 1))) },
        // envelope: extra members, duplicate members, not JSON, an array
        { Graphql, """{"query":"x","variables":{},"operationName":"y"}""" },
        { Graphql, "[]" },
        { Graphql, "not json" },
        { Graphql, null },
        // REST: endpoint and input
        { ["api", "repos/example-org/example-repo/pulls/7/comments", "--method", "POST", "--input", "-"], new JsonObject { ["body"] = "x", ["labels"] = "y" }.ToJsonString() },
        { GhWriteShapes.LineCommentArguments(TestValues.Allowed, 7), GhWriteShapes.LineCommentInput("x", "not-a-sha", "a.cs", 1, "RIGHT", null, null) },
        { GhWriteShapes.LineCommentArguments(TestValues.Allowed, 7), GhWriteShapes.LineCommentInput("x", Sha, "/abs.cs", 1, "RIGHT", null, null) },
        { GhWriteShapes.ReplyArguments(TestValues.Allowed, 7, 5), """{"body":"x","in_reply_to":9}""" },
        // other write shapes with input: merge, other methods, other endpoints, flags
        { ["api", "repos/example-org/example-repo/pulls/7/merge", "--method", "POST", "--input", "-"], """{"body":"x"}""" },
        { ["api", "repos/example-org/example-repo/pulls/7/comments", "--method", "PATCH", "--input", "-"], """{"body":"x"}""" },
        { ["api", "repos/example-org/example-repo/pulls/7/comments", "--method", "DELETE", "--input", "-"], """{"body":"x"}""" },
        { ["api", "repos/example-org/example-repo/issues/7", "--method", "POST", "--input", "-"], """{"state":"closed"}""" },
        { ["api", "repos/example-org/example-repo/pulls/7/comments/../../merge", "--method", "POST", "--input", "-"], """{"body":"x"}""" },
        { ["api", "repos/example-org/example-repo/pulls/7/comments", "--method", "POST", "--input", "file.json"], """{"body":"x"}""" },
        { ["api", "repos/example-org/example-repo/pulls/7/comments", "--method", "POST", "--input", "-", "-f", "body=x"], """{"body":"x"}""" },
        { ["api", "repos/example-org/example-repo/pulls/7/comments", "--method", "POST", "-f", "body=x"], null },
        { ["api", "repos/example-org/example-repo/pulls/7/comments", "--method", "POST", "-F", "body=@/etc/passwd"], null },
        { ["api", "-X", "POST", "graphql", "--input", "-"], """{"query":"x","variables":{}}""" },
        { ["api", "https://evil.example/graphql", "--input", "-"], """{"query":"x","variables":{}}""" },
        { ["api", "graphql", "--hostname", "evil.example", "--input", "-"], """{"query":"x","variables":{}}""" },
        { ["pr", "comment", "7", "--body", "x"], null },
        { ["pr", "review", "7", "--approve"], null },
        { ["pr", "merge", "7", "--squash"], null },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void Everything_else_is_refused(string[] arguments, string? input)
    {
        string? reason = GhArgumentPolicy.Check(arguments, input);

        Assert.NotNull(reason);
        Assert.DoesNotContain('\n', reason);
    }

    [Fact]
    public void Read_only_commands_refuse_input()
    {
        Assert.NotNull(GhArgumentPolicy.Check(["pr", "view", "7", "--repo", "example-org/example-repo"], "{}"));
        Assert.NotNull(GhArgumentPolicy.Check(["--version"], "{}"));
    }

    [Fact]
    public async Task The_client_sends_text_only_on_stdin_and_never_retries_a_failed_write()
    {
        var runner = FakeProcessRunner.Returning(stderr: "HTTP 422: Validation Failed ghp_0123456789abcdefghijklmnopqrstuvwxyz", exitCode: 1);
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() =>
            client.GraphQlAsync("add-conversation-comment", Vars(("id", "PR_kwDOabc123"), ("body", Secret)), Ct));

        Assert.Equal(GhFailureKind.Failed, ex.Kind);
        Assert.DoesNotContain("ghp_", ex.Message, StringComparison.Ordinal);
        ProcessRequest request = Assert.Single(runner.Requests);
        Assert.Equal(GhWriteShapes.GraphQlArguments, request.Arguments);
        Assert.Contains("BODY-MARKER", request.StandardInput, StringComparison.Ordinal);
        Assert.DoesNotContain(request.Arguments, a => a.Contains("MARKER", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_graphql_error_in_a_successful_response_is_a_failure()
    {
        GhClient client = TestValues.Client(FakeProcessRunner.Returning("""{"data":null,"errors":[{"message":"Resource not accessible"}]}"""));

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.GraphQlAsync("resolve-thread", Vars(("id", "PRRT_kwDOabc123")), Ct));

        Assert.Contains("Resource not accessible", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_write_starts_no_process()
    {
        var runner = FakeProcessRunner.Returning("{}");
        GhClient client = TestValues.Client(runner);

        GhException ex = await Assert.ThrowsAsync<GhException>(() => client.GraphQlAsync("resolve-thread", Vars(("id", "x\"; drop")), Ct));

        Assert.Equal(GhFailureKind.Refused, ex.Kind);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task The_real_runner_writes_stdin_and_a_child_that_ignores_it_does_not_hang()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string cat = File.Exists("/bin/cat") ? "/bin/cat" : "/usr/bin/cat";
        string big = new('é', 300_000);
        var request = new ProcessRequest(cat, [], new Dictionary<string, string?>(), TimeSpan.FromSeconds(20), 4 * 1024 * 1024, StandardInput: big);

        ProcessResult result = await new ProcessRunner().RunAsync(request, Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.Equal(big, result.StandardOutput);
        string echo = File.Exists("/bin/echo") ? "/bin/echo" : "/usr/bin/echo";
        ProcessResult ignored = await new ProcessRunner().RunAsync(request with { FileName = echo, Arguments = ["x"] }, Ct);
        Assert.Equal(ProcessOutcome.Exited, ignored.Outcome);
    }
}
