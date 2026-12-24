using PrTooling.Cli.Configuration;

namespace PrTooling.Cli.Fetch;

/// <summary>
/// The canonical locations <c>prtool fetch</c> writes to (M0-plan WI-07 "Snapshot root", Faramir WI-06
/// A3). They come from the prtool solution root, never the current directory. The raw root is
/// <c>&lt;canonical root&gt;/fixtures/raw</c> and must resolve to exactly that (ordinal), the same
/// check as <c>prtool purge</c>, so a symbolic link at <c>fixtures/</c> or <c>fixtures/raw</c> cannot
/// move snapshots outside the repository. Fail closed: any problem is a <see cref="FetchFailure"/>.
/// </summary>
internal sealed record SnapshotRoots(string CanonicalRoot, string RawRoot, string GitRoot)
{
    public static SnapshotRoots Resolve(CliHost host)
    {
        string? root = LocalConfigLoader.SolutionRoot(host.StartDirectory)
            ?? throw FetchFailure.Usage($"no {LocalConfigLoader.SolutionFileName} at or above the prtool binary, so the snapshot root cannot be found.");
        string canonicalRoot = PurgeCommand.RealPath(root)
            ?? throw FetchFailure.Usage($"the real path of the solution root {root} cannot be read; nothing was written.");

        RequireCanonical(root, canonicalRoot, "fixtures", mustExist: true);
        RequireCanonical(root, canonicalRoot, "fixtures/raw", mustExist: false);
        return new SnapshotRoots(canonicalRoot, canonicalRoot + "/fixtures/raw", canonicalRoot + "/.prtool/git");
    }

    /// <summary>The git-fallback root, created 0700 below a <c>.prtool</c> that resolves to the canonical place.</summary>
    public string PrepareGitRoot(string spelledRoot)
    {
        string prtool = CanonicalRoot + "/.prtool";
        if (!Directory.Exists(prtool) && !File.Exists(prtool))
        {
            CreateOwnerOnly(prtool);
        }

        RequireCanonical(spelledRoot, CanonicalRoot, ".prtool", mustExist: true);
        CreateOwnerOnly(GitRoot);
        RequireCanonical(spelledRoot, CanonicalRoot, ".prtool/git", mustExist: true);
        return GitRoot;
    }

    /// <summary>Creates a directory (and missing parents) with mode 0700. macOS and Linux only (fail closed elsewhere).</summary>
    internal static void CreateOwnerOnly(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            throw FetchFailure.Usage("fetch supports macOS and Linux only (owner-only directory modes).");
        }

        Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void RequireCanonical(string spelledRoot, string canonicalRoot, string relative, bool mustExist)
    {
        string spelled = spelledRoot + "/" + relative;
        if (!Directory.Exists(spelled) && !File.Exists(spelled))
        {
            if (mustExist)
            {
                throw FetchFailure.Usage($"{spelled} does not exist; refusing to create the snapshot root there.");
            }

            return;
        }

        string expected = canonicalRoot + "/" + relative;
        string? real = PurgeCommand.RealPath(spelled);
        if (!string.Equals(real, expected, StringComparison.Ordinal))
        {
            throw FetchFailure.Usage($"refused: {spelled} resolves to {real ?? "(a real path that cannot be read)"}, not {expected} (a symbolic link at it or at a parent); nothing was written.");
        }

        if (!Directory.Exists(real))
        {
            throw FetchFailure.Usage($"refused: {real} is a file, not a directory.");
        }
    }
}

/// <summary>A fetch stopped on purpose. <see cref="ExitCode"/> is the process exit code.</summary>
internal sealed class FetchFailure : Exception
{
    public FetchFailure()
    {
    }

    public FetchFailure(string message)
        : base(message)
    {
    }

    public FetchFailure(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    private FetchFailure(int exitCode, string message)
        : base(message)
    {
        ExitCode = exitCode;
    }

    public int ExitCode { get; } = FetchCommand.FailedExitCode;

    /// <summary>Bad input or configuration (exit 2).</summary>
    public static FetchFailure Usage(string message) => new(FetchCommand.UsageExitCode, "error: " + message);

    /// <summary>Data could not be fetched completely; nothing was written (exit 4).</summary>
    public static FetchFailure Incomplete(string message) => new(FetchCommand.FailedExitCode, "error: " + message);
}
