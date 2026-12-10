namespace PrTooling.GitHub.Processes;

/// <summary>
/// Finds an executable on PATH, and only on PATH.
/// </summary>
/// <remarks>
/// On Unix, <see cref="System.Diagnostics.Process"/> resolves a bare file name against the
/// application directory and then the <b>current directory</b> before PATH. prtool may run inside
/// an untrusted checkout, so a planted <c>gh</c> there would run with the user's credentials.
/// This resolver uses only absolute PATH entries (relative and empty entries, which also mean the
/// current directory, are skipped) and returns an absolute path for <see cref="ProcessRunner"/>.
/// </remarks>
public static class ExecutableResolver
{
    /// <param name="name">A bare executable name such as <c>gh</c>.</param>
    /// <param name="pathVariable">The value of PATH, passed in by the host (libraries do not read the environment).</param>
    /// <param name="fileExists">File probe; tests pass a fake.</param>
    /// <returns>The absolute path, or null when the executable is not on PATH.</returns>
    public static string? Resolve(string name, string? pathVariable, Func<string, bool>? fileExists = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.IndexOfAny(['/', '\\']) >= 0 || name is "." or "..")
        {
            throw new ArgumentException("Pass a bare executable name.", nameof(name));
        }

        if (string.IsNullOrEmpty(pathVariable))
        {
            return null;
        }

        fileExists ??= File.Exists;
        string[] candidates = OperatingSystem.IsWindows() ? [name + ".exe"] : [name];
        foreach (string entry in pathVariable.Split(Path.PathSeparator))
        {
            string directory = entry.Trim().Trim('"');
            if (directory.Length == 0 || !Path.IsPathFullyQualified(directory))
            {
                continue;
            }

            foreach (string candidate in candidates)
            {
                string full = Path.Combine(directory, candidate);
                if (fileExists(full))
                {
                    return full;
                }
            }
        }

        return null;
    }
}
