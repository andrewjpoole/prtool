namespace PrTooling.GitHub;

/// <summary>
/// Options the composition root (PrTooling.Cli) passes in. This library reads no files and no
/// environment variables (ADR-0001 §2.1); the repository allowlist comes from
/// <c>allowedRepositories</c> in prtool.local.json via the Cli loader, and has no default.
/// </summary>
public sealed record GhOptions
{
    /// <param name="executablePath">Absolute path to gh from <see cref="Processes.ExecutableResolver"/>, or null when gh is not on PATH.</param>
    /// <param name="allowedRepositories">The repository allowlist. Must not be empty.</param>
    public GhOptions(string? executablePath, IEnumerable<RepositoryName> allowedRepositories)
    {
        ArgumentNullException.ThrowIfNull(allowedRepositories);
        if (executablePath is not null && !Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException("The gh path must be absolute.", nameof(executablePath));
        }

        var set = new HashSet<RepositoryName>(allowedRepositories);
        if (set.Count == 0)
        {
            // Fail closed: there is no default allowlist (T-CR-3).
            throw new ArgumentException("allowedRepositories must not be empty.", nameof(allowedRepositories));
        }

        ExecutablePath = executablePath;
        AllowedRepositories = set;
    }

    public string? ExecutablePath { get; }

    public IReadOnlySet<RepositoryName> AllowedRepositories { get; }

    /// <summary>Limit for data calls (pr view, pr diff, api).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Limit for the startup check calls (gh --version, gh auth status).</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Bound on stdout and on stderr, each.</summary>
    public int MaxOutputBytes { get; init; } = 64 * 1024 * 1024;
}
