using System.Text.Json;
using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests.Llm;

/// <summary>
/// M0-plan WI-08 (a), (a2): <c>prtool llm ping</c> at command level, through the WI-05 configuration
/// loader and a fake HTTP handler. Every failure is one line, with no stack trace and no header content,
/// and configuration failures send nothing.
/// </summary>
public sealed class LlmPingCommandTests
{
    [Fact]
    public async Task A_file_with_only_llm_allowedHosts_passes_and_ping_succeeds()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyHosts);
        string secret = Ping.Canary("ok");
        var handler = FakeLlmHandler.Ok();
        var redactors = new TestPingRedactors();

        PingRun run = await Ping.RunAsync(tree, handler, Ping.Environment(secret), redactors);

        Assert.Equal(0, run.ExitCode);
        Assert.Matches(@"^ok: llm ping model=model-under-test latency=\d+ ms tokens\.input=12 tokens\.output=3\r?\n$", run.Stdout);
        string[] lines = run.ErrorLines;
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("prtool: config ", lines[0], StringComparison.Ordinal);
        Assert.Contains("llm.allowedHosts=[gateway.example.net]", lines[0], StringComparison.Ordinal);
        Assert.Equal("prtool: ANTHROPIC_BASE_URL present (host on llm.allowedHosts), ANTHROPIC_CUSTOM_HEADERS present, model model-under-test", lines[1]);
        Assert.Equal("prtool: LLM gateway reachable (HTTP 200, no credentials sent)", lines[2]);
        Assert.Equal(1, redactors.Calls);

        Assert.Equal(2, handler.Requests.Count);
        SentRequest probe = handler.Requests[0];
        SentRequest post = handler.Requests[1];
        Assert.Equal(HttpMethod.Head, probe.Method);
        Assert.DoesNotContain(secret, probe.HeadersText, StringComparison.Ordinal);
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.Equal(new Uri("https://gateway.example.net/v1/messages"), post.Uri);
        Assert.Contains($"{Ping.HeaderName}: {secret}", post.HeadersText, StringComparison.Ordinal);
        using JsonDocument body = JsonDocument.Parse(post.Body);
        Assert.Equal(LlmPingCommand.PingPrompt, body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal(LlmPingCommand.PingMaxOutputTokens, body.RootElement.GetProperty("max_tokens").GetInt32());
    }

    /// <summary>(a2) one row per configuration case: each exits 2 before any request and names the key.</summary>
    public static TheoryData<string, string> ConfigurationRows { get; } = new()
    {
        { "llm.allowedHosts missing (file has only allowedRepositories)", ConfigTestTree.OnlyRepositories },
        { "llm.allowedHosts empty", """{ "llm": { "allowedHosts": [] } }""" },
        { "llm.allowedHosts holds a URL, not a hostname", """{ "llm": { "allowedHosts": ["https://gateway.example.net"] } }""" },
        { "llm.allowedHosts holds a host:port", """{ "llm": { "allowedHosts": ["gateway.example.net:443"] } }""" },
        { "llm.allowedHosts holds the template placeholder", """{ "llm": { "allowedHosts": ["llm-gateway.example.com"] } }""" },
    };

    [Theory]
    [MemberData(nameof(ConfigurationRows))]
    public async Task Configuration_failures_exit_2_before_any_request_and_name_the_key(string rule, string json)
    {
        _ = rule;
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(json);
        var handler = FakeLlmHandler.Ok();
        var redactors = new TestPingRedactors();

        PingRun run = await Ping.RunAsync(tree, handler, Ping.Environment(Ping.Canary("c")), redactors);

        Assert.Equal(2, run.ExitCode);
        string line = Assert.Single(run.ErrorLines);
        Assert.Contains("llm.allowedHosts", line, StringComparison.Ordinal);
        Assert.Contains("prtool.example.json", line, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
        Assert.Equal(0, redactors.Calls);
        Assert.DoesNotContain(run.VariablesRead, v => v.StartsWith("ANTHROPIC_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_missing_file_exits_2_and_a_planted_file_in_the_current_directory_is_ignored()
    {
        using var tree = new ConfigTestTree();
        string checkout = tree.CreatePlantedCheckout();
        var handler = FakeLlmHandler.Ok();

        PingRun run = await Ping.RunAsync(tree, handler, Ping.Environment(Ping.Canary("c"), "https://planted.example.net"), currentDirectory: checkout);

        Assert.Equal(2, run.ExitCode);
        Assert.DoesNotContain("planted", run.Stderr, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Without_the_WI07s_a_factory_ping_fails_closed_and_sends_nothing()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyHosts);
        var handler = FakeLlmHandler.Ok();

        PingRun run = await Ping.RunAsync(tree, handler, Ping.Environment(Ping.Canary("p")), PendingPingRedactorSource.Instance);

        Assert.Equal(3, run.ExitCode);
        Assert.Equal(PendingPingRedactorSource.Message, run.ErrorLines[^1]);
        Assert.Empty(handler.Requests);
        Assert.Equal(string.Empty, run.Stdout);
    }

    [Fact]
    public async Task An_unexpected_exception_is_one_line_that_quotes_nothing()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyHosts);
        string secret = Ping.Canary("boom");
        var handler = new FakeLlmHandler((_, _) => throw new InvalidOperationException($"request to gateway.example.net with {secret}"));

        PingRun run = await Ping.RunAsync(tree, handler, Ping.Environment(secret));

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("error: llm ping failed unexpectedly; no details are printed because they could hold request data.", run.ErrorLines[^1]);
        Assert.DoesNotContain(secret, run.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", run.Stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Production_wiring_uses_the_pending_source_until_WI07s_a()
    {
        // WI-08 (g) is pending: when WI-07s-a lands, this becomes "CliHost.Default uses the factory".
        Assert.Same(PendingPingRedactorSource.Instance, CliHost.Default.PingRedactors);
    }

    [Fact]
    public async Task A_redactor_fault_sends_nothing()
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyHosts);
        var handler = FakeLlmHandler.Ok();

        PingRun run = await Ping.RunAsync(tree, handler, Ping.Environment(Ping.Canary("f")), new FailingRedactors());

        Assert.Equal(3, run.ExitCode);
        Assert.Equal("error: the redactor failed on the ping prompt; nothing was sent.", run.ErrorLines[^1]);
        Assert.Empty(handler.Requests);
    }

    /// <summary>(a) one row per failure: environment, policy and gateway. Expected exit code and request count.</summary>
    public static TheoryData<string, int, int> FailureRows { get; } = new()
    {
        { "missing ANTHROPIC_BASE_URL", 3, 0 },
        { "missing ANTHROPIC_CUSTOM_HEADERS", 3, 0 },
        { "malformed ANTHROPIC_CUSTOM_HEADERS", 3, 0 },
        { "plain http to a non-loopback host", 2, 0 },
        { "host not on llm.allowedHosts", 2, 0 },
        { "missing model", 3, 0 },
        { "401", 3, 2 },
        { "429 with retry", 3, 4 },
        { "timeout", 3, 2 },
        { "unreachable host", 3, 1 },
        { "redirect to a non-allowlisted host", 2, 2 },
        { "malformed response", 3, 2 },
    };

    [Theory]
    [MemberData(nameof(FailureRows))]
    public async Task Failures_are_one_actionable_line_without_a_stack_trace_or_header_content(string rule, int exitCode, int requests)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyHosts);
        string secret = Ping.Canary("fail");
        (Dictionary<string, string?> env, FakeLlmHandler handler, TimeSpan? timeout) = Scenario(rule, secret);

        PingRun run = await Ping.RunAsync(tree, handler, env, options: Ping.Fast(timeout));

        Assert.Equal(exitCode, run.ExitCode);
        Assert.Equal(requests, handler.Requests.Count);
        Assert.Equal(string.Empty, run.Stdout);
        string last = run.ErrorLines[^1];
        Assert.StartsWith("error: ", last, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, run.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain(Ping.HeaderName, run.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", run.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", run.Stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("elsewhere.example.org", run.Stderr, StringComparison.Ordinal);
        Assert.All(handler.Requests, r => Assert.Equal("gateway.example.net", r.Uri.Host));
    }

    internal static (Dictionary<string, string?> Env, FakeLlmHandler Handler, TimeSpan? Timeout) Scenario(string rule, string secret)
    {
        Dictionary<string, string?> env = Ping.Environment(secret);
        FakeLlmHandler ok = FakeLlmHandler.Ok();
        switch (rule)
        {
            case "missing ANTHROPIC_BASE_URL":
                env.Remove("ANTHROPIC_BASE_URL");
                return (env, ok, null);
            case "missing ANTHROPIC_CUSTOM_HEADERS":
                env.Remove("ANTHROPIC_CUSTOM_HEADERS");
                return (env, ok, null);
            case "malformed ANTHROPIC_CUSTOM_HEADERS":
                env["ANTHROPIC_CUSTOM_HEADERS"] = $"{Ping.HeaderName} {secret}";
                return (env, ok, null);
            case "plain http to a non-loopback host":
                env["ANTHROPIC_BASE_URL"] = "http://gateway.example.net";
                return (env, ok, null);
            case "host not on llm.allowedHosts":
                env["ANTHROPIC_BASE_URL"] = "https://elsewhere.example.org";
                return (env, ok, null);
            case "missing model":
                env.Remove("ANTHROPIC_MODEL");
                return (env, ok, null);
            case "401":
                return (env, FakeLlmHandler.Answering(_ => FakeLlmHandler.Json($"{{\"error\":\"bad key {secret}\"}}", System.Net.HttpStatusCode.Unauthorized)), null);
            case "429 with retry":
                return (env, FakeLlmHandler.Answering(_ => FakeLlmHandler.Status(429)), null);
            case "timeout":
                return (env, new FakeLlmHandler(async (_, ct) =>
                {
                    await Task.Delay(Timeout.Infinite, ct);
                    throw new InvalidOperationException("unreachable");
                }), TimeSpan.FromMilliseconds(100));
            case "unreachable host":
                return (env, new FakeLlmHandler(
                    (_, _) => throw new HttpRequestException(HttpRequestError.NameResolutionError, $"No such host gateway.example.net {secret}"),
                    () => throw new HttpRequestException(HttpRequestError.NameResolutionError, $"No such host gateway.example.net {secret}")), null);
            case "redirect to a non-allowlisted host":
                return (env, FakeLlmHandler.Answering(_ =>
                {
                    HttpResponseMessage response = FakeLlmHandler.Status(307);
                    response.Headers.Location = new Uri("https://elsewhere.example.org/v1/messages");
                    return response;
                }), null);
            case "malformed response":
                return (env, FakeLlmHandler.Answering(_ => FakeLlmHandler.Json($"{{\"type\":\"error\",\"echo\":\"{secret}\"}}")), null);
            default:
                throw new ArgumentOutOfRangeException(nameof(rule), rule, "unknown scenario");
        }
    }
}
