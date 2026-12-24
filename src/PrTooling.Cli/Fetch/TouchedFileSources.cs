using System.Text.Json;
using PrTooling.GitHub;
using PrTooling.GitHub.Git;

namespace PrTooling.Cli.Fetch;

/// <summary>Reads a file of the merge base or the head commit. Null: it is not a blob there (a submodule, or absent).</summary>
internal interface ITouchedFileSource
{
    Task<byte[]?> TryReadAsync(bool head, string path, CancellationToken cancellationToken);
}

/// <summary>
/// Reads touched files through the read-only gh wrapper: the recursive tree of each commit gives
/// path to blob SHA (any path, no percent-encoding), then <c>git/blobs/&lt;sha&gt;</c> gives the content.
/// A truncated tree fails closed.
/// </summary>
internal sealed class GhTouchedFileSource(GhClient gh, RepositoryName repository, string baseSha, string headSha) : ITouchedFileSource
{
    private readonly Dictionary<string, Dictionary<string, string>> _trees = new(StringComparer.Ordinal);

    public async Task<byte[]?> TryReadAsync(bool head, string path, CancellationToken cancellationToken)
    {
        Dictionary<string, string> tree = await TreeAsync(head ? headSha : baseSha, cancellationToken).ConfigureAwait(false);
        if (!tree.TryGetValue(path, out string? blobSha))
        {
            return null;
        }

        string text = await gh.ApiGetAsync(repository, "/git/blobs/" + blobSha, cancellationToken).ConfigureAwait(false);
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            JsonElement root = document.RootElement;
            if (root.TryGetProperty("encoding", out JsonElement encoding) && encoding.GetString() == "base64"
                && root.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.String)
            {
                return Convert.FromBase64String(content.GetString()!.Replace("\n", string.Empty, StringComparison.Ordinal));
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            // Fall through to the one failure below.
        }

        throw FetchFailure.Incomplete("a file response from GitHub was not base64 content; nothing was written.");
    }

    private async Task<Dictionary<string, string>> TreeAsync(string sha, CancellationToken cancellationToken)
    {
        if (_trees.TryGetValue(sha, out Dictionary<string, string>? known))
        {
            return known;
        }

        string text = await gh.ApiGetAsync(repository, $"/git/trees/{sha}?recursive=1", cancellationToken).ConfigureAwait(false);
        var tree = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            JsonElement root = document.RootElement;
            if (root.TryGetProperty("truncated", out JsonElement truncated) && truncated.ValueKind == JsonValueKind.True)
            {
                throw FetchFailure.Incomplete("GitHub truncated the file tree of this repository, so touched files cannot be listed; nothing was written.");
            }

            foreach (JsonElement entry in root.GetProperty("tree").EnumerateArray())
            {
                if (entry.GetProperty("type").GetString() == "blob")
                {
                    tree[entry.GetProperty("path").GetString()!] = entry.GetProperty("sha").GetString()!;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw FetchFailure.Incomplete("a file tree response from GitHub could not be read; nothing was written.");
        }

        _trees[sha] = tree;
        return tree;
    }
}

/// <summary>Reads touched files from the two fetched commits in the local bare repository (no lazy fetch).</summary>
internal sealed class GitTouchedFileSource(GitClient git, GitSession session) : ITouchedFileSource
{
    public async Task<byte[]?> TryReadAsync(bool head, string path, CancellationToken cancellationToken)
    {
        string? text = await git.TryReadBlobAsync(session, head ? session.HeadSha : session.BaseSha, path, cancellationToken).ConfigureAwait(false);
        return text is null ? null : System.Text.Encoding.UTF8.GetBytes(text);
    }
}
