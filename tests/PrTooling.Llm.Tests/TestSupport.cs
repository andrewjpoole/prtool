using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using PrTooling.Redaction;

namespace PrTooling.Llm.Tests;

/// <summary>Synthetic values for the LLM tests. Credential values are generated at runtime, never literals.</summary>
internal static class TestValues
{
    public const string Host = "gateway.example.net";
    public const string OtherHost = "elsewhere.example.org";
    public const string BaseUrl = "https://gateway.example.net";
    public const string Model = "model-under-test";
    public const string HeaderName = "x-gateway-key";
    public const string SecondHeaderName = "x-gateway-team";

    public static readonly string[] AllowedHosts = [Host];

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A fresh random canary value: it cannot appear anywhere by accident.</summary>
    public static string Canary(string label) => $"canary-{label}-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}";

    public static Dictionary<string, string?> Environment(string headerValue, string? baseUrl = BaseUrl) => new(StringComparer.Ordinal)
    {
        [LlmEnvironment.BaseUrlVariable] = baseUrl,
        [LlmEnvironment.CustomHeadersVariable] = $"{HeaderName}: {headerValue}",
        [LlmEnvironment.ModelVariable] = Model,
    };

    public static LlmSettings Settings(string headerValue, string? baseUrl = BaseUrl, string[]? allowedHosts = null)
    {
        Dictionary<string, string?> env = Environment(headerValue, baseUrl);
        return LlmEnvironment.Read(name => env.GetValueOrDefault(name), allowedHosts ?? AllowedHosts);
    }

    public static RedactedText Prompt(string text = "Say hello.")
    {
        using var key = RedactionKey.FromBytes(new byte[RedactionKey.KeySizeBytes]);
        return new Redactor(key).Redact(text, new RedactionContext(RedactionInputKind.PromptText));
    }

    public static LlmClientOptions NoWait(List<TimeSpan>? delays = null, TimeSpan? attemptTimeout = null) => new()
    {
        Delay = (delay, _) =>
        {
            delays?.Add(delay);
            return Task.CompletedTask;
        },
        AttemptTimeout = attemptTimeout ?? TimeSpan.FromSeconds(10),
    };

    public const string ValidResponse = """
        {"id":"msg_1","type":"message","role":"assistant","model":"model-under-test",
         "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
         "usage":{"input_tokens":12,"output_tokens":3}}
        """;

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    public static HttpResponseMessage Status(int status) => new((HttpStatusCode)status) { Content = new StringContent(string.Empty) };
}

/// <summary>A captured outbound request: everything that would have left the machine.</summary>
internal sealed record CapturedRequest(HttpMethod Method, Uri Uri, IReadOnlyList<KeyValuePair<string, string>> Headers, string Body)
{
    public string HeaderValue(string name) =>
        Headers.Where(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).SingleOrDefault() ?? string.Empty;

    /// <summary>Every byte of the request other than the headers: method, URI and body.</summary>
    public string NonHeaderText => $"{Method} {Uri} {Body}";

    public string AllText => NonHeaderText + string.Join("\n", Headers.Select(h => h.Key + ": " + h.Value));
}

/// <summary>The fake transport: records each request, then answers with <c>respond(request, attemptNumber)</c>.</summary>
internal sealed class FakeHandler(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public List<CapturedRequest> Requests { get; } = [];

    public static FakeHandler Answering(Func<int, HttpResponseMessage> respond) =>
        new((_, attempt, _) => Task.FromResult(respond(attempt)));

    public static FakeHandler Always(Func<HttpResponseMessage> respond) => Answering(_ => respond());

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = new List<KeyValuePair<string, string>>();
        foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers.NonValidated.Select(h => new KeyValuePair<string, IEnumerable<string>>(h.Key, h.Value)))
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

            body = await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }

        Requests.Add(new CapturedRequest(request.Method, request.RequestUri!, headers, body));
        return await respond(request, Requests.Count, cancellationToken).ConfigureAwait(false);
    }
}

internal static class ResponseExtensions
{
    public static HttpResponseMessage WithRetryAfter(this HttpResponseMessage response, TimeSpan delta)
    {
        response.Headers.RetryAfter = new RetryConditionHeaderValue(delta);
        return response;
    }

    /// <summary>
    /// Retry-After in its HTTP-date form (RFC 9110 §10.2.3), added as raw header text so the client sees
    /// what the BCL parses off the wire (IMF-fixdate, whole seconds), not a pre-built typed value.
    /// </summary>
    public static HttpResponseMessage WithRetryAfterDate(this HttpResponseMessage response, DateTimeOffset date)
    {
        Assert.True(response.Headers.TryAddWithoutValidation("Retry-After", date.ToUniversalTime().ToString("r", CultureInfo.InvariantCulture)));
        return response;
    }

    public static HttpResponseMessage WithLocation(this HttpResponseMessage response, string location)
    {
        response.Headers.Location = new Uri(location);
        return response;
    }
}
