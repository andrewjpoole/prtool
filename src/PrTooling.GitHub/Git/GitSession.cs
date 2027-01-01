using System.Text.RegularExpressions;

namespace PrTooling.GitHub.Git;

/// <summary>
/// One git-fallback run (M0-plan WI-07; threat model T-CR-7): the repository, the two SHAs that may
/// be fetched and read, and three directories the caller has already created and checked
/// (the empty bare repository, an empty hooks directory and an empty init template directory).
/// </summary>
public sealed partial record GitSession
{
    public GitSession(RepositoryName repository, string baseSha, string headSha, string repositoryDirectory, string hooksDirectory, string templateDirectory)
    {
        ArgumentNullException.ThrowIfNull(repository);
        Require(baseSha is not null && Sha().IsMatch(baseSha), nameof(baseSha));
        Require(headSha is not null && Sha().IsMatch(headSha), nameof(headSha));
        Require(!string.Equals(baseSha, headSha, StringComparison.Ordinal), nameof(headSha));
        foreach ((string value, string name) in new[] { (repositoryDirectory, nameof(repositoryDirectory)), (hooksDirectory, nameof(hooksDirectory)), (templateDirectory, nameof(templateDirectory)) })
        {
            Require(value is not null && Path.IsPathFullyQualified(value) && !value.Any(char.IsControl) && !value.Contains('@', StringComparison.Ordinal), name);
        }

        Repository = repository;
        BaseSha = baseSha!;
        HeadSha = headSha!;
        RepositoryDirectory = repositoryDirectory;
        HooksDirectory = hooksDirectory;
        TemplateDirectory = templateDirectory;
    }

    private GitSession(RepositoryName repository, string headSha, string baseSha, string repositoryDirectory, string hooksDirectory, string templateDirectory, string workTreeDirectory)
    {
        ArgumentNullException.ThrowIfNull(repository);
        Require(headSha is not null && Sha().IsMatch(headSha), nameof(headSha));
        foreach ((string value, string name) in new[] { (repositoryDirectory, nameof(repositoryDirectory)), (hooksDirectory, nameof(hooksDirectory)), (templateDirectory, nameof(templateDirectory)), (workTreeDirectory, nameof(workTreeDirectory)) })
        {
            Require(value is not null && Path.IsPathFullyQualified(value) && !value.Any(char.IsControl) && !value.Contains('@', StringComparison.Ordinal), name);
        }

        Repository = repository;
        BaseSha = baseSha;
        HeadSha = headSha!;
        RepositoryDirectory = repositoryDirectory;
        HooksDirectory = hooksDirectory;
        TemplateDirectory = templateDirectory;
        WorkTreeDirectory = workTreeDirectory;
    }

    /// <summary>
    /// A session for a code-navigation worktree of one head commit (docs/design/lsp.md): its own bare repository, and the work tree the head is checked out into.
    /// It is the only kind of session for which the unfiltered head fetch and the checkout shapes are allowed.
    /// </summary>
    public static GitSession ForWorktree(RepositoryName repository, string headSha, string repositoryDirectory, string hooksDirectory, string templateDirectory, string workTreeDirectory) =>
        new(repository, headSha, WorktreeBaseSha, repositoryDirectory, hooksDirectory, templateDirectory, workTreeDirectory);

    private const string WorktreeBaseSha = "0000000000000000000000000000000000000000";

    /// <summary>The directory the head is checked out into; null for a read-only (diff fallback) session.</summary>
    public string? WorkTreeDirectory { get; }

    public RepositoryName Repository { get; }

    public string BaseSha { get; }

    public string HeadSha { get; }

    public string RepositoryDirectory { get; }

    public string HooksDirectory { get; }

    public string TemplateDirectory { get; }

    /// <summary><c>https://github.com/&lt;owner&gt;/&lt;repo&gt;.git</c>: the only URL a fetch may use.</summary>
    public string Url => UrlOverride ?? $"https://{GhArgumentPolicy.GitHubHost}/{Repository.Owner}/{Repository.Repo}.git";

    /// <summary>Tests only (internal): a different fetch URL, for example a local repository.</summary>
    internal string? UrlOverride { get; init; }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new ArgumentException("Not a valid git session value.", name);
        }
    }

    [GeneratedRegex(@"\A[0-9a-f]{40}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Sha();
}
