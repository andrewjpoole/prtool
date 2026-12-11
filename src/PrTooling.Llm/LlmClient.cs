using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Headers;
using PrTooling.Redaction;

namespace PrTooling.Llm;

/// <summary>
/// The LLM client (M0-plan WI-08). Prompt content enters only as <see cref="RedactedText"/>
/// (redaction-spec E2). Requests go only to the validated base URL, through <see cref="GatewayGuardHandler"/>.
/// <para>
/// Retry: this class is the one retry layer (ADR-0001 §5). It retries HTTP 408, 429, 503 and 529 and a
/// failure to connect, at most <see cref="LlmClientOptions.MaxRetries"/> times, building a fresh request
/// each time. Nothing else retries: there is no provider SDK and no resilience handler, and the primary
/// handler does not retry. A timed-out attempt is not retried, and neither is a 502 or 504: a 504 is the
/// gateway's own upstream timeout and a 502 can follow a partly processed upstream call, so the gateway
/// may already have billed any of them (T-EG-4).
/// </para>
/// <para>
/// Errors are <see cref="LlmException"/> with one fixed line. Response bodies of failed calls are never
/// read or quoted (a gateway error page could echo request headers).
/// </para>
/// </summary>
public sealed class LlmClient : IDisposable
{
    /// <summary>Statuses worth another attempt. 529 is the Anthropic "overloaded" status. 502 and 504 are
    /// deliberately absent (possibly billed, T-EG-4).</summary>
    internal static readonly IReadOnlySet<int> RetryableStatuses = new HashSet<int> { 408, 429, 503, 529 };

    private static readonly Counter<long> InputTokens = LlmTelemetry.Meter.CreateCounter<long>("llm.tokens.input", "{token}");
    private static readonly Counter<long> OutputTokens = LlmTelemetry.Meter.CreateCounter<long>("llm.tokens.output", "{token}");

    private readonly LlmSettings _settings;
    private readonly LlmClientOptions _options;
    private readonly HttpClient _http;

    internal LlmClient(LlmSettings settings, HttpMessageHandler primaryHandler, LlmClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(primaryHandler);
        _settings = settings;
        _options = options ?? LlmClientOptions.Default;
        _http = new HttpClient(new GatewayGuardHandler(settings.AllowedHosts, settings.Credentials, primaryHandler), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    /// <summary>The requested model (from the environment).</summary>
    public string Model => _settings.Model;

    /// <summary>
    /// Sends <paramref name="prompt"/> as one user message and returns the text reply. Throws
    /// <see cref="LlmException"/> on any failure; no partial result is returned.
    /// </summary>
    public async Task<LlmCompletion> CompleteAsync(RedactedText prompt, int maxOutputTokens, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOutputTokens);

        using Activity? activity = LlmTelemetry.Source.StartActivity("llm.chat", ActivityKind.Client);
        activity?.SetTag("gen_ai.operation.name", "chat");
        activity?.SetTag("gen_ai.system", "anthropic");
        activity?.SetTag("gen_ai.request.model", _settings.Model);

        byte[] body = AnthropicMessages.RequestBody(_settings.Model, prompt, maxOutputTokens);
        Uri endpoint = AnthropicMessages.EndpointFor(_settings.BaseUri);
        long started = Stopwatch.GetTimestamp();
        int attempt = 0;
        try
        {
            while (true)
            {
                attempt++;
                activity?.SetTag("prtool.llm.attempts", attempt);
                (ParsedMessage? message, TimeSpan? retryAfter) = await AttemptAsync(endpoint, body, attempt, activity, cancellationToken).ConfigureAwait(false);
                if (message is not null)
                {
                    activity?.SetTag("gen_ai.response.model", message.Model);
                    activity?.SetTag("gen_ai.usage.input_tokens", message.InputTokens);
                    activity?.SetTag("gen_ai.usage.output_tokens", message.OutputTokens);
                    var tags = new TagList { { "gen_ai.request.model", _settings.Model } };
                    InputTokens.Add(message.InputTokens, tags);
                    OutputTokens.Add(message.OutputTokens, tags);
                    return new LlmCompletion(message.Model, message.Text, message.InputTokens, message.OutputTokens, Stopwatch.GetElapsedTime(started), attempt);
                }

                await _options.Delay(retryAfter!.Value, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (LlmException ex)
        {
            activity?.SetTag("error.type", ex.Kind.ToString());
            activity?.SetStatus(ActivityStatusCode.Error, ex.Kind.ToString());
            throw;
        }
    }

    /// <summary>
    /// Reachability check with no token spend and no credentials: one HEAD request to the base URL
    /// without the credential headers. Any HTTP status means reachable (a redirect is not followed).
    /// Returns the status code.
    /// </summary>
    internal async Task<int> ProbeAsync(CancellationToken cancellationToken = default)
    {
        using Activity? activity = LlmTelemetry.Source.StartActivity("llm.probe", ActivityKind.Client);
        using var request = new HttpRequestMessage(HttpMethod.Head, _settings.BaseUri);
        using CancellationTokenSource attemptToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attemptToken.CancelAfter(_options.AttemptTimeout);
        try
        {
            using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attemptToken.Token).ConfigureAwait(false);
            activity?.SetTag("http.response.status_code", (int)response.StatusCode);
            return (int)response.StatusCode;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw TimedOut();
        }
        catch (HttpRequestException)
        {
            throw Unreachable();
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>One attempt: a parsed message, or the delay before the next attempt. Throws when no retry is allowed.</summary>
    private async Task<(ParsedMessage? Message, TimeSpan? RetryAfter)> AttemptAsync(Uri endpoint, byte[] body, int attempt, Activity? activity, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.TryAddWithoutValidation(AnthropicMessages.VersionHeader, AnthropicMessages.Version);
        request.Options.Set(GatewayGuardHandler.Authenticated, true);

        using CancellationTokenSource attemptToken = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attemptToken.CancelAfter(_options.AttemptTimeout);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attemptToken.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw TimedOut();
        }
        catch (HttpRequestException ex)
        {
            // Only a failure to connect is retried: the request was never delivered, so it cannot have been billed.
            if (ex.HttpRequestError == HttpRequestError.ConnectionError && attempt <= _options.MaxRetries)
            {
                return (null, Backoff(attempt));
            }

            throw Unreachable();
        }

        using (response)
        {
            int status = (int)response.StatusCode;
            activity?.SetTag("http.response.status_code", status);
            if (status == (int)HttpStatusCode.OK)
            {
                try
                {
                    byte[] payload = await ReadBoundedAsync(response.Content, attemptToken.Token).ConfigureAwait(false);
                    return (AnthropicMessages.ParseResponse(payload), null);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw TimedOut();
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    throw new LlmException(LlmFailureKind.Unreachable, "error: the connection to the LLM gateway failed while reading the response; try again later.");
                }
            }

            if (RetryableStatuses.Contains(status) && attempt <= _options.MaxRetries)
            {
                TimeSpan? retryAfter = RetryAfter(response.Headers.RetryAfter);
                if (retryAfter is null || retryAfter <= _options.MaxRetryAfter)
                {
                    return (null, retryAfter ?? Backoff(attempt));
                }
            }

            throw ForStatus(status, attempt);
        }
    }

    private TimeSpan Backoff(int attempt) => _options.BaseBackoff * Math.Pow(2, attempt - 1);

    private static TimeSpan? RetryAfter(RetryConditionHeaderValue? header)
    {
        if (header?.Delta is { } delta)
        {
            return delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
        }

        if (header?.Date is { } date)
        {
            TimeSpan wait = date - DateTimeOffset.UtcNow;
            return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
        }

        return null;
    }

    private async Task<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        string? mediaType = content.Headers.ContentType?.MediaType;
        if (!string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        {
            throw new LlmException(LlmFailureKind.MalformedResponse, "error: the LLM gateway response is not a valid Anthropic Messages response (it is not application/json); nothing from it was used.");
        }

        int max = _options.MaxResponseBytes;
        if (content.Headers.ContentLength > max)
        {
            throw TooLarge();
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new ArrayBufferWriter<byte>();
            while (true)
            {
                Memory<byte> chunk = buffer.GetMemory(16 * 1024);
                int read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return buffer.WrittenSpan.ToArray();
                }

                buffer.Advance(read);
                if (buffer.WrittenCount > max)
                {
                    throw TooLarge();
                }
            }
        }
    }

    private LlmException TimedOut() =>
        new(LlmFailureKind.Timeout, $"error: the LLM gateway did not answer within {_options.AttemptTimeout.TotalSeconds:0} s; check the gateway or try again later.");

    private static LlmException Unreachable() =>
        new(LlmFailureKind.Unreachable, "error: cannot reach the LLM gateway; check ANTHROPIC_BASE_URL and the network.");

    private static LlmException TooLarge() =>
        new(LlmFailureKind.MalformedResponse, "error: the LLM gateway response is not a valid Anthropic Messages response (it is larger than prtool accepts); nothing from it was used.");

    private static LlmException ForStatus(int status, int attempts) => status switch
    {
        401 or 403 => new(LlmFailureKind.Unauthorized, $"error: the LLM gateway refused the credentials (HTTP {status}); check ANTHROPIC_CUSTOM_HEADERS in the Claude Code session that runs prtool."),
        404 => new(LlmFailureKind.NotFound, $"error: the LLM gateway has no Anthropic Messages endpoint under ANTHROPIC_BASE_URL (HTTP 404)."),
        429 => new(LlmFailureKind.RateLimited, $"error: the LLM gateway is rate limiting requests (HTTP 429, {attempts} attempts); try again later."),
        >= 500 => new(LlmFailureKind.ServerError, $"error: the LLM gateway failed (HTTP {status}, {attempts} attempts); try again later."),
        _ => new(LlmFailureKind.Rejected, $"error: the LLM gateway rejected the request (HTTP {status})."),
    };
}
