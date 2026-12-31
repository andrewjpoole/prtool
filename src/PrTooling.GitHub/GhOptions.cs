namespace PrTooling.GitHub;

/// <summary>
/// Options the composition root (PrTooling.Cli) passes in. This library reads no files and no
/// environment variables (ADR-0001 §2.1). There is no repository allowlist (removed, docs/safety.md): any repository the signed-in gh user can read.
/// </summary>
public sealed record GhOptions
{
    /// <param name="executablePath">Absolute path to gh from <see cref="Processes.ExecutableResolver"/>, or null when gh is not on PATH.</param>
    public GhOptions(string? executablePath)
    {
        if (executablePath is not null && !Path.IsPathFullyQualified(executablePath))
        {
            throw new ArgumentException("The gh path must be absolute.", nameof(executablePath));
        }

        ExecutablePath = executablePath;
    }

    public string? ExecutablePath { get; }

    /// <summary>Limit for data calls (pr view, api).</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Limit for the startup check calls (gh --version, gh auth status).</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Bound on stdout and on stderr, each.</summary>
    public int MaxOutputBytes { get; init; } = 64 * 1024 * 1024;
}
