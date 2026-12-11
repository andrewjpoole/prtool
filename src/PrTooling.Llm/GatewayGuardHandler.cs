using System.Net;

namespace PrTooling.Llm;

/// <summary>
/// The innermost delegating handler, directly above the transport (threat model T-CR-1, T-CR-4).
/// For every request it re-checks the request URI against <see cref="LlmEndpointPolicy"/> and only then
/// attaches the credential headers, so they can never be sent to another host, whatever built the request.
/// The primary handler never follows redirects (<see cref="LlmHttp.CreatePrimaryHandler"/>); an
/// authenticated request that is answered with a redirect status is refused here, so prtool never
/// re-sends anything to the new location.
/// </summary>
internal sealed class GatewayGuardHandler : DelegatingHandler
{
    /// <summary>Set on a request that must carry the credential headers. Absent means send none (the reachability probe).</summary>
    internal static readonly HttpRequestOptionsKey<bool> Authenticated = new("prtool.llm.authenticated");

    private readonly IReadOnlySet<string> _allowedHosts;
    private readonly GatewayCredentials _credentials;

    public GatewayGuardHandler(IReadOnlySet<string> allowedHosts, GatewayCredentials credentials, HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
        _allowedHosts = allowedHosts;
        _credentials = credentials;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RequestUri is null || LlmEndpointPolicy.Refusal(request.RequestUri, _allowedHosts) is not null)
        {
            throw new LlmException(LlmFailureKind.Refused, "error: prtool refused to send an LLM request to a host that is not on llm.allowedHosts.");
        }

        bool authenticated = request.Options.TryGetValue(Authenticated, out bool value) && value;
        if (authenticated)
        {
            _credentials.ApplyTo(request.Headers);
        }

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (authenticated && IsRedirect(response.StatusCode))
        {
            int status = (int)response.StatusCode;
            response.Dispose();
            throw new LlmException(
                LlmFailureKind.Refused,
                $"error: the LLM gateway answered with a redirect (HTTP {status}); prtool never follows redirects, so nothing was sent to the new location. Set ANTHROPIC_BASE_URL to the final gateway URL.");
        }

        return response;
    }

    /// <summary>Every 3xx status is treated as a redirect (fail closed), not only the ones with a Location.</summary>
    internal static bool IsRedirect(HttpStatusCode status) => (int)status is >= 300 and <= 399;
}
