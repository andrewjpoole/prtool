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

    public RepositoryName Repository { get; }

    public string BaseSha { get; }

    public string HeadSha { get; }

    public string RepositoryDirectory { get; }

    public string HooksDirectory { get; }

    public string TemplateDirectory { get; }

    /// <summary><c>https://github.com/&lt;owner&gt;/&lt;repo&gt;.git</c>: the only URL a fetch may use.</summary>
    public string Url => $"https://{GhArgumentPolicy.GitHubHost}/{Repository.Owner}/{Repository.Repo}.git";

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
