using System.Net;
using System.Security.Cryptography;
using System.Text;
using PrTooling.Cli.Tests.Configuration;
using PrTooling.Llm;
using PrTooling.Redaction;

namespace PrTooling.Cli.Tests.Llm;

/// <summary>Synthetic values and fakes for <c>llm ping</c> tests. No request leaves the process.</summary>
internal static class Ping
{
    public const string Model = "model-under-test";
    public const string HeaderName = "x-gateway-key";
    public const string SecondHeaderName = "x-gateway-team";

    public const string ValidResponse = """
        {"id":"msg_1","type":"message","role":"assistant","model":"model-under-test",
         "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
         "usage":{"input_tokens":12,"output_tokens":3}}
        """;

    public static string Canary(string label) => $"canary-{label}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";

    public static Dictionary<string, string?> Environment(string headerValue, string baseUrl = "https://gateway.example.net") => new(StringComparer.Ordinal)
    {
        [LlmEnvironment.BaseUrlVariable] = baseUrl,
        [LlmEnvironment.CustomHeadersVariable] = $"{HeaderName}: {headerValue}",
        [LlmEnvironment.ModelVariable] = Model,
    };

    public static LlmClientOptions Fast(TimeSpan? attemptTimeout = null) => new()
    {
        Delay = (_, _) => Task.CompletedTask,
        AttemptTimeout = attemptTimeout ?? TimeSpan.FromSeconds(10),
    };

    public static async Task<PingRun> RunAsync(
        ConfigTestTree tree,
        FakeLlmHandler handler,
        IReadOnlyDictionary<string, string?> environment,
        IPingRedactorSource? redactors = null,
        LlmClientOptions? options = null,
        string? currentDirectory = null)
    {
        var read = new List<string>();
        CliHost host = tree.Host(new FakeProcessRunner(), currentDirectory) with
        {
            LlmHandler = () => handler,
            PingRedactors = redactors ?? new TestPingRedactors(),
            LlmOptions = options ?? Fast(),
        };
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exitCode = await CliApp.RunAsync(["llm", "ping"], output, error, name =>
        {
            read.Add(name);
            return environment.GetValueOrDefault(name);
        }, host);

        return new PingRun(exitCode, output.ToString(), error.ToString(), read);
    }
}

internal sealed record PingRun(int ExitCode, string Stdout, string Stderr, IReadOnlyList<string> VariablesRead)
{
    public string[] ErrorLines => Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();
}

/// <summary>
/// Test stand-in for the WI-07s-a factory: builds a term-less <see cref="Redactor"/> from the key it is
/// given (test projects may construct Redactor). It records how often it was asked.
/// </summary>
internal sealed class TestPingRedactors : IPingRedactorSource
{
    public int Calls { get; private set; }

    public IRedactor Create(RedactionKey key)
    {
        Calls++;
        return new Redactor(key);
    }
}

/// <summary>A redactor that always fails (redaction-spec test 37 shape): nothing may be sent.</summary>
internal sealed class FailingRedactors : IPingRedactorSource
{
    public IRedactor Create(RedactionKey key) => new Failing();

    private sealed class Failing : IRedactor
    {
        public RedactedText Redact(string text, RedactionContext context) => throw new RedactionException("injected fault");

        public IReadOnlyList<RedactionRecord> Scan(string text, RedactionContext context) => throw new RedactionException("injected fault");

        public ExcludedDiff ExcludeFiles(string diff, IReadOnlySet<string>? excludedPaths = null, IReadOnlySet<string>? clearedPaths = null) =>
            throw new RedactionException("injected fault");
    }
}

/// <summary>Captured outbound request: every byte that would have left the machine.</summary>
internal sealed record SentRequest(HttpMethod Method, Uri Uri, IReadOnlyList<KeyValuePair<string, string>> Headers, string Body)
{
    public string HeadersText => string.Join("\n", Headers.Select(h => h.Key + ": " + h.Value));

    public string NonHeaderText => $"{Method} {Uri} {Body}";
}

/// <summary>
/// Fake gateway. HEAD (the probe) answers 200 unless <c>probe</c> says otherwise; each POST is answered by
/// <c>respond(postNumber, cancellationToken)</c>.
/// </summary>
internal sealed class FakeLlmHandler(Func<int, CancellationToken, Task<HttpResponseMessage>> respond, Func<HttpResponseMessage>? probe = null) : HttpMessageHandler
{
    private int _posts;

    public List<SentRequest> Requests { get; } = [];

    public static FakeLlmHandler Answering(Func<int, HttpResponseMessage> respond) => new((n, _) => Task.FromResult(respond(n)));

    public static FakeLlmHandler Ok() => Answering(_ => Json(ValidResponseBody()));

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(int status) => new((HttpStatusCode)status) { Content = new StringContent(string.Empty) };

    private static string ValidResponseBody() => Ping.ValidResponse;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, System.Net.Http.Headers.HeaderStringValues> header in request.Headers.NonValidated)
        {
            headers.AddRange(header.Value.Select(v => new KeyValuePair<string, string>(header.Key, v)));
        }

        string body = string.Empty;
        if (request.Content is not null)
        {
            foreach (KeyValuePair<string, IEnumerable<string>> header in request.Content.Headers)
            {
                headers.AddRange(header.Value.Select(v => new KeyValuePair<string, string>(header.Key, v)));
            }

            body = await request.Content.ReadAsStringAsync(cancellationToken);
        }

        Requests.Add(new SentRequest(request.Method, request.RequestUri!, headers, body));
        if (request.Method == HttpMethod.Head)
        {
            return probe?.Invoke() ?? Status(200);
        }

        return await respond(Interlocked.Increment(ref _posts), cancellationToken);
    }
}
