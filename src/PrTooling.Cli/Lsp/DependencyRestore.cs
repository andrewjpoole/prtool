using System.Diagnostics;
using PrTooling.GitHub;
using PrTooling.GitHub.Processes;
using PrTooling.Lsp;

namespace PrTooling.Cli.Lsp;

/// <summary>The outcome of one restore.</summary>
internal sealed record RestoreResult(string Tool, bool Ok, TimeSpan Elapsed, string Summary);

/// <summary>
/// The dependency step (docs/design/lsp.md, "Checkout and build"): <c>dotnet restore &lt;solution&gt;</c> or <c>npm ci --ignore-scripts</c> inside the worktree, with the built environment
/// (no inherited variables), a 10 minute limit and bounded output. It runs the PR's MSBuild and NuGet configuration, so it is consent-gated upstream. It is the only step that may use the network.
/// </summary>
internal static class DependencyRestore
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    /// <summary>Languages with something to restore at the worktree root: a solution or project for C#, a package-lock.json for TypeScript.</summary>
    public static IReadOnlyList<string> Detect(string worktree)
    {
        var found = new List<string>();
        if (SolutionFiles(worktree).Count > 0 || Directory.GetFiles(worktree, "*.csproj").Length > 0)
        {
            found.Add("csharp");
        }

        if (File.Exists(Path.Combine(worktree, "package-lock.json")))
        {
            found.Add("typescript");
        }

        return found;
    }

    public static async Task<RestoreResult> RunAsync(
        IProcessRunner runner, Worktree worktree, string language, string? dotnetPath, string? npmPath, string path, string? dotnetRoot, IGhStderrRedactor redactor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(worktree);
        (string? tool, string[] arguments) = Command(worktree.Directory, language, dotnetPath, npmPath);
        if (tool is null)
        {
            return new RestoreResult(language, false, TimeSpan.Zero, arguments.Length > 0 ? arguments[0] : "nothing to restore");
        }

        IReadOnlyDictionary<string, string> environment = LspEnvironment.Build(worktree.SessionDirectory, path, dotnetRoot);
        var request = new ProcessRequest(
            tool,
            arguments,
            environment.ToDictionary(kv => kv.Key, kv => (string?)kv.Value, StringComparer.Ordinal),
            Timeout,
            1024 * 1024,
            InheritedAllowlist: [],
            WorkingDirectory: worktree.Directory);
        long started = Stopwatch.GetTimestamp();
        ProcessResult result = await runner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(started);
        string name = Path.GetFileNameWithoutExtension(tool);
        return result.Outcome switch
        {
            ProcessOutcome.Exited when result.ExitCode == 0 => new RestoreResult(name, true, elapsed, "restored"),
            ProcessOutcome.Exited => new RestoreResult(name, false, elapsed, $"exit {result.ExitCode}: " + redactor.Redact(LastLine(result.StandardError.Length > 0 ? result.StandardError : result.StandardOutput))),
            ProcessOutcome.TimedOut => new RestoreResult(name, false, elapsed, "timed out after 10 minutes"),
            ProcessOutcome.OutputLimitExceeded => new RestoreResult(name, false, elapsed, "wrote more output than allowed"),
            _ => new RestoreResult(name, false, elapsed, "the tool was not found"),
        };
    }

    private static (string? Tool, string[] Arguments) Command(string worktree, string language, string? dotnetPath, string? npmPath)
    {
        if (language == "csharp")
        {
            if (dotnetPath is null)
            {
                return (null, ["dotnet was not found"]);
            }

            List<string> solutions = SolutionFiles(worktree);
            string[] projects = Directory.GetFiles(worktree, "*.csproj");
            string? target = solutions.Count == 1 ? solutions[0] : solutions.Count == 0 && projects.Length == 1 ? projects[0] : null;
            return target is null
                ? (null, ["need exactly one solution (or one project) at the repository root; choose one in the viewer (slice 2)"])
                : (dotnetPath, ["restore", target, "--nologo", "--verbosity", "minimal"]);
        }

        return language == "typescript" && npmPath is not null
            ? (npmPath, ["ci", "--ignore-scripts", "--no-audit", "--no-fund"])
            : (null, [language == "typescript" ? "npm was not found" : "unsupported language"]);
    }

    private static List<string> SolutionFiles(string worktree) =>
        [.. Directory.GetFiles(worktree, "*.sln"), .. Directory.GetFiles(worktree, "*.slnx")];

    private static string LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? string.Empty;
}
