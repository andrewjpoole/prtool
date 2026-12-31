namespace PrTooling.GitHub.Git;

/// <summary>Options the composition root passes in; this library reads no files and no environment variables.</summary>
public sealed record GitOptions
{
    /// <param name="executablePath">Absolute path to git from <see cref="Processes.ExecutableResolver"/>, or null when git is not on PATH.</param>
    public GitOptions(string? executablePath)
    {
        if (executablePath is not null && !Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException("The git path must be absolute.", nameof(executablePath));
        }

        ExecutablePath = executablePath;
    }

    public string? ExecutablePath { get; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(5);

    public int MaxOutputBytes { get; init; } = 256 * 1024 * 1024;
}
