namespace PrTooling.Llm;

/// <summary>
/// Reads the LLM settings from prtool's own process environment (user decision C; ADR-0001 Q3, Q4;
/// threat model T-CR-5). prtool never reads another tool's settings files and never loads a .env file.
/// The user supplies these values by running prtool from a Claude Code session.
/// </summary>
internal static class LlmEnvironment
{
    public const string BaseUrlVariable = "ANTHROPIC_BASE_URL";
    public const string CustomHeadersVariable = "ANTHROPIC_CUSTOM_HEADERS";
    public const string ModelVariable = "ANTHROPIC_MODEL";

    /// <summary>
    /// The fallback model tier (ADR-0001 Q4): the Sonnet tier, which is Claude Code's default tier for
    /// its main model. The other <c>ANTHROPIC_DEFAULT_*_MODEL</c> tiers are not read.
    /// </summary>
    public const string DefaultModelVariable = "ANTHROPIC_DEFAULT_SONNET_MODEL";

    /// <summary>Upper bound on a model name (it is printed and sent; it is not a credential).</summary>
    internal const int MaxModelLength = 200;

    /// <summary>Every variable this class reads, for the .env.example test (M0-plan WI-08 (e)).</summary>
    public static IReadOnlyList<string> VariableNames { get; } =
        [BaseUrlVariable, CustomHeadersVariable, ModelVariable, DefaultModelVariable];

    /// <summary>
    /// Validates the environment against <paramref name="allowedHosts"/> (from <c>llm.allowedHosts</c>,
    /// already validated by the WI-05 loader). Order: allowlist, base URL, credential headers, model. Throws
    /// <see cref="LlmException"/> with one line that names the variable and never quotes its value.
    /// </summary>
    public static LlmSettings Read(Func<string, string?> getEnvironmentVariable, IReadOnlyCollection<string> allowedHosts)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentNullException.ThrowIfNull(allowedHosts);

        var hosts = new HashSet<string>(allowedHosts, StringComparer.OrdinalIgnoreCase);
        if (hosts.Count == 0)
        {
            // The loader refuses an empty list; this keeps the library fail-closed on its own.
            throw new LlmException(LlmFailureKind.Refused, "error: llm.allowedHosts is empty; prtool sends nothing until the gateway host is listed in prtool.local.json.");
        }

        string? rawBaseUrl = getEnvironmentVariable(BaseUrlVariable);
        if (string.IsNullOrWhiteSpace(rawBaseUrl))
        {
            throw new LlmException(LlmFailureKind.MissingEnvironment, $"error: {BaseUrlVariable} is missing; run prtool from a Claude Code session that is configured for the LLM gateway.");
        }

        if (!Uri.TryCreate(rawBaseUrl.Trim(), UriKind.Absolute, out Uri? baseUri))
        {
            throw new LlmException(LlmFailureKind.MalformedEnvironment, $"error: {BaseUrlVariable} is not an absolute URL.");
        }

        if (LlmEndpointPolicy.Refusal(baseUri, hosts) is { } refusal)
        {
            throw new LlmException(LlmFailureKind.Refused, $"error: {BaseUrlVariable} is refused: {refusal}.");
        }

        GatewayCredentials credentials = GatewayCredentials.Parse(getEnvironmentVariable(CustomHeadersVariable))
            ?? throw new LlmException(LlmFailureKind.MissingEnvironment, $"error: {CustomHeadersVariable} is missing; run prtool from a Claude Code session that is configured for the LLM gateway.");

        string model = ReadModel(getEnvironmentVariable);
        return new LlmSettings(baseUri, hosts, credentials, model);
    }

    private static string ReadModel(Func<string, string?> getEnvironmentVariable)
    {
        string? model = getEnvironmentVariable(ModelVariable);
        string variable = ModelVariable;
        if (string.IsNullOrWhiteSpace(model))
        {
            model = getEnvironmentVariable(DefaultModelVariable);
            variable = DefaultModelVariable;
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            throw new LlmException(LlmFailureKind.MissingEnvironment, $"error: no model: set {ModelVariable} or {DefaultModelVariable} (run prtool from a Claude Code session).");
        }

        model = model.Trim();
        if (model.Length > MaxModelLength || model.Any(c => c < 0x21 || c > 0x7E))
        {
            throw new LlmException(LlmFailureKind.MalformedEnvironment, $"error: {variable} is not a model name (visible ASCII, no spaces, at most {MaxModelLength} characters).");
        }

        return model;
    }
}

/// <summary>Validated LLM settings. Holds the credentials, so its <see cref="ToString"/> is constant.</summary>
internal sealed class LlmSettings(Uri baseUri, IReadOnlySet<string> allowedHosts, GatewayCredentials credentials, string model)
{
    public Uri BaseUri { get; } = baseUri;

    public IReadOnlySet<string> AllowedHosts { get; } = allowedHosts;

    public GatewayCredentials Credentials { get; } = credentials;

    public string Model { get; } = model;

    public override string ToString() => nameof(LlmSettings);
}
