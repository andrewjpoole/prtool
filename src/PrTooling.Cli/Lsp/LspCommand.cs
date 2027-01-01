using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using PrTooling.Cli.Authoring;
using PrTooling.Cli.Configuration;
using PrTooling.GitHub;
using PrTooling.GitHub.Git;
using PrTooling.GitHub.Processes;
using PrTooling.Lsp;

namespace PrTooling.Cli.Lsp;

/// <summary>
/// <c>prtool lsp doctor|prepare</c> (docs/design/lsp.md). <c>doctor</c> checks the configured language servers. <c>prepare</c> makes the throwaway head checkout for one PR (and, with
/// <c>--restore</c>, restores its dependencies) after the user accepts the warning with <c>--accept-risk</c>. Neither downloads a server. Exit 0 ok, 1 not ready or not accepted, 2 usage or failure.
/// </summary>
internal static class LspCommand
{
    public const int UsageExitCode = 2;

    public static Command Create(CliHost host, Func<string, string?> getEnvironmentVariable)
    {
        var tools = new Option<string?>("--tools") { Description = "The folder the language servers are installed in (default: tools/lsp in the solution root)." };
        var doctor = new Command("doctor", "Check each configured language server: installed at its pinned absolute path, SHA-256 matches, version. Downloads nothing; prints install commands as text.");
        doctor.Options.Add(tools);
        doctor.SetAction(async (parseResult, cancellation) => await DoctorAsync(
            host, getEnvironmentVariable, parseResult.GetValue(tools), parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error, cancellation));

        var pr = new Argument<string>("pull-request") { Description = "owner/repo#n" };
        var head = new Option<string?>("--head") { Description = "The head commit to check out (40 hex). Default: the head of the fetched snapshot. For timing and tests." };
        var restore = new Option<bool>("--restore") { Description = "Also restore dependencies (dotnet restore / npm ci --ignore-scripts) inside the checkout, with a cleaned environment. Uses the network." };
        var accept = new Option<bool>("--accept-risk") { Description = "You have read the warning and accept it. Without this nothing is fetched or run." };
        var root = new Option<string?>("--root") { Description = "Use this directory instead of the solution root (it holds .prtool/work). For tests and timing." };
        var prepare = new Command("prepare", "Fetch the PR head's files into a throwaway checkout under .prtool/work (after you accept the warning), optionally restoring dependencies.");
        prepare.Arguments.Add(pr);
        prepare.Options.Add(head);
        prepare.Options.Add(restore);
        prepare.Options.Add(accept);
        prepare.Options.Add(root);
        prepare.SetAction(async (parseResult, cancellation) => await PrepareAsync(
            host, getEnvironmentVariable, parseResult.GetValue(pr)!, parseResult.GetValue(head), parseResult.GetValue(restore), parseResult.GetValue(accept), parseResult.GetValue(root),
            parseResult.InvocationConfiguration.Output, parseResult.InvocationConfiguration.Error, cancellation));

        var command = new Command("lsp", "Code navigation (language servers on a local checkout of a PR head).");
        command.Subcommands.Add(doctor);
        command.Subcommands.Add(prepare);
        return command;
    }

    internal static async Task<int> DoctorAsync(CliHost host, Func<string, string?> getEnvironmentVariable, string? toolsOption, TextWriter output, TextWriter error, CancellationToken cancellation)
    {
        string? solutionRoot = SolutionLocator.SolutionRoot(host.StartDirectory);
        string? toolsRoot = toolsOption ?? (solutionRoot is null ? null : Path.Combine(solutionRoot, "tools", "lsp"));
        if (toolsRoot is null || !Path.IsPathFullyQualified(toolsRoot))
        {
            error.WriteLine("error: no tools folder: pass an absolute --tools path.");
            return UsageExitCode;
        }

        string? path = getEnvironmentVariable("PATH");
        string dotnet = ExecutableResolver.Resolve("dotnet", path) ?? "/dotnet-not-found";
        string node = ExecutableResolver.Resolve("node", path) ?? "/node-not-found";
        IReadOnlyList<LspServerDefinition> servers = Overrides(LspServerRegistry.Defaults(toolsRoot, dotnet, node), getEnvironmentVariable);
        string scratch = Path.Combine(Path.GetTempPath(), "prtool-lsp-doctor-" + Guid.NewGuid().ToString("N"));
        try
        {
            return await LspDoctor.RunAsync(servers, host.ProcessRunner, ScrubbedPath(dotnet, node), DotnetRoot(dotnet), scratch, new InterimStderrRedactor(), output, cancellation).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                Directory.Delete(scratch, recursive: true);
            }
        }
    }

    internal static async Task<int> PrepareAsync(
        CliHost host, Func<string, string?> getEnvironmentVariable, string prValue, string? headOption, bool restore, bool accept, string? rootOption, TextWriter output, TextWriter error, CancellationToken cancellation)
    {
        if (!PullRequestRef.TryParse(prValue, out PullRequestRef? pullRequest))
        {
            error.WriteLine("error: the pull request must look like owner/repo#n.");
            return UsageExitCode;
        }

        if (!accept)
        {
            output.WriteLine(WorktreeConsent.WarningText);
            output.WriteLine("Nothing was fetched or run. Re-run with --accept-risk to continue.");
            return LspDoctor.NotReadyExitCode;
        }

        string? root = rootOption ?? SolutionLocator.SolutionRoot(host.StartDirectory);
        string? canonicalRoot = root is null ? null : PurgeCommand.RealPath(root);
        if (canonicalRoot is null)
        {
            error.WriteLine($"error: no {SolutionLocator.SolutionFileName} at or above the prtool binary, and no usable --root.");
            return UsageExitCode;
        }

        string? headSha = headOption;
        if (headSha is null)
        {
            string snapshot = Path.Combine(canonicalRoot, "fixtures", "raw", pullRequest.Repository.Owner, pullRequest.Repository.Repo, pullRequest.Number.ToString(CultureInfo.InvariantCulture));
            try
            {
                headSha = AuthoringInput.OpenReader(host, snapshot).PrRef.HeadSha;
            }
            catch (Exception ex) when (ex is AuthoringInputException or IOException)
            {
                error.WriteLine($"error: {pullRequest} has no fetched snapshot; run prtool fetch first, or pass --head.");
                return UsageExitCode;
            }
        }

        string? path = getEnvironmentVariable("PATH");
        string? gitPath = ExecutableResolver.Resolve("git", path);
        if (gitPath is null)
        {
            error.WriteLine("error: git was not found on PATH.");
            return UsageExitCode;
        }

        var git = new GitClient(host.ProcessRunner, new GitOptions(gitPath), new InterimStderrRedactor());
        var manager = new WorktreeManager(git, Path.Combine(canonicalRoot, ".prtool", "work"));
        try
        {
            long started = Stopwatch.GetTimestamp();
            Worktree worktree = await manager.CreateAsync(pullRequest, headSha, WorktreeConsent.Accepted(), cancellation).ConfigureAwait(false);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"checkout {(worktree.Reused ? "reused" : "ready")} for {pullRequest} at {headSha[..12]} in {Stopwatch.GetElapsedTime(started).TotalSeconds:0.0} s ({Directory.EnumerateFiles(worktree.Directory, "*", SearchOption.AllDirectories).Count()} files)"));
            if (!restore)
            {
                return 0;
            }

            string dotnet = ExecutableResolver.Resolve("dotnet", path) ?? string.Empty;
            string? npm = ExecutableResolver.Resolve("npm", path);
            string node = ExecutableResolver.Resolve("node", path) ?? string.Empty;
            int exit = 0;
            foreach (string language in DependencyRestore.Detect(worktree.Directory))
            {
                RestoreResult result = await DependencyRestore.RunAsync(
                    host.ProcessRunner, worktree, language, dotnet.Length == 0 ? null : dotnet, npm, ScrubbedPath(dotnet, node, npm ?? string.Empty), dotnet.Length == 0 ? null : DotnetRoot(dotnet), new InterimStderrRedactor(), cancellation).ConfigureAwait(false);
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"restore {language} ({result.Tool}): {(result.Ok ? "ok" : "FAILED")} in {result.Elapsed.TotalSeconds:0.0} s: {result.Summary}"));
                exit = result.Ok ? exit : UsageExitCode;
            }

            return exit;
        }
        catch (Exception ex) when (ex is GitException or InvalidOperationException or IOException)
        {
            error.WriteLine("error: " + ex.Message);
            return UsageExitCode;
        }
    }

    /// <summary><c>PRTOOL_LSP_CSHARP</c> and <c>PRTOOL_LSP_TYPESCRIPT</c>: an absolute path that replaces a server's command (its pins still apply).</summary>
    private static IReadOnlyList<LspServerDefinition> Overrides(IReadOnlyList<LspServerDefinition> defaults, Func<string, string?> getEnvironmentVariable) =>
        [.. defaults.Select(d =>
        {
            string? value = getEnvironmentVariable("PRTOOL_LSP_" + d.Language.ToUpperInvariant());
            return value is not null && Path.IsPathFullyQualified(value) && d.Id != LspServerRegistry.Roslyn ? d with { Command = value } : d;
        })];

    /// <summary>The PATH a server or restore child gets: the directories of the tools it needs, then the system directories. Never the user's PATH.</summary>
    private static string ScrubbedPath(params string[] executables) =>
        string.Join(Path.PathSeparator, executables.Where(e => Path.IsPathFullyQualified(e)).Select(e => Path.GetDirectoryName(e)!).Concat(OperatingSystem.IsWindows() ? [] : ["/usr/bin", "/bin"]).Distinct());

    private static string? DotnetRoot(string dotnetPath) => Path.IsPathFullyQualified(dotnetPath) ? Path.GetDirectoryName(PurgeCommand.RealPath(dotnetPath) ?? dotnetPath) : null;
}
