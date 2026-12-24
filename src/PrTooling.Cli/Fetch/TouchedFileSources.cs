using PrTooling.GitHub.Git;

namespace PrTooling.Cli.Fetch;

/// <summary>Reads touched files from the two fetched commits in the local bare repository (no lazy fetch).</summary>
internal sealed class GitTouchedFileSource(GitClient git, GitSession session)
{
    /// <summary>The file at the merge base or head. Null: it is not a blob there (a submodule, or absent).</summary>
    public async Task<byte[]?> TryReadAsync(bool head, string path, CancellationToken cancellationToken)
    {
        string? text = await git.TryReadBlobAsync(session, head ? session.HeadSha : session.BaseSha, path, cancellationToken).ConfigureAwait(false);
        return text is null ? null : System.Text.Encoding.UTF8.GetBytes(text);
    }
}
