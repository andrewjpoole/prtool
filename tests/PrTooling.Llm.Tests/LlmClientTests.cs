using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace PrTooling.Llm.Tests;

/// <summary>
/// WI-08 (a): fake-handler tests of the client: the one retry layer, redirects, timeouts, credential
/// placement, the reachability probe and the production transport settings.
/// </summary>
public sealed class LlmClientTests
{
    private static LlmClient Client(FakeHandler handler, string secret, LlmClientOptions? options = null) =>
        new(TestValues.Settings(secret), handler, options ?? TestValues.NoWait());

    [Fact]
    public async Task A_successful_call_sends_one_request_with_the_credentials_and_returns_the_reply()
    {
        string secret = TestValues.Canary("ok");
        var handler = FakeHandler.Always(() => TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, secret);

        LlmCompletion completion = await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct);

        CapturedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri("https://gateway.example.net/v1/messages"), request.Uri);
        Assert.Equal(secret, request.HeaderValue(TestValues.HeaderName));
        Assert.Equal("2023-06-01", request.HeaderValue("anthropic-version"));
        Assert.StartsWith("application/json", request.HeaderValue("Content-Type"), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, request.NonHeaderText, StringComparison.Ordinal);
        Assert.Equal(("pong", TestValues.Model, 12L, 3L, 1), (completion.Text, completion.Model, completion.InputTokens, completion.OutputTokens, completion.Attempts));
        Assert.DoesNotContain("pong", completion.ToString(), StringComparison.Ordinal);
    }

    /// <summary>RA-2: one row per retryable status, listed independently of the implementation's set.</summary>
    [Theory]
    [InlineData(408)]
    [InlineData(429)]
    [InlineData(503)]
    [InlineData(529)]
    public async Task Retryable_statuses_are_retried_then_succeed(int status)
    {
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Answering(n => n == 1 ? TestValues.Status(status) : TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, TestValues.Canary("r"), TestValues.NoWait(delays));

        LlmCompletion completion = await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(2, completion.Attempts);
        Assert.Equal([TimeSpan.FromSeconds(1)], delays);
    }

    [Fact]
    public void The_retryable_set_has_exactly_the_listed_members() =>
        Assert.True(LlmClient.RetryableStatuses.SetEquals([408, 429, 503, 529]));

    /// <summary>
    /// R1 (ruling 69c18d74, T-EG-4): a 502 or 504 may follow a partly processed upstream call that the
    /// gateway has billed, so each is sent exactly once, like a timed-out attempt.
    /// </summary>
    [Theory]
    [InlineData(502)]
    [InlineData(504)]
    public async Task Bad_gateway_and_gateway_timeout_are_sent_exactly_once(int status)
    {
        string secret = TestValues.Canary("g");
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Answering(n => n == 1 ? TestValues.Status(status) : TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, secret, TestValues.NoWait(delays));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Single(handler.Requests);
        Assert.Empty(delays);
        Assert.Equal(LlmFailureKind.ServerError, ex.Kind);
        Assert.Contains($"HTTP {status}, 1 attempts", ex.Message, StringComparison.Ordinal);
        AssertOneSafeLine(ex, secret);
    }

    /// <summary>RA-2: non-retryable statuses (one per mapped kind), each sent exactly once.</summary>
    [Theory]
    [InlineData(400, LlmFailureKind.Rejected)]
    [InlineData(401, LlmFailureKind.Unauthorized)]
    [InlineData(403, LlmFailureKind.Unauthorized)]
    [InlineData(404, LlmFailureKind.NotFound)]
    [InlineData(409, LlmFailureKind.Rejected)]
    [InlineData(500, LlmFailureKind.ServerError)]
    [InlineData(501, LlmFailureKind.ServerError)]
    [InlineData(201, LlmFailureKind.Rejected)]
    [InlineData(204, LlmFailureKind.Rejected)]
    public async Task Other_statuses_fail_once_with_one_line_and_no_body(int status, LlmFailureKind kind)
    {
        string secret = TestValues.Canary("s");
        var handler = FakeHandler.Always(() => TestValues.Json($"{{\"echo\":\"{secret}\",\"detail\":\"pong\"}}", (HttpStatusCode)status));
        using LlmClient client = Client(handler, secret);

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Single(handler.Requests);
        Assert.Equal(kind, ex.Kind);
        AssertOneSafeLine(ex, secret);
        Assert.DoesNotContain("pong", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Retries_stop_after_two_with_exponential_backoff()
    {
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Always(() => TestValues.Status(503));
        using LlmClient client = Client(handler, TestValues.Canary("x"), TestValues.NoWait(delays));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.ServerError, ex.Kind);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], delays);
        Assert.Contains("3 attempts", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Backoff_doubles_on_each_retry()
    {
        // Three retries separate exponential (1, 2, 4) from linear (1, 2, 3) backoff.
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Always(() => TestValues.Status(503));
        var options = new LlmClientOptions { MaxRetries = 3, Delay = (d, _) => { delays.Add(d); return Task.CompletedTask; } };
        using LlmClient client = Client(handler, TestValues.Canary("x"), options);

        await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], delays);
    }

    [Fact]
    public async Task A_declared_oversize_body_is_refused_without_reading_it()
    {
        var handler = FakeHandler.Always(() =>
        {
            var content = new StreamContent(new ThrowingStream());
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            content.Headers.ContentLength = 2048;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using LlmClient client = Client(handler, TestValues.Canary("big"), new LlmClientOptions { MaxResponseBytes = 1024, Delay = (_, _) => Task.CompletedTask });

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        // A read would throw IOException and be reported as Unreachable.
        Assert.Equal(LlmFailureKind.MalformedResponse, ex.Kind);
    }

    [Fact]
    public async Task Rate_limiting_reports_after_the_retries_are_used()
    {
        var handler = FakeHandler.Always(() => TestValues.Status(429));
        using LlmClient client = Client(handler, TestValues.Canary("x"));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.RateLimited, ex.Kind);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Retry_after_is_honoured_up_to_the_cap()
    {
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Answering(n => n == 1 ? TestValues.Status(429).WithRetryAfter(TimeSpan.FromSeconds(30)) : TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, TestValues.Canary("x"), TestValues.NoWait(delays));

        await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct);

        Assert.Equal([TimeSpan.FromSeconds(30)], delays);
    }

    [Fact]
    public async Task A_retry_after_over_the_cap_ends_the_call_without_waiting()
    {
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Always(() => TestValues.Status(429).WithRetryAfter(TimeSpan.FromSeconds(31)));
        using LlmClient client = Client(handler, TestValues.Canary("x"), TestValues.NoWait(delays));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.RateLimited, ex.Kind);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    /// <summary>
    /// RC-2 (Elrond WI-16 on 3d616d9): the cap applies to every retryable status, not only 429. One row per
    /// member of the retry set; an hour-long Retry-After ends the call after one request, with no wait.
    /// </summary>
    [Theory]
    [InlineData(408, LlmFailureKind.Rejected)]
    [InlineData(429, LlmFailureKind.RateLimited)]
    [InlineData(503, LlmFailureKind.ServerError)]
    [InlineData(529, LlmFailureKind.ServerError)]
    public async Task A_retry_after_over_the_cap_ends_the_call_for_every_retryable_status(int status, LlmFailureKind kind)
    {
        string secret = TestValues.Canary("cap");
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Always(() => TestValues.Status(status).WithRetryAfter(TimeSpan.FromSeconds(3600)));
        using LlmClient client = Client(handler, secret, TestValues.NoWait(delays));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(kind, ex.Kind);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
        AssertOneSafeLine(ex, secret);
    }

    /// <summary>
    /// RC-1: Retry-After in its HTTP-date form. WI-08 ("A Retry-After above a fixed cap ends the call") and
    /// ADR-0001 do not distinguish the two wire forms, so the date form obeys the same cap. The client
    /// reads the real clock (there is no clock seam in src), so a date an hour ahead leaves a wide margin.
    /// </summary>
    [Fact]
    public async Task A_retry_after_date_beyond_the_cap_ends_the_call_without_waiting()
    {
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Always(() => TestValues.Status(503).WithRetryAfterDate(DateTimeOffset.UtcNow.AddHours(1)));
        using LlmClient client = Client(handler, TestValues.Canary("date"), TestValues.NoWait(delays));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.ServerError, ex.Kind);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    /// <summary>
    /// RC-1: a date within the cap is waited for. The header carries whole seconds, so a date 20 s ahead
    /// gives a wait in (19 s, 20 s] less the elapsed time; the lower bound of 10 s tolerates a slow host and
    /// still separates it from the 1 s backoff and from zero (the sign of date - now flipped and clamped).
    /// </summary>
    [Fact]
    public async Task A_retry_after_date_within_the_cap_is_waited_for()
    {
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Answering(n => n == 1
            ? TestValues.Status(503).WithRetryAfterDate(DateTimeOffset.UtcNow.AddSeconds(20))
            : TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, TestValues.Canary("date"), TestValues.NoWait(delays));

        LlmCompletion completion = await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct);

        Assert.Equal(2, completion.Attempts);
        TimeSpan wait = Assert.Single(delays);
        Assert.InRange(wait, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20));
    }

    /// <summary>
    /// RC-1: a date in the past. The plan and ADR-0001 are silent on it; RFC 9110 gives no meaning beyond
    /// "retry after this time", which has already passed. Pinned as the code behaves today: it is under the
    /// cap, so the call is retried at once with a wait of exactly zero (never a negative TimeSpan, which
    /// Task.Delay would reject with a non-LlmException). This is the fail-safe reading: the retry set holds
    /// only statuses that say the request was not processed (so no double billing, T-EG-4), the number of
    /// retries stays bounded at 2, and nothing waits longer than the cap.
    /// </summary>
    [Fact]
    public async Task A_retry_after_date_in_the_past_is_retried_without_waiting()
    {
        var delays = new List<TimeSpan>();
        var handler = FakeHandler.Answering(n => n == 1
            ? TestValues.Status(503).WithRetryAfterDate(DateTimeOffset.UtcNow.AddHours(-1))
            : TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, TestValues.Canary("date"), TestValues.NoWait(delays));

        LlmCompletion completion = await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct);

        Assert.Equal(2, completion.Attempts);
        Assert.Equal([TimeSpan.Zero], delays);
    }

    /// <summary>
    /// RC-4: the production limits, written as literals so a change to a constant or default fails here.
    /// The CLI uses <see cref="LlmClientOptions.Default"/> and <see cref="LlmHttp.CreatePrimaryHandler"/>
    /// (CliHost). Ruling A1's worst-case budget and Faramir's "cut at 4 MiB" rely on these values.
    /// </summary>
    [Fact]
    public void The_production_limits_are_the_documented_values()
    {
        LlmClientOptions defaults = LlmClientOptions.Default;
        using SocketsHttpHandler handler = LlmHttp.CreatePrimaryHandler();

        Assert.Equal(16384, GatewayCredentials.MaxTotalLength);
        Assert.Equal(32, GatewayCredentials.MaxHeaders);
        Assert.Equal(4194304, defaults.MaxResponseBytes);
        Assert.Equal(TimeSpan.FromSeconds(100), defaults.AttemptTimeout);
        Assert.Equal(TimeSpan.FromSeconds(15), handler.ConnectTimeout);
        Assert.Equal(2, defaults.MaxRetries);
        Assert.Equal(TimeSpan.FromSeconds(1), defaults.BaseBackoff);
        Assert.Equal(TimeSpan.FromSeconds(30), defaults.MaxRetryAfter);
    }

    [Fact]
    public async Task A_timeout_is_one_line_and_is_not_retried()
    {
        string secret = TestValues.Canary("t");
        var handler = new FakeHandler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });
        using LlmClient client = Client(handler, secret, TestValues.NoWait(attemptTimeout: TimeSpan.FromMilliseconds(100)));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.Timeout, ex.Kind);
        Assert.Single(handler.Requests);
        AssertOneSafeLine(ex, secret);
    }

    [Fact]
    public async Task A_caller_cancellation_is_not_reported_as_a_timeout()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var handler = new FakeHandler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });
        using LlmClient client = Client(handler, TestValues.Canary("c"));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.CompleteAsync(TestValues.Prompt(), 16, cancelled.Token));
    }

    [Fact]
    public async Task A_connection_failure_is_retried()
    {
        var handler = new FakeHandler((_, n, _) => n == 1
            ? throw new HttpRequestException(HttpRequestError.ConnectionError, "connect failed")
            : Task.FromResult(TestValues.Json(TestValues.ValidResponse)));
        using LlmClient client = Client(handler, TestValues.Canary("c"));

        LlmCompletion completion = await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct);

        Assert.Equal(2, completion.Attempts);
    }

    /// <summary>RA-2: transport errors other than a connection failure may have reached the gateway, so they are not retried.</summary>
    [Theory]
    [InlineData(HttpRequestError.NameResolutionError)]
    [InlineData(HttpRequestError.SecureConnectionError)]
    [InlineData(HttpRequestError.ResponseEnded)]
    [InlineData(HttpRequestError.Unknown)]
    public async Task Other_transport_errors_are_unreachable_and_not_retried(HttpRequestError error)
    {
        string secret = TestValues.Canary("u");
        var handler = new FakeHandler((_, _, _) => throw new HttpRequestException(error, $"failed for {TestValues.Host} with {secret}"));
        using LlmClient client = Client(handler, secret);

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.Unreachable, ex.Kind);
        Assert.Single(handler.Requests);
        AssertOneSafeLine(ex, secret);
    }

    [Fact]
    public async Task Persistent_connection_failures_end_as_unreachable_after_the_retries()
    {
        var handler = new FakeHandler((_, _, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "connect failed"));
        using LlmClient client = Client(handler, TestValues.Canary("c"));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.Unreachable, ex.Kind);
        Assert.Equal(3, handler.Requests.Count);
    }

    /// <summary>RA-2: one row per redirect status (and the unassigned 3xx codes). Nothing is sent to the Location.</summary>
    [Theory]
    [InlineData(300)]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(304)]
    [InlineData(305)]
    [InlineData(307)]
    [InlineData(308)]
    [InlineData(399)]
    public async Task Redirects_are_refused_and_nothing_is_sent_to_the_new_location(int status)
    {
        string secret = TestValues.Canary("redirect");
        var handler = FakeHandler.Always(() => TestValues.Status(status).WithLocation($"https://{TestValues.OtherHost}/v1/messages"));
        using LlmClient client = Client(handler, secret);

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.Refused, ex.Kind);
        Assert.True(ex.IsPolicyRefusal);
        CapturedRequest only = Assert.Single(handler.Requests);
        Assert.Equal(TestValues.Host, only.Uri.Host);
        AssertOneSafeLine(ex, secret);
        Assert.DoesNotContain(TestValues.OtherHost, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(299, false)]
    [InlineData(300, true)]
    [InlineData(399, true)]
    [InlineData(400, false)]
    public void Every_3xx_is_a_redirect(int status, bool expected) =>
        Assert.Equal(expected, GatewayGuardHandler.IsRedirect((HttpStatusCode)status));

    [Theory]
    [InlineData("https://elsewhere.example.org/v1/messages")]
    [InlineData("http://gateway.example.net/v1/messages")]
    [InlineData("https://user@gateway.example.net/v1/messages")]
    public async Task The_guard_refuses_a_request_to_any_other_target_before_attaching_credentials(string target)
    {
        // The client only builds requests from the validated base URL, so this exercises the guard directly.
        string secret = TestValues.Canary("guard");
        var inner = FakeHandler.Always(() => TestValues.Json(TestValues.ValidResponse));
        using var invoker = new HttpMessageInvoker(new GatewayGuardHandler(
            new HashSet<string>(TestValues.AllowedHosts, StringComparer.OrdinalIgnoreCase),
            GatewayCredentials.Parse($"{TestValues.HeaderName}: {secret}")!,
            inner));
        using var request = new HttpRequestMessage(HttpMethod.Post, target);
        request.Options.Set(GatewayGuardHandler.Authenticated, true);

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => invoker.SendAsync(request, TestValues.Ct));

        Assert.Equal(LlmFailureKind.Refused, ex.Kind);
        Assert.Empty(inner.Requests);
        Assert.False(request.Headers.Contains(TestValues.HeaderName));
    }

    [Fact]
    public async Task The_guard_attaches_no_credentials_to_an_unmarked_request()
    {
        string secret = TestValues.Canary("probe");
        var inner = FakeHandler.Always(() => TestValues.Status(200));
        using var invoker = new HttpMessageInvoker(new GatewayGuardHandler(
            new HashSet<string>(TestValues.AllowedHosts, StringComparer.OrdinalIgnoreCase),
            GatewayCredentials.Parse($"{TestValues.HeaderName}: {secret}")!,
            inner));
        using var request = new HttpRequestMessage(HttpMethod.Head, TestValues.BaseUrl);

        using HttpResponseMessage response = await invoker.SendAsync(request, TestValues.Ct);

        Assert.DoesNotContain(secret, Assert.Single(inner.Requests).AllText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(302)]
    [InlineData(401)]
    [InlineData(404)]
    public async Task The_probe_is_one_head_request_without_credentials_and_any_status_is_reachable(int status)
    {
        string secret = TestValues.Canary("probe");
        var handler = FakeHandler.Always(() => TestValues.Status(status).WithLocation($"https://{TestValues.OtherHost}/"));
        using LlmClient client = Client(handler, secret);

        Assert.Equal(status, await client.ProbeAsync(TestValues.Ct));

        CapturedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Head, request.Method);
        Assert.Equal(new Uri(TestValues.BaseUrl), request.Uri);
        Assert.DoesNotContain(secret, request.AllText, StringComparison.Ordinal);
        Assert.Equal(string.Empty, request.Body);
    }

    [Fact]
    public async Task The_probe_reports_unreachable_and_timeout()
    {
        var unreachable = new FakeHandler((_, _, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "connect failed"));
        using LlmClient a = Client(unreachable, TestValues.Canary("p"));
        Assert.Equal(LlmFailureKind.Unreachable, (await Assert.ThrowsAsync<LlmException>(() => a.ProbeAsync(TestValues.Ct))).Kind);
        Assert.Single(unreachable.Requests);

        var slow = new FakeHandler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        });
        using LlmClient b = Client(slow, TestValues.Canary("p"), TestValues.NoWait(attemptTimeout: TimeSpan.FromMilliseconds(100)));
        Assert.Equal(LlmFailureKind.Timeout, (await Assert.ThrowsAsync<LlmException>(() => b.ProbeAsync(TestValues.Ct))).Kind);
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task A_200_that_is_not_json_is_malformed(string? mediaType)
    {
        var handler = FakeHandler.Always(() =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(TestValues.ValidResponse)) };
            response.Content.Headers.ContentType = mediaType is null ? null : new MediaTypeHeaderValue(mediaType);
            return response;
        });
        using LlmClient client = Client(handler, TestValues.Canary("m"));

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.MalformedResponse, ex.Kind);
    }

    [Fact]
    public async Task A_200_with_media_type_parameters_or_other_case_is_json()
    {
        var handler = FakeHandler.Always(() =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(TestValues.ValidResponse)) };
            response.Content.Headers.ContentType = MediaTypeHeaderValue.Parse("Application/JSON; charset=utf-8");
            return response;
        });
        using LlmClient client = Client(handler, TestValues.Canary("m"));

        Assert.Equal("pong", (await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct)).Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_oversize_body_is_refused_with_or_without_a_content_length(bool declareLength)
    {
        const int Max = 1024;
        string padded = TestValues.ValidResponse.Replace("\"pong\"", "\"" + new string('p', Max) + "\"", StringComparison.Ordinal);
        var handler = FakeHandler.Always(() =>
        {
            HttpContent content = declareLength
                ? new ByteArrayContent(Encoding.UTF8.GetBytes(padded))
                : new StreamContent(new UnknownLengthStream(Encoding.UTF8.GetBytes(padded)));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using LlmClient client = Client(handler, TestValues.Canary("big"), new LlmClientOptions { MaxResponseBytes = Max, Delay = (_, _) => Task.CompletedTask });

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Assert.Equal(LlmFailureKind.MalformedResponse, ex.Kind);
    }

    [Fact]
    public async Task A_body_of_exactly_the_limit_is_read()
    {
        byte[] body = Encoding.UTF8.GetBytes(TestValues.ValidResponse);
        var handler = FakeHandler.Always(() => TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, TestValues.Canary("edge"), new LlmClientOptions { MaxResponseBytes = body.Length, Delay = (_, _) => Task.CompletedTask });

        Assert.Equal("pong", (await client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct)).Text);
    }

    [Fact]
    public void The_production_transport_never_follows_redirects_sends_no_cookies_and_keeps_tls_validation()
    {
        using SocketsHttpHandler handler = LlmHttp.CreatePrimaryHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Null(handler.SslOptions.RemoteCertificateValidationCallback);
        Assert.Null(handler.SslOptions.LocalCertificateSelectionCallback);
    }

    [Fact]
    public void The_production_transport_ignores_proxies_and_injects_no_trace_context()
    {
        // Faramir WI-08 B1 and A2. The real-socket check is in ProxyIsolationTests.
        using SocketsHttpHandler handler = LlmHttp.CreatePrimaryHandler();

        Assert.False(handler.UseProxy);
        Assert.Null(handler.Proxy);

        using Activity activity = new Activity("propagation-probe").SetIdFormat(ActivityIdFormat.W3C).AddBaggage("probe", "value").Start();
        var injected = new List<string>();
        Assert.NotNull(handler.ActivityHeadersPropagator);
        handler.ActivityHeadersPropagator.Inject(activity, carrier: null, (_, name, _) => injected.Add(name));
        Assert.Empty(injected);
    }

    [Fact]
    public async Task The_production_transport_does_not_follow_a_real_redirect_to_another_host()
    {
        // RA-4: verified in the consuming engine. A loopback "gateway" answers 302 with a Location on a
        // different host (localhost). With AllowAutoRedirect=true SocketsHttpHandler would connect there,
        // with the custom headers. The second listener must see no connection.
        using var target = new TcpListener(IPAddress.IPv6Any, 0);
        target.Server.DualMode = true;
        target.Start();
        int targetPort = ((IPEndPoint)target.LocalEndpoint).Port;
        int targetConnections = 0;
        Task targetLoop = AcceptAllAsync(target, () => Interlocked.Increment(ref targetConnections));

        using var gateway = new TcpListener(IPAddress.Loopback, 0);
        gateway.Start();
        int gatewayPort = ((IPEndPoint)gateway.LocalEndpoint).Port;
        Task gatewayLoop = ServeOnceAsync(gateway, $"HTTP/1.1 302 Found\r\nLocation: http://localhost:{targetPort}/v1/messages\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");

        string secret = TestValues.Canary("real");
        LlmSettings settings = TestValues.Settings(secret, $"http://127.0.0.1:{gatewayPort}", ["127.0.0.1"]);
        using var client = new LlmClient(settings, LlmHttp.CreatePrimaryHandler(), TestValues.NoWait());

        LlmException ex = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));
        await gatewayLoop.WaitAsync(TimeSpan.FromSeconds(10), TestValues.Ct);
        await Task.Delay(200, TestValues.Ct);

        Assert.Equal(LlmFailureKind.Refused, ex.Kind);
        Assert.Equal(0, Volatile.Read(ref targetConnections));
        target.Stop();
        await Task.WhenAny(targetLoop, Task.Delay(1000, TestValues.Ct));
    }

    [Fact]
    public async Task The_span_carries_model_and_tokens_but_no_headers_prompt_or_reply()
    {
        string secret = TestValues.Canary("span");
        string promptMarker = TestValues.Canary("prompt");
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == LlmTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);
        var handler = FakeHandler.Answering(n => n == 1 ? TestValues.Status(503) : TestValues.Json(TestValues.ValidResponse));
        using LlmClient client = Client(handler, secret);

        await client.CompleteAsync(TestValues.Prompt(promptMarker), 16, TestValues.Ct);

        Activity span = Assert.Single(activities, a => a.OperationName == "llm.chat");
        Assert.Equal(TestValues.Model, span.GetTagItem("gen_ai.request.model"));
        Assert.Equal(12L, span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Equal(3L, span.GetTagItem("gen_ai.usage.output_tokens"));
        Assert.Equal(2, span.GetTagItem("prtool.llm.attempts"));
        string everything = SpanText(span);
        Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
        Assert.DoesNotContain(promptMarker, everything, StringComparison.Ordinal);
        Assert.DoesNotContain("pong", everything, StringComparison.Ordinal);
        Assert.DoesNotContain(TestValues.Host, everything, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_span_records_only_the_failure_kind()
    {
        string secret = TestValues.Canary("span");
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == LlmTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);
        var handler = FakeHandler.Always(() => TestValues.Status(401));
        using LlmClient client = Client(handler, secret);

        await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(TestValues.Prompt(), 16, TestValues.Ct));

        Activity span = Assert.Single(activities, a => a.OperationName == "llm.chat");
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(nameof(LlmFailureKind.Unauthorized), span.StatusDescription);
        Assert.Equal(nameof(LlmFailureKind.Unauthorized), span.GetTagItem("error.type"));
        Assert.DoesNotContain(secret, SpanText(span), StringComparison.Ordinal);
    }

    internal static string SpanText(Activity span) =>
        string.Join("\n", span.TagObjects.Select(t => $"{t.Key}={t.Value}")
            .Concat(span.Events.SelectMany(e => e.Tags.Select(t => $"{e.Name}:{t.Key}={t.Value}")))
            .Append(span.DisplayName)
            .Append(span.StatusDescription ?? string.Empty));

    private static void AssertOneSafeLine(LlmException ex, string secret)
    {
        Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', ex.Message);
        Assert.DoesNotContain(" at ", ex.Message, StringComparison.Ordinal);
        Assert.StartsWith("error: ", ex.Message, StringComparison.Ordinal);
        Assert.Null(ex.InnerException);
    }

    private static async Task AcceptAllAsync(TcpListener listener, Action onConnection)
    {
        try
        {
            while (true)
            {
                using TcpClient connection = await listener.AcceptTcpClientAsync();
                onConnection();
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or InvalidOperationException)
        {
            // Listener stopped.
        }
    }

    private static async Task ServeOnceAsync(TcpListener listener, string response)
    {
        using TcpClient connection = await listener.AcceptTcpClientAsync();
        NetworkStream stream = connection.GetStream();
        var buffer = new byte[64 * 1024];
        var received = new StringBuilder();
        while (!received.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            int read = await stream.ReadAsync(buffer);
            if (read == 0)
            {
                break;
            }

            received.Append(Encoding.ASCII.GetString(buffer, 0, read));
        }

        await stream.WriteAsync(Encoding.ASCII.GetBytes(response));
        await stream.FlushAsync();
        listener.Stop();
    }

    /// <summary>A body that fails if anything reads it.</summary>
    private sealed class ThrowingStream : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("read");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("read");

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new IOException("read");
    }

    /// <summary>A stream that cannot report its length, so the content has no Content-Length.</summary>
    private sealed class UnknownLengthStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }
}
