namespace PrTooling.Llm;

/// <summary>Timeouts and the one retry layer (ADR-0001 §5: exactly one layer retries; it is <see cref="LlmClient"/>).</summary>
internal sealed class LlmClientOptions
{
    public static LlmClientOptions Default { get; } = new();

    /// <summary>Limit for one attempt, response body included. A timed-out attempt is not retried (it may have been billed).</summary>
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromSeconds(100);

    /// <summary>Retries after the first attempt (T-EG-4: bounded). 2 means at most 3 attempts.</summary>
    public int MaxRetries { get; init; } = 2;

    /// <summary>Backoff before retry n is <c>BaseBackoff * 2^(n-1)</c>, unless the gateway sends Retry-After.</summary>
    public TimeSpan BaseBackoff { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A Retry-After longer than this ends the call instead of waiting.</summary>
    public TimeSpan MaxRetryAfter { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Larger response bodies are refused (fail closed) without being read in full.</summary>
    public int MaxResponseBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>Test seam for the backoff wait.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;
}
