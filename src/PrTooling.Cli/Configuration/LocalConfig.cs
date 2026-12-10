using PrTooling.GitHub;

namespace PrTooling.Cli.Configuration;

/// <summary>The keys of prtool.local.json. The set is closed (ADR-0001 §2.1).</summary>
[Flags]
public enum ConfigKeys
{
    None = 0,

    /// <summary><c>allowedRepositories</c>: used by fetch, check and the WI-07 git fallback.</summary>
    AllowedRepositories = 1,

    /// <summary><c>llm.allowedHosts</c>: used by llm ping and every LLM call (WI-08).</summary>
    LlmAllowedHosts = 2,
}

/// <summary>
/// A loaded, validated prtool.local.json. Only the keys the command asked for are populated;
/// the others are null, so a command cannot use a list it did not validate.
/// </summary>
public sealed record LocalConfig(
    string Path,
    string Sha256,
    ConfigKeys Keys,
    IReadOnlyList<RepositoryName>? AllowedRepositories,
    IReadOnlyList<string>? LlmAllowedHosts)
{
    public const string AllowedRepositoriesKey = "allowedRepositories";
    public const string LlmKey = "llm";
    public const string AllowedHostsKey = "allowedHosts";
    public const string LlmAllowedHostsKey = "llm.allowedHosts";

    /// <summary>
    /// The one stderr line every allowlist-using command prints before its first gh, git or LLM
    /// call: path, SHA-256 and the values of the keys it uses (threat model T-CR-8).
    /// </summary>
    public string VisibilityLine()
    {
        string line = $"prtool: config {LocalConfigException.Printable(Path)} sha256={Sha256}";
        if (AllowedRepositories is not null)
        {
            line += $" {AllowedRepositoriesKey}=[{string.Join(", ", AllowedRepositories)}]";
        }

        if (LlmAllowedHosts is not null)
        {
            line += $" {LlmAllowedHostsKey}=[{string.Join(", ", LlmAllowedHosts)}]";
        }

        return line;
    }
}
