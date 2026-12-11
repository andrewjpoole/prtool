using System.Diagnostics;
using PrTooling.Cli.Tests.Configuration;

namespace PrTooling.Cli.Tests.Llm;

/// <summary>
/// Redaction-spec test 39, the credential canary (threat model T-CR-1, T-CR-2, T-CR-5), for the
/// <c>llm ping</c> path (M0-plan WI-08 (b)). Fresh random canaries are set as GH_TOKEN and as two
/// ANTHROPIC_CUSTOM_HEADERS values. The header canaries must appear only in the headers of the
/// authenticated requests to the allowlisted host; GH_TOKEN must appear nowhere and is never read.
/// Checked sinks: stdout, stderr, every span from any ActivitySource (System.Net.Http included), every
/// request's method, URI and body, the probe's headers, files under the test tree, and .squad/.
/// The response cache, debug captures and egress audit do not exist until WI-09. Extending this test
/// (redaction-spec test 39, the credential canary) to those outputs is WI-09 work, tracked in the M0 plan.
/// It is not WI-09's test 38, which plants source values rather than credentials.
/// </summary>
public sealed class CredentialCanaryTests
{
    public static TheoryData<string> Scenarios { get; } = new(
        "success",
        "401",
        "timeout",
        "malformed ANTHROPIC_CUSTOM_HEADERS",
        "redirect to a non-allowlisted host");

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task Header_canaries_appear_only_on_authenticated_requests_and_GH_TOKEN_nowhere(string scenario)
    {
        using var tree = new ConfigTestTree();
        tree.WriteSolutionConfig(ConfigTestTree.OnlyHosts);
        string ghToken = Ping.Canary("gh");
        string first = Ping.Canary("h1");
        string second = Ping.Canary("h2");
        (Dictionary<string, string?> env, FakeLlmHandler handler, TimeSpan? timeout) = scenario == "success"
            ? (Ping.Environment(first), FakeLlmHandler.Ok(), (TimeSpan?)null)
            : LlmPingCommandTests.Scenario(scenario, first);
        if (scenario != "malformed ANTHROPIC_CUSTOM_HEADERS")
        {
            env["ANTHROPIC_CUSTOM_HEADERS"] = $"{Ping.HeaderName}: {first}\n{Ping.SecondHeaderName}: {second}";
        }
        else
        {
            env["ANTHROPIC_CUSTOM_HEADERS"] = $"{Ping.HeaderName}: {first}\n{Ping.SecondHeaderName} {second}";
        }

        env["GH_TOKEN"] = ghToken;
        string[] canaries = [ghToken, first, second];
        string[] filesBefore = Files(tree.Root);

        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                lock (spans)
                {
                    spans.Add(a);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        PingRun run = await Ping.RunAsync(tree, handler, env, options: Ping.Fast(timeout));

        int expectedExit = scenario switch
        {
            "success" => 0,
            "redirect to a non-allowlisted host" => 2,
            _ => 3,
        };
        Assert.Equal(expectedExit, run.ExitCode);
        Assert.DoesNotContain("GH_TOKEN", run.VariablesRead);

        foreach (string canary in canaries)
        {
            Assert.DoesNotContain(canary, run.Stdout, StringComparison.Ordinal);
            Assert.DoesNotContain(canary, run.Stderr, StringComparison.Ordinal);
            lock (spans)
            {
                Assert.All(spans, s => Assert.DoesNotContain(canary, SpanText(s), StringComparison.Ordinal));
            }

            Assert.All(handler.Requests, r => Assert.DoesNotContain(canary, r.NonHeaderText, StringComparison.Ordinal));
            Assert.All(Files(tree.Root), f => Assert.DoesNotContain(canary, File.ReadAllText(f), StringComparison.Ordinal));
            Assert.All(SquadFiles(), f => Assert.DoesNotContain(canary, File.ReadAllText(f), StringComparison.Ordinal));
        }

        Assert.Equal(filesBefore, Files(tree.Root));
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal("gateway.example.net", r.Uri.Host);
            Assert.DoesNotContain(ghToken, r.HeadersText, StringComparison.Ordinal);
            bool authenticated = r.Method == HttpMethod.Post;
            Assert.Equal(authenticated, r.HeadersText.Contains($"{Ping.HeaderName}: {first}", StringComparison.Ordinal));
            Assert.Equal(authenticated, r.HeadersText.Contains($"{Ping.SecondHeaderName}: {second}", StringComparison.Ordinal));
        });

        if (scenario == "malformed ANTHROPIC_CUSTOM_HEADERS")
        {
            Assert.Empty(handler.Requests);
            Assert.Contains("ANTHROPIC_CUSTOM_HEADERS is malformed", run.Stderr, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(handler.Requests, r => r.Method == HttpMethod.Post);
        }
    }

    private static string SpanText(Activity span) =>
        string.Join("\n", span.TagObjects.Select(t => $"{t.Key}={t.Value}")
            .Concat(span.Events.SelectMany(e => e.Tags.Select(t => $"{e.Name}:{t.Key}={t.Value}")))
            .Concat(span.Baggage.Select(b => $"{b.Key}={b.Value}"))
            .Append(span.DisplayName)
            .Append(span.StatusDescription ?? string.Empty));

    private static string[] Files(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();

    private static IEnumerable<string> SquadFiles()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "PrTooling.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        string squad = Path.Combine(directory ?? throw new InvalidOperationException("solution root not found"), ".squad");
        return Directory.Exists(squad)
            ? Directory.EnumerateFiles(squad, "*", SearchOption.AllDirectories).Where(f => new FileInfo(f).Length < 4 * 1024 * 1024)
            : [];
    }
}
