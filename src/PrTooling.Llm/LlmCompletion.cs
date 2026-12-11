namespace PrTooling.Llm;

/// <summary>
/// The result of one LLM call. <see cref="Text"/> is raw model output: before it is logged, cached,
/// captured or shown it goes through the redactor (redaction-spec E3, M0-plan WI-09).
/// <see cref="ToString"/> never includes it.
/// </summary>
public sealed class LlmCompletion
{
    internal LlmCompletion(string model, string text, long inputTokens, long outputTokens, TimeSpan latency, int attempts)
    {
        Model = model;
        Text = text;
        InputTokens = inputTokens;
        OutputTokens = outputTokens;
        Latency = latency;
        Attempts = attempts;
    }

    /// <summary>The model the gateway reports it used (visible ASCII, at most 200 characters).</summary>
    public string Model { get; }

    public string Text { get; }

    public long InputTokens { get; }

    public long OutputTokens { get; }

    /// <summary>From the first attempt's start to the parsed response, backoff included.</summary>
    public TimeSpan Latency { get; }

    public int Attempts { get; }

    public override string ToString() => $"LlmCompletion(model={Model}, input={InputTokens}, output={OutputTokens})";
}
