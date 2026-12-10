namespace PrTooling.GitHub;

/// <summary>The outcome of the gh startup check: one line, never a stack trace.</summary>
public sealed record GhStartupResult(bool Ready, string Message);

/// <summary>
/// The gh startup check (M0-plan WI-05; PLAN §4.3): <c>gh --version</c>, then
/// <c>gh auth status</c>. Each failure gives one actionable line. The token is never read:
/// gh reports its own auth state, and its output is discarded.
/// </summary>
public static class GhStartupCheck
{
    public static async Task<GhStartupResult> RunAsync(GhClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        string version;
        try
        {
            version = await client.VersionAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GhException ex)
        {
            return new GhStartupResult(false, ex.Kind switch
            {
                GhFailureKind.NotInstalled => ex.Message,
                GhFailureKind.TimedOut => "gh --version did not finish in time; check that gh runs from your shell.",
                _ => "gh --version failed; reinstall GitHub CLI (https://cli.github.com). " + ex.Message,
            });
        }

        try
        {
            await client.AuthStatusAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (GhException ex)
        {
            return new GhStartupResult(false, ex.Kind switch
            {
                GhFailureKind.NotInstalled => ex.Message,
                GhFailureKind.TimedOut => "gh auth status did not finish in time; check your network and retry.",
                GhFailureKind.Failed => $"gh is not authenticated to {GhArgumentPolicy.GitHubHost}: run 'gh auth login'. prtool never reads your gh token.",
                _ => "gh auth status failed. " + ex.Message,
            });
        }

        string label = version.Length > 0 ? version : "gh";
        return new GhStartupResult(true, $"{label}: authenticated to {GhArgumentPolicy.GitHubHost}.");
    }
}
