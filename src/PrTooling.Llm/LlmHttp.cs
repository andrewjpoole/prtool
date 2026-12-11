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
    /// </list>
    /// </summary>
    public static SocketsHttpHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };
}
