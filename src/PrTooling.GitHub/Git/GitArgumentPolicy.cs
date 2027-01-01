namespace PrTooling.GitHub.Git;

/// <summary>
/// The read-only git allowlist (threat model T-CR-7; M0-plan WI-07). Every argument list is checked
/// here, in full, immediately before the process starts. Anything not listed is refused: clone,
/// push, remote and config changes, submodule, a fetch without --depth=1, any refspec other than the
/// two SHAs, any other URL, a read that names a third SHA, a diff that is not between the two.
/// </summary>
public static class GitArgumentPolicy
{
    /// <summary>The fixed diff recipe (options only; the two SHAs follow). Recorded in the manifest.</summary>
    public static IReadOnlyList<string> DiffRecipe { get; } =
    [
        "diff", "--no-ext-diff", "--no-textconv", "--no-color", "--src-prefix=a/", "--dst-prefix=b/", "--find-renames", "--unified=3", "--inter-hunk-context=0",
    ];

    private const int MaxArgumentLength = 4300;

    public static IReadOnlyList<string> VersionArguments { get; } = ["--version"];

    public static string[] InitArguments(GitSession s) =>
        [.. Prefix(s, withGitDir: false), "init", "--bare", "--template=" + s.TemplateDirectory, s.RepositoryDirectory];

    public static string[] FetchArguments(GitSession s) =>
        [.. Prefix(s, true), "fetch", "--depth=1", "--filter=blob:none", s.Url, s.BaseSha, s.HeadSha];

    /// <summary>The unfiltered fetch of the head commit (depth 1, with its blobs) into a worktree session's own repository.</summary>
    public static string[] FetchHeadWithBlobsArguments(GitSession s) =>
        [.. Prefix(s, true), "fetch", "--depth=1", s.Url, s.HeadSha];

    /// <summary>
    /// The checkout of the head into the session's work tree: detached, forced, no hooks, symlinks written as plain files, no fsmonitor,
    /// no line-ending conversion. The caller also runs it with no global or system git configuration (no filter or LFS driver can apply).
    /// </summary>
    public static string[] CheckoutHeadArguments(GitSession s) =>
    [
        "-c", "core.hooksPath=" + s.HooksDirectory, "--git-dir=" + s.RepositoryDirectory, "--work-tree=" + (s.WorkTreeDirectory ?? string.Empty),
        "-c", "core.bare=false", "-c", "core.symlinks=false", "-c", "core.fsmonitor=false", "-c", "core.autocrlf=false", "-c", "core.protectNTFS=true",
        "-c", "advice.detachedHead=false",
        "checkout", "--detach", "--force", "--quiet", s.HeadSha,
    ];

    public static string[] DiffArguments(GitSession s) =>
        [.. Prefix(s, true), .. DiffRecipe, s.BaseSha, s.HeadSha];

    public static string[] CatBlobArguments(GitSession s, string sha, string path) =>
        [.. Prefix(s, true), "cat-file", "blob", sha + ":" + path];

    /// <summary>Returns null when the argument list is allowed, otherwise a one-line reason.</summary>
    public static string? Check(IReadOnlyList<string> arguments, GitSession? session)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (arguments.Count == 0)
        {
            return "an empty git command is not allowed";
        }

        foreach (string argument in arguments)
        {
            if (argument is null || argument.Length > MaxArgumentLength || argument.Any(char.IsControl))
            {
                return "a git argument is too long or contains control characters";
            }

            if (argument.Contains("://", StringComparison.Ordinal) && argument.Contains('@', StringComparison.Ordinal))
            {
                return "a git argument embeds credentials in a URL";
            }
        }

        if (arguments.SequenceEqual(VersionArguments, StringComparer.Ordinal))
        {
            return null;
        }

        if (session is null)
        {
            return "only 'git --version' is allowed without a git session";
        }

        if (arguments.SequenceEqual(InitArguments(session), StringComparer.Ordinal))
        {
            return null;
        }

        if (session.WorkTreeDirectory is not null && arguments.SequenceEqual(CheckoutHeadArguments(session), StringComparer.Ordinal))
        {
            return null;
        }

        string[] prefix = Prefix(session, true);
        if (arguments.Count <= prefix.Length || !arguments.Take(prefix.Length).SequenceEqual(prefix, StringComparer.Ordinal))
        {
            return "git must run with the fixed hooksPath and the session repository (-c core.hooksPath=<empty dir> --git-dir=<repo>)";
        }

        IReadOnlyList<string> rest = [.. arguments.Skip(prefix.Length)];
        return rest[0] switch
        {
            "fetch" when session.WorkTreeDirectory is not null => rest.SequenceEqual(FetchHeadWithBlobsArguments(session).Skip(prefix.Length), StringComparer.Ordinal)
                ? null
                : "git fetch for a worktree must be exactly: --depth=1 <allowlisted url> <head sha>",
            "fetch" => rest.SequenceEqual(FetchArguments(session).Skip(prefix.Length), StringComparer.Ordinal)
                ? null
                : "git fetch must be exactly: --depth=1 --filter=blob:none <allowlisted url> <merge base sha> <head sha>",
            "diff" => rest.SequenceEqual(DiffRecipe.Concat([session.BaseSha, session.HeadSha]), StringComparer.Ordinal)
                ? null
                : "git diff must be the fixed recipe between exactly the two fetched SHAs",
            "cat-file" => CheckCatFile(rest, session),
            _ => $"'git {Truncate(rest[0])}' is not a read-only git command prtool allows",
        };
    }

    private static string? CheckCatFile(IReadOnlyList<string> rest, GitSession session) =>
        rest.Count == 3 && rest[1] == "blob" && IsFetchedBlob(rest[2], session)
            ? null
            : "git cat-file takes exactly blob <sha>:<path> of a fetched SHA";

    private static bool IsFetchedBlob(string value, GitSession session)
    {
        int colon = value.IndexOf(':', StringComparison.Ordinal);
        if (colon != 40)
        {
            return false;
        }

        string sha = value[..colon];
        string path = value[(colon + 1)..];
        return (sha == session.BaseSha || sha == session.HeadSha) && path.Length > 0 && !path.StartsWith('/') && !path.StartsWith(':');
    }

    private static string[] Prefix(GitSession s, bool withGitDir) =>
        withGitDir
            ? ["-c", "core.hooksPath=" + s.HooksDirectory, "--git-dir=" + s.RepositoryDirectory]
            : ["-c", "core.hooksPath=" + s.HooksDirectory];

    private static string Truncate(string value) => value.Length <= 40 ? value : value[..40] + "...";
}
