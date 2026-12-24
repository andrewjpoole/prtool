namespace PrTooling.GitHub.Git;

/// <summary>Options the composition root passes in; this library reads no files and no environment variables.</summary>
public sealed record GitOptions
{
    /// <param name="executablePath">Absolute path to git from <see cref="Processes.ExecutableResolver"/>, or null when git is not on PATH.</param>
    /// <param name="allowedRepositories">The repository allowlist (the same list as gh). Must not be empty.</param>
    public GitOptions(string? executablePath, IEnumerable<RepositoryName> allowedRepositories)
    {
        ArgumentNullException.ThrowIfNull(allowedRepositories);
        if (executablePath is not null && !Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException("The git path must be absolute.", nameof(executablePath));
        }

        var set = new HashSet<RepositoryName>(allowedRepositories);
        if (set.Count == 0)
        {
            throw new ArgumentException("allowedRepositories must not be empty.", nameof(allowedRepositories));
        }

        ExecutablePath = executablePath;
        AllowedRepositories = set;
    }

    public string? ExecutablePath { get; }

    public IReadOnlySet<RepositoryName> AllowedRepositories { get; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    public int MaxOutputBytes { get; init; } = 256 * 1024 * 1024;
}
