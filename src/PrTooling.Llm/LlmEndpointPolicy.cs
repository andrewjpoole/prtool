using System.Net;

namespace PrTooling.Llm;

/// <summary>
/// Where prtool may send an LLM request (threat model T-CR-4; ADR-0001 §2.1, Q3). The same check runs
/// on the configured base URL at startup and on every outbound request URI just before the credential
/// headers are attached (<see cref="GatewayGuardHandler"/>). It is evaluated on <see cref="Uri"/>, the
/// type HttpClient connects with (RA-4), and fails closed: anything not recognised is refused.
/// </summary>
internal static class LlmEndpointPolicy
{
    /// <summary>
    /// Null when <paramref name="uri"/> may be used, otherwise the reason it is refused. Rules:
    /// absolute; scheme https, or http only for a loopback host; no user information, query or
    /// fragment; host (IDN form, compared ordinal-ignore-case) exactly on <paramref name="allowedHosts"/>.
    /// </summary>
    public static string? Refusal(Uri uri, IReadOnlySet<string> allowedHosts)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(allowedHosts);

        if (!uri.IsAbsoluteUri)
        {
            return "it is not an absolute URL";
        }

        bool https = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);
        bool http = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal);
        if (!https && !http)
        {
            return "its scheme must be https";
        }

        if (uri.UserInfo.Length > 0)
        {
            return "it must not carry user information (credentials belong in ANTHROPIC_CUSTOM_HEADERS)";
        }

        if (uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return "it must not have a query or fragment";
        }

        string host = uri.IdnHost;
        if (!allowedHosts.Contains(host))
        {
            return "its host is not on llm.allowedHosts";
        }

        if (http && !IsLoopback(host))
        {
            return "plain http is allowed only for a loopback host (localhost or 127.0.0.0/8); use https";
        }

        return null;
    }

    /// <summary>
    /// <c>localhost</c>, or an IPv4 literal in 127.0.0.0/8. IPv6 literals cannot be on
    /// <c>llm.allowedHosts</c> (the loader accepts bare hostnames only), so they never reach here allowed.
    /// </summary>
    public static bool IsLoopback(string host) =>
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out IPAddress? address)
            && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && IPAddress.IsLoopback(address));
}
