using System.Globalization;
using PrTooling.Cli.Fetch;
using PrTooling.GitHub;
using PrTooling.GitHub.Git;

namespace PrTooling.Cli.Lsp;

/// <summary>
/// The explicit consent for a code-navigation worktree (docs/design/lsp.md, "Security and safety"). It is the only way to get <see cref="WorktreeManager.CreateAsync"/> to run:
/// there is no path that fetches file contents or checks out a PR without one. Create it only after the user has seen <see cref="WarningText"/>.
/// </summary>
internal sealed record WorktreeConsent
{
    public const string WarningVersion = "code-navigation-build-code-v1";

    public const string WarningText =
        "Code navigation runs build tooling from this PR on your machine. The PR's code can run commands, read files your user can read and use your network. Only enable it for PRs you trust.";

    private WorktreeConsent()
    {
    }

    public string Version { get; private init; } = string.Empty;

    /// <summary>The user has read <see cref="WarningText"/> and accepted it.</summary>
    public static WorktreeConsent Accepted() => new() { Version = WarningVersion };

    internal bool IsValid => Version == WarningVersion;
}

/// <summary>A checked-out head: the work tree the server runs in, and its private session directory (HOME, temp and package caches).</summary>
internal sealed record Worktree(string Directory, string SessionDirectory, string HeadSha, bool Reused);

/// <summary>
/// Creates a throwaway checkout of a PR's head under <c>.prtool/work/&lt;o&gt;/&lt;r&gt;/&lt;n&gt;/&lt;head sha&gt;/</c>: its own bare repository, the head fetched with its blobs
/// (depth 1, the allowlisted URL, the one call that downloads file contents), then checked out with no hooks, no filters (no user or system git configuration), symlinks written
/// as plain files and submodules untouched. All directories are owner-only, spelled as their own real paths. Deleting it is <c>PrRemoval</c> or purge (no-follow deletion).
/// </summary>
internal sealed class WorktreeManager(GitClient git, string workRoot)
{
    private const string ReadyMarker = ".prtool-ready";

    public string WorkRoot { get; } = workRoot;

    public static string PullRequestDirectory(string workRoot, PullRequestRef pullRequest) =>
        Path.Combine(workRoot, pullRequest.Repository.Owner, pullRequest.Repository.Repo, pullRequest.Number.ToString(CultureInfo.InvariantCulture));

    public async Task<Worktree> CreateAsync(PullRequestRef pullRequest, string headSha, WorktreeConsent consent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(consent);
        if (!consent.IsValid)
        {
            throw new InvalidOperationException("A worktree needs the user's acceptance of the code-navigation warning.");
        }

        string prDirectory = PullRequestDirectory(WorkRoot, pullRequest);
        string shaDirectory = Path.Combine(prDirectory, headSha);
        string session = Path.Combine(shaDirectory, "session");
        string head = Path.Combine(shaDirectory, "head");
        if (File.Exists(Path.Combine(shaDirectory, ReadyMarker)) && IsReal(shaDirectory) && IsReal(head))
        {
            return new Worktree(head, session, headSha, Reused: true);
        }

        if (Directory.Exists(shaDirectory))
        {
            // A half-made checkout from an earlier try (no ready marker): start again.
            Directory.Delete(shaDirectory, recursive: true);
        }

        string repository = Path.Combine(shaDirectory, "repo.git");
        string hooks = Path.Combine(shaDirectory, "hooks");
        string template = Path.Combine(shaDirectory, "template");
        foreach (string directory in new[] { WorkRoot, Path.Combine(WorkRoot, pullRequest.Repository.Owner), Path.Combine(WorkRoot, pullRequest.Repository.Owner, pullRequest.Repository.Repo), prDirectory, shaDirectory, repository, hooks, template, head, session })
        {
            SnapshotRoots.CreateOwnerOnly(directory);
        }

        foreach (string directory in new[] { WorkRoot, shaDirectory, repository, hooks, template, head, session })
        {
            if (!IsReal(directory))
            {
                throw new InvalidOperationException("Refused: a worktree directory resolves somewhere else (a link).");
            }
        }

        var gitSession = GitSession.ForWorktree(pullRequest.Repository, headSha, repository, hooks, template, head);
        await git.InitBareAsync(gitSession, cancellationToken).ConfigureAwait(false);
        await git.FetchHeadWithBlobsAsync(gitSession, cancellationToken).ConfigureAwait(false);
        await git.CheckoutHeadAsync(gitSession, cancellationToken).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(shaDirectory, ReadyMarker), headSha, cancellationToken).ConfigureAwait(false);
        return new Worktree(head, session, headSha, Reused: false);
    }

    private static bool IsReal(string directory) => string.Equals(PurgeCommand.RealPath(directory), directory, StringComparison.Ordinal);
}
