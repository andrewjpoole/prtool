namespace PrTooling.Llm;

/// <summary>Why an LLM call or the LLM startup check failed. Every kind has a one-line message.</summary>
public enum LlmFailureKind
{
    /// <summary>A required environment variable is not set (run prtool from a Claude Code session).</summary>
    MissingEnvironment,

    /// <summary>An environment variable is set but cannot be used. The message never quotes it.</summary>
    MalformedEnvironment,

    /// <summary>
    /// A policy refusal: the base URL is not HTTPS (and not loopback), carries credentials, or its host
    /// is not on <c>llm.allowedHosts</c>; or the gateway answered with a redirect.
    /// </summary>
    Refused,

    /// <summary>HTTP 401 or 403.</summary>
    Unauthorized,

    /// <summary>HTTP 404: no Anthropic Messages endpoint at the base URL.</summary>
    NotFound,

    /// <summary>HTTP 429 after the allowed retries.</summary>
    RateLimited,

    /// <summary>HTTP 5xx (or 529) after the allowed retries.</summary>
    ServerError,

    /// <summary>Any other non-success status.</summary>
    Rejected,

    /// <summary>An attempt did not finish within the attempt timeout.</summary>
    Timeout,

    /// <summary>The host could not be reached (DNS or connection failure).</summary>
    Unreachable,

    /// <summary>The response is not a well-formed Anthropic Messages response (fail closed).</summary>
    MalformedResponse,
}
