using System.Diagnostics;

namespace PrTooling.Llm;

/// <summary>The transport for LLM calls: BCL <see cref="SocketsHttpHandler"/>, no package (ADR-0001 §5 deviation recorded in WI-08).</summary>
internal static class LlmHttp
{
    /// <summary>
    /// The production primary handler.
    /// <list type="bullet">
    /// <item><description><c>AllowAutoRedirect = false</c>: SocketsHttpHandler's own redirect handling strips
    /// <c>Authorization</c> but not custom headers, so following a redirect could send the credential
    /// headers to another host (T-CR-4). Redirect statuses come back to <see cref="GatewayGuardHandler"/>,
    /// which refuses them.</description></item>
    /// <item><description>TLS validation is the platform default: no
    /// <c>RemoteCertificateValidationCallback</c> is ever set.</description></item>
    /// <item><description>No cookies, so nothing a gateway sets is replayed or stored.</description></item>
    /// <item><description><c>UseProxy = false</c>: the default reads <c>HTTP_PROXY</c>, <c>HTTPS_PROXY</c>,
    /// <c>ALL_PROXY</c> (either case) and <c>NO_PROXY</c> through <see cref="HttpClient.DefaultProxy"/>, which
    /// would open the socket to a host that is not on <c>llm.allowedHosts</c> and send it the credential headers
    /// and the prompt; in plaintext for an http base URL (Faramir WI-08 B1). If a corporate proxy is ever needed,
    /// it becomes an explicit <c>prtool.local.json</c> setting, refused for http; never inherited from the
    /// environment.</description></item>
    /// <item><description>No <c>traceparent</c>, <c>tracestate</c> or <c>baggage</c> header is ever sent to the
    /// gateway, even when an activity is current (Faramir WI-08 A2).</description></item>
    /// </list>
    /// </summary>
    public static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ActivityHeadersPropagator = DistributedContextPropagator.CreateNoOutputPropagator(),
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };
}
